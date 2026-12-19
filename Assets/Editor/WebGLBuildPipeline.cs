#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEditor.U2D;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.U2D;
using UnityEngine.UI;
using LingChong.Feedback;
using LingChong.Gameplay;
using LingChong.InputSystemBridge;
using LingChong.Network;
using LingChong.UI;

namespace LingChong.Editor
{
    /// <summary>
    /// Headless scene bootstrapper (with 100% SerializedObject UI/component auto-wiring) +
    /// SpriteAtlas setup + WebGL release optimizer/builder enforcing core WASM+JS <= 4.00 MiB.
    /// </summary>
    public static class WebGLBuildPipeline
    {
        public const long MaxInitialPackageBytes = 4L * 1024L * 1024L; // 4 MiB hard cap
        public const string MainScenePath = "Assets/Scenes/MainGame.unity";
        public const string MasterAtlasPath = "Assets/Atlases/LingChongMaster.spriteatlasv2";
        public const string EntityMatPath = "Assets/Materials/DaoistEntityMat.mat";
        public const string RenderPipelineAssetPath = "Assets/Materials/LingChong2DPipeline.asset";

        [MenuItem("LingChong/1. Bootstrap Fully-Wired Main Scene & Master SpriteAtlas")]
        public static void BootstrapMainSceneAndAtlas()
        {
            Directory.CreateDirectory(Path.Combine(Application.dataPath, "Scenes"));
            Directory.CreateDirectory(Path.Combine(Application.dataPath, "Atlases"));
            Directory.CreateDirectory(Path.Combine(Application.dataPath, "Materials"));

            var entityMat = AssetDatabase.LoadAssetAtPath<Material>(EntityMatPath);
            if (entityMat == null)
            {
                var shader = Shader.Find("LingChong/DaoistSpriteHitFlashRim") ?? Shader.Find("Sprites/Default");
                entityMat = new Material(shader);
                AssetDatabase.CreateAsset(entityMat, EntityMatPath);
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // 1. Main Camera + Arena Background SpriteRenderer (32x20 world units)
            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.orthographic = true;
            cam.orthographicSize = 10.5f;
            cam.backgroundColor = new Color(0.09f, 0.21f, 0.18f, 1f);
            camGo.AddComponent<AudioListener>();
            camGo.transform.position = new Vector3(0f, 0f, -10f);

            var bgGo = new GameObject("ArenaBackground");
            var bgSr = bgGo.AddComponent<SpriteRenderer>();
            bgSr.sortingOrder = -100;

            var entitiesGo = new GameObject("PooledEntities");

            // 2. UGUI EventSystem (mandatory for keyboard/mouse/gamepad/touch UI focus)
            var esGo = new GameObject("EventSystem");
            esGo.AddComponent<EventSystem>();
            esGo.AddComponent<StandaloneInputModule>();

            // 3. SafeArea Canvas (UI Visual Contract: 1920x1080 ref, Jade/Gold/Vermilion palette)
            var canvasGo = new GameObject("HUDCanvas");
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            var safeGo = CreateUIObject("SafeAreaRoot", canvasGo.transform);
            StretchFull(safeGo.GetComponent<RectTransform>());

            // 3A. Live Gameplay HUD Root (hidden until WebSocket connected)
            var hudRootGo = CreateUIObject("GameplayHudRoot", safeGo.transform);
            StretchFull(hudRootGo.GetComponent<RectTransform>());

            var topBar = CreatePanel("TopHudBar", hudRootGo.transform, GameHudBootstrap.PaletteJadeBg,
                new Vector2(0.02f, 0.86f), new Vector2(0.98f, 0.98f));

            var hpSlider = CreateSlider("PlayerHpSlider", topBar.transform, new Color(0.16f, 0.54f, 0.46f, 1f),
                new Vector2(0.02f, 0.55f), new Vector2(0.24f, 0.85f));
            var feverSlider = CreateSlider("TeamFeverSlider", topBar.transform, GameHudBootstrap.PaletteGoldTrim,
                new Vector2(0.36f, 0.14f), new Vector2(0.64f, 0.36f));
            var roomBannerText = CreateText("RoomBannerLabel", topBar.transform, "ROOM 1/5 - RED LANTERN CORRIDOR",
                24, TextAnchor.MiddleCenter, GameHudBootstrap.PaletteGoldTrim, new Vector2(0.30f, 0.52f), new Vector2(0.70f, 0.92f));
            var macroCalloutText = CreateText("MacroCalloutText", topBar.transform, "[AI STRATEGIST] READY",
                16, TextAnchor.MiddleCenter, GameHudBootstrap.PaletteCreamText, new Vector2(0.30f, 0.36f), new Vector2(0.70f, 0.54f));
            var weaponText = CreateText("WeaponLabel", topBar.transform, "SPIRIT GUN T1",
                18, TextAnchor.MiddleLeft, GameHudBootstrap.PaletteCreamText, new Vector2(0.02f, 0.12f), new Vector2(0.28f, 0.48f));
            var coinText = CreateText("CoinLabel", topBar.transform, "COINS 30",
                18, TextAnchor.MiddleRight, GameHudBootstrap.PaletteGoldTrim, new Vector2(0.74f, 0.52f), new Vector2(0.98f, 0.90f));
            var blanksKeysText = CreateText("BlanksKeysLabel", topBar.transform, "BLANKS 2 | KEYS 1",
                15, TextAnchor.MiddleRight, new Color(0.50f, 1.0f, 0.90f, 1f), new Vector2(0.74f, 0.12f), new Vector2(0.98f, 0.48f));

            var bossSlider = CreateSlider("BossHpSlider", hudRootGo.transform, GameHudBootstrap.PaletteVermilion,
                new Vector2(0.26f, 0.80f), new Vector2(0.74f, 0.84f));
            var bossNameText = CreateText("BossNameLabel", bossSlider.transform, "BOSS: NIAN WEALTH AUTOMATON",
                16, TextAnchor.MiddleCenter, GameHudBootstrap.PaletteCreamText, Vector2.zero, Vector2.one);
            bossSlider.gameObject.SetActive(false);

            // 3B. Mobile Dual-Stick & Action Buttons
            var leftStickBase = CreatePanel("LeftStickBase", hudRootGo.transform, new Color(0.06f, 0.16f, 0.15f, 0.55f),
                new Vector2(0.04f, 0.06f), new Vector2(0.16f, 0.27f));
            var leftStickKnob = CreatePanel("LeftStickKnob", leftStickBase.transform, GameHudBootstrap.PaletteGoldTrim,
                new Vector2(0.30f, 0.30f), new Vector2(0.70f, 0.70f));

            var rightStickBase = CreatePanel("RightStickBase", hudRootGo.transform, new Color(0.85f, 0.23f, 0.17f, 0.75f),
                new Vector2(0.84f, 0.06f), new Vector2(0.96f, 0.27f));
            var rightStickKnob = CreatePanel("RightStickKnob", rightStickBase.transform, GameHudBootstrap.PaletteCreamText,
                new Vector2(0.32f, 0.32f), new Vector2(0.68f, 0.68f));

            var btnRoll = CreateButton("RollButton", hudRootGo.transform, "ROLL", new Color(0.16f, 0.54f, 0.46f, 0.92f),
                new Vector2(0.75f, 0.07f), new Vector2(0.83f, 0.20f));
            var dodgeFill = btnRoll.GetComponent<Image>();
            var btnWeapon = CreateButton("WeaponButton", hudRootGo.transform, "GUN", GameHudBootstrap.PaletteGoldTrim,
                new Vector2(0.86f, 0.29f), new Vector2(0.94f, 0.39f));
            var btnAutoAim = CreateButton("AutoAimButton", hudRootGo.transform, "AUTO", GameHudBootstrap.PaletteJadeBg,
                new Vector2(0.76f, 0.22f), new Vector2(0.84f, 0.32f));
            var btnBlank = CreateButton("BlankButton", hudRootGo.transform, "BLANK(Q)", new Color(0.14f, 0.55f, 0.85f, 0.94f),
                new Vector2(0.66f, 0.07f), new Vector2(0.74f, 0.20f));
            var btnFlip = CreateButton("FlipTableButton", hudRootGo.transform, "FLIP(E)", new Color(0.55f, 0.28f, 0.14f, 0.94f),
                new Vector2(0.66f, 0.22f), new Vector2(0.74f, 0.32f));
            var btnChest = CreateButton("OpenChestButton", hudRootGo.transform, "CHEST(F)", new Color(0.82f, 0.62f, 0.14f, 0.94f),
                new Vector2(0.57f, 0.07f), new Vector2(0.65f, 0.20f));

            // 3C. Intermission Spirit Shop Bar (4 dynamic offers + Seal + Reroll / Chest / Skip / Altar / Suspend / Next Room)
            var shopPanel = CreatePanel("SpiritShopPanel", hudRootGo.transform, GameHudBootstrap.PaletteJadeBg,
                new Vector2(0.18f, 0.04f), new Vector2(0.82f, 0.34f));
            var btnOff0 = CreateButton("Offer0Btn", shopPanel.transform, "OFFER 1", new Color(0.18f, 0.45f, 0.38f, 1f), new Vector2(0.02f, 0.56f), new Vector2(0.25f, 0.92f));
            var btnOff1 = CreateButton("Offer1Btn", shopPanel.transform, "OFFER 2", new Color(0.18f, 0.45f, 0.38f, 1f), new Vector2(0.27f, 0.56f), new Vector2(0.50f, 0.92f));
            var btnOff2 = CreateButton("Offer2Btn", shopPanel.transform, "RELIC 1", new Color(0.18f, 0.45f, 0.38f, 1f), new Vector2(0.52f, 0.66f), new Vector2(0.74f, 0.92f));
            var btnSeal2 = CreateButton("Seal2Btn", shopPanel.transform, "SEAL(10)", new Color(0.35f, 0.22f, 0.18f, 1f), new Vector2(0.52f, 0.52f), new Vector2(0.74f, 0.64f));
            var btnOff3 = CreateButton("Offer3Btn", shopPanel.transform, "RELIC 2", new Color(0.18f, 0.45f, 0.38f, 1f), new Vector2(0.76f, 0.66f), new Vector2(0.98f, 0.92f));
            var btnSeal3 = CreateButton("Seal3Btn", shopPanel.transform, "SEAL(10)", new Color(0.35f, 0.22f, 0.18f, 1f), new Vector2(0.76f, 0.52f), new Vector2(0.98f, 0.64f));

            var btnReroll = CreateButton("RerollButton", shopPanel.transform, "REROLL(15)", new Color(0.16f, 0.54f, 0.46f, 1f), new Vector2(0.02f, 0.10f), new Vector2(0.17f, 0.44f));
            var btnShopChest = CreateButton("ShopChestButton", shopPanel.transform, "CHEST", GameHudBootstrap.PaletteGoldTrim, new Vector2(0.18f, 0.10f), new Vector2(0.33f, 0.44f));
            var btnShopSkip = CreateButton("ShopSkipButton", shopPanel.transform, "SKIP +20", new Color(0.20f, 0.48f, 0.44f, 1f), new Vector2(0.34f, 0.10f), new Vector2(0.49f, 0.44f));
            var btnAltar = CreateButton("AltarButton", shopPanel.transform, "ALTAR(-25)", GameHudBootstrap.PaletteVermilion, new Vector2(0.50f, 0.10f), new Vector2(0.65f, 0.44f));
            var btnSuspend = CreateButton("SuspendButton", shopPanel.transform, "CLOUD SAVE", new Color(0.18f, 0.42f, 0.58f, 1f), new Vector2(0.66f, 0.10f), new Vector2(0.81f, 0.44f));
            var btnNextRoom = CreateButton("NextRoomButton", shopPanel.transform, "NEXT ROOM", GameHudBootstrap.PaletteGoldTrim, new Vector2(0.82f, 0.10f), new Vector2(0.98f, 0.44f));
            shopPanel.SetActive(false);

            // 3D. Lobby Overlay Panel (4-Hero Selector + QuickMatch + Meta Drawer with 5 real Shop SKU icons & 0-stat checks)
            var lobbyPanel = CreatePanel("LobbyOverlayPanel", safeGo.transform, GameHudBootstrap.PaletteJadeBg,
                new Vector2(0.12f, 0.10f), new Vector2(0.88f, 0.92f));
            CreateText("LobbyTitle", lobbyPanel.transform, "LINGCHONG DUNGEON CO-OP (2-4P · 0-STAT ETHICAL)",
                30, TextAnchor.MiddleCenter, GameHudBootstrap.PaletteGoldTrim, new Vector2(0.04f, 0.84f), new Vector2(0.96f, 0.96f));
            var heroPreviewGo = CreatePanel("HeroPreviewImg", lobbyPanel.transform, new Color(1f, 1f, 1f, 0.10f),
                new Vector2(0.05f, 0.54f), new Vector2(0.21f, 0.82f));
            var btnHeroCycle = CreateButton("HeroCycleButton", lobbyPanel.transform, "HERO: DAOIST GUNNER (+25 SHIELD)",
                new Color(0.16f, 0.48f, 0.42f, 1f), new Vector2(0.23f, 0.68f), new Vector2(0.95f, 0.82f));
            var btnQuickMatch = CreateButton("QuickMatchButton", lobbyPanel.transform, "QUICK MATCH / 1-TAP CO-OP",
                GameHudBootstrap.PaletteVermilion, new Vector2(0.23f, 0.50f), new Vector2(0.95f, 0.65f));

            // Meta feature action row (100% platform parity)
            var btnMetaDrawer = CreateButton("MetaShopButton", lobbyPanel.transform, "SHOP & JOURNAL", GameHudBootstrap.PaletteGoldTrim, new Vector2(0.05f, 0.36f), new Vector2(0.26f, 0.46f));
            var btnTrialSkin = CreateButton("TrialSkinButton", lobbyPanel.transform, "1-MATCH TRIAL", new Color(0.16f, 0.54f, 0.46f, 1f), new Vector2(0.28f, 0.36f), new Vector2(0.49f, 0.46f));
            var btnCustomPve = CreateButton("CustomPveButton", lobbyPanel.transform, "6-CHAR PVE CODE", new Color(0.20f, 0.44f, 0.58f, 1f), new Vector2(0.51f, 0.36f), new Vector2(0.72f, 0.46f));
            var btnCelebrate = CreateButton("CelebrateButton", lobbyPanel.transform, "TEAM FIRECRACKER", GameHudBootstrap.PaletteVermilion, new Vector2(0.74f, 0.36f), new Vector2(0.95f, 0.46f));

            // Collapsible Meta Drawer (5 real Nano Banana 3 SKU icons + 85% Bundle + Gift + Journal + Cloud Load + Ad Gate)
            var metaDrawer = CreatePanel("MetaDrawerPanel", lobbyPanel.transform, new Color(0.04f, 0.11f, 0.10f, 0.96f),
                new Vector2(0.04f, 0.08f), new Vector2(0.96f, 0.34f));
            var thumb0 = CreatePanel("ShopThumb0", metaDrawer.transform, new Color(1, 1, 1, 0.15f), new Vector2(0.02f, 0.46f), new Vector2(0.11f, 0.92f));
            var thumb1 = CreatePanel("ShopThumb1", metaDrawer.transform, new Color(1, 1, 1, 0.15f), new Vector2(0.12f, 0.46f), new Vector2(0.21f, 0.92f));
            var thumb2 = CreatePanel("ShopThumb2", metaDrawer.transform, new Color(1, 1, 1, 0.15f), new Vector2(0.22f, 0.46f), new Vector2(0.31f, 0.92f));
            var thumb3 = CreatePanel("ShopThumb3", metaDrawer.transform, new Color(1, 1, 1, 0.15f), new Vector2(0.32f, 0.46f), new Vector2(0.41f, 0.92f));
            var thumb4 = CreatePanel("ShopThumb4", metaDrawer.transform, new Color(1, 1, 1, 0.15f), new Vector2(0.42f, 0.46f), new Vector2(0.51f, 0.92f));
            var btnBundle85 = CreateButton("Bundle85Btn", metaDrawer.transform, "85% BUNDLE", GameHudBootstrap.PaletteGoldTrim, new Vector2(0.53f, 0.50f), new Vector2(0.67f, 0.90f));
            var btnGift = CreateButton("GiftFriendBtn", metaDrawer.transform, "GIFT PET", new Color(0.16f, 0.54f, 0.46f, 1f), new Vector2(0.68f, 0.50f), new Vector2(0.82f, 0.90f));
            var btnJournal = CreateButton("JournalBtn", metaDrawer.transform, "JOURNAL", new Color(0.20f, 0.46f, 0.56f, 1f), new Vector2(0.83f, 0.50f), new Vector2(0.98f, 0.90f));
            var btnCloudLoad = CreateButton("CloudLoadBtn", metaDrawer.transform, "CLOUD LOAD", new Color(0.16f, 0.42f, 0.48f, 1f), new Vector2(0.53f, 0.08f), new Vector2(0.74f, 0.42f));
            var btnAdReward = CreateButton("AdRewardBtn", metaDrawer.transform, "AD / AD-FREE", GameHudBootstrap.PaletteVermilion, new Vector2(0.76f, 0.08f), new Vector2(0.98f, 0.42f));
            var metaStatusText = CreateText("MetaStatusText", metaDrawer.transform, "ETHICAL SHOP · 0 COMBAT BONUS · NEVER-EXPIRING JOURNAL",
                15, TextAnchor.MiddleLeft, GameHudBootstrap.PaletteCreamText, new Vector2(0.02f, 0.08f), new Vector2(0.51f, 0.42f));
            metaDrawer.SetActive(false);

            var lobbyStatusText = CreateText("LobbyStatusText", lobbyPanel.transform, "FREE 0-STAT GOLDEN TOAD PET READY · 4 FREE HEROES · 5 FLOOR DUNGEON",
                17, TextAnchor.MiddleCenter, GameHudBootstrap.PaletteCreamText, new Vector2(0.04f, 0.01f), new Vector2(0.96f, 0.08f));

            // 4. Core Multiplayer Runtime Rig + COMPLETE SerializedObject wiring
            var rigGo = new GameObject("LingChongRuntimeRig");
            var netClient = rigGo.AddComponent<BattleNetworkClient>();
            var inputRouter = rigGo.AddComponent<UnifiedInputRouter>();
            var feelFeedback = rigGo.AddComponent<GameFeelFeedback>();
            var spriteCache = rigGo.AddComponent<RemoteArtSpriteCache>();
            var hudBootstrap = rigGo.AddComponent<GameHudBootstrap>();
            var dualStickHud = rigGo.AddComponent<MobileDualStickHUD>();
            var roomController = rigGo.AddComponent<DungeonRoomController>();
            var lobbyFlow = rigGo.AddComponent<MobileLobbyFlow>();

            WireField(feelFeedback, "cameraRig", camGo.transform);
            WireField(spriteCache, "sharedEntityMaterial", entityMat);

            WireField(hudBootstrap, "safeAreaRoot", safeGo.GetComponent<RectTransform>());
            WireField(hudBootstrap, "defaultGamepadSelected", btnQuickMatch.gameObject);
            WireField(hudBootstrap, "hpSlider", hpSlider);
            WireField(hudBootstrap, "feverSlider", feverSlider);
            WireField(hudBootstrap, "macroCalloutText", macroCalloutText);

            WireField(dualStickHud, "inputRouter", inputRouter);
            WireField(dualStickHud, "leftStickBase", leftStickBase.GetComponent<RectTransform>());
            WireField(dualStickHud, "leftStickKnob", leftStickKnob.GetComponent<RectTransform>());
            WireField(dualStickHud, "rightStickBase", rightStickBase.GetComponent<RectTransform>());
            WireField(dualStickHud, "rightStickKnob", rightStickKnob.GetComponent<RectTransform>());
            WireField(dualStickHud, "dodgeCooldownFill", dodgeFill);
            WireField(dualStickHud, "topHudBgImage", topBar.GetComponent<Image>());
            WireField(dualStickHud, "spriteCache", spriteCache);
            WireField(dualStickHud, "weaponLabel", weaponText);
            WireField(dualStickHud, "coinLabel", coinText);
            WireField(dualStickHud, "blanksKeysLabel", blanksKeysText);
            WireField(dualStickHud, "roomBannerLabel", roomBannerText);
            WireField(dualStickHud, "spiritShopPanel", shopPanel);
            WireField(dualStickHud, "offer0Label", btnOff0.GetComponentInChildren<Text>());
            WireField(dualStickHud, "offer1Label", btnOff1.GetComponentInChildren<Text>());
            WireField(dualStickHud, "offer2Label", btnOff2.GetComponentInChildren<Text>());
            WireField(dualStickHud, "offer3Label", btnOff3.GetComponentInChildren<Text>());
            WireField(dualStickHud, "bossHpSlider", bossSlider);
            WireField(dualStickHud, "bossNameLabel", bossNameText);

            WireField(roomController, "networkClient", netClient);
            WireField(roomController, "inputRouter", inputRouter);
            WireField(roomController, "mobileHud", dualStickHud);
            WireField(roomController, "hudBootstrap", hudBootstrap);
            WireField(roomController, "feelFeedback", feelFeedback);
            WireField(roomController, "spriteCache", spriteCache);
            WireField(roomController, "mainCamera", cam);
            WireField(roomController, "arenaBgRenderer", bgSr);
            WireField(roomController, "entityRoot", entitiesGo.transform);

            WireField(lobbyFlow, "networkClient", netClient);
            WireField(lobbyFlow, "roomController", roomController);
            WireField(lobbyFlow, "spriteCache", spriteCache);
            WireField(lobbyFlow, "lobbyPanel", lobbyPanel);
            WireField(lobbyFlow, "hudRoot", hudRootGo);
            WireField(lobbyFlow, "metaDrawerPanel", metaDrawer);
            WireField(lobbyFlow, "statusText", lobbyStatusText);
            WireField(lobbyFlow, "heroSelectLabel", btnHeroCycle.GetComponentInChildren<Text>());
            WireField(lobbyFlow, "metaStatusText", metaStatusText);
            WireField(lobbyFlow, "heroPreviewImage", heroPreviewGo.GetComponent<Image>());
            WireField(lobbyFlow, "shopThumb0", thumb0.GetComponent<Image>());
            WireField(lobbyFlow, "shopThumb1", thumb1.GetComponent<Image>());
            WireField(lobbyFlow, "shopThumb2", thumb2.GetComponent<Image>());
            WireField(lobbyFlow, "shopThumb3", thumb3.GetComponent<Image>());
            WireField(lobbyFlow, "shopThumb4", thumb4.GetComponent<Image>());

            var leftDrag = leftStickBase.AddComponent<VirtualStickDragHandler>();
            WireField(leftDrag, "hud", dualStickHud);
            var rightDrag = rightStickBase.AddComponent<VirtualStickDragHandler>();
            WireField(rightDrag, "hud", dualStickHud);
            var rightSo = new SerializedObject(rightDrag);
            rightSo.FindProperty("isRightFireStick").boolValue = true;
            rightSo.ApplyModifiedPropertiesWithoutUndo();

            // Wire persistent UGUI button click listeners into scene YAML (100% gameplay + meta parity)
            UnityEventTools.AddPersistentListener(btnQuickMatch.onClick, lobbyFlow.OnQuickMatchButtonClicked);
            UnityEventTools.AddPersistentListener(btnHeroCycle.onClick, lobbyFlow.OnCycleHeroClicked);
            UnityEventTools.AddPersistentListener(btnMetaDrawer.onClick, lobbyFlow.OnToggleMetaDrawerClicked);
            UnityEventTools.AddPersistentListener(btnTrialSkin.onClick, lobbyFlow.OnTrialSkinClicked);
            UnityEventTools.AddPersistentListener(btnCustomPve.onClick, lobbyFlow.OnCreateCustomPveClicked);
            UnityEventTools.AddPersistentListener(btnCelebrate.onClick, lobbyFlow.OnTeamCelebrateClicked);
            UnityEventTools.AddPersistentListener(btnBundle85.onClick, lobbyFlow.OnBundleQuoteBuyClicked);
            UnityEventTools.AddPersistentListener(btnGift.onClick, lobbyFlow.OnGiftFriendClicked);
            UnityEventTools.AddPersistentListener(btnJournal.onClick, lobbyFlow.OnJournalSwitchClaimClicked);
            UnityEventTools.AddPersistentListener(btnCloudLoad.onClick, lobbyFlow.OnCloudLoadClicked);
            UnityEventTools.AddPersistentListener(btnAdReward.onClick, lobbyFlow.OnAdRewardClicked);

            UnityEventTools.AddPersistentListener(btnRoll.onClick, dualStickHud.OnDodgeButtonPressed);
            UnityEventTools.AddPersistentListener(btnWeapon.onClick, dualStickHud.OnSwitchWeaponPressed);
            UnityEventTools.AddPersistentListener(btnAutoAim.onClick, dualStickHud.OnToggleAutoAimPressed);
            UnityEventTools.AddPersistentListener(btnBlank.onClick, dualStickHud.OnUseBlankPressed);
            UnityEventTools.AddPersistentListener(btnFlip.onClick, dualStickHud.OnFlipTablePressed);
            UnityEventTools.AddPersistentListener(btnChest.onClick, dualStickHud.OnOpenChestPressed);

            UnityEventTools.AddPersistentListener(btnOff0.onClick, dualStickHud.OnBuyOffer0Pressed);
            UnityEventTools.AddPersistentListener(btnOff1.onClick, dualStickHud.OnBuyOffer1Pressed);
            UnityEventTools.AddPersistentListener(btnOff2.onClick, dualStickHud.OnBuyOffer2Pressed);
            UnityEventTools.AddPersistentListener(btnOff3.onClick, dualStickHud.OnBuyOffer3Pressed);
            UnityEventTools.AddPersistentListener(btnSeal2.onClick, dualStickHud.OnSealOffer2Pressed);
            UnityEventTools.AddPersistentListener(btnSeal3.onClick, dualStickHud.OnSealOffer3Pressed);
            UnityEventTools.AddPersistentListener(btnReroll.onClick, dualStickHud.OnShopRerollPressed);
            UnityEventTools.AddPersistentListener(btnShopChest.onClick, dualStickHud.OnOpenChestPressed);
            UnityEventTools.AddPersistentListener(btnShopSkip.onClick, dualStickHud.OnShopSkipPressed);
            UnityEventTools.AddPersistentListener(btnAltar.onClick, dualStickHud.OnUseAltarPressed);
            UnityEventTools.AddPersistentListener(btnSuspend.onClick, lobbyFlow.OnSoloSuspendClicked);
            UnityEventTools.AddPersistentListener(btnNextRoom.onClick, dualStickHud.OnEnterNextRoomPressed);

            EditorSceneManager.SaveScene(scene, MainScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(MainScenePath, true) };

            // 5. Master SpriteAtlas (prebuild batching, tight packing disabled for 9-slice UI safety)
            if (AssetDatabase.LoadAssetAtPath<SpriteAtlasAsset>(MasterAtlasPath) == null)
            {
                var atlas = new SpriteAtlasAsset();
                atlas.SetPackingSettings(new SpriteAtlasPackingSettings
                {
                    blockOffset = 1,
                    padding = 4,
                    enableRotation = false,
                    enableTightPacking = false
                });
                SpriteAtlasAsset.Save(atlas, MasterAtlasPath);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[WebGLBuildPipeline] Bootstrapped fully-wired {MainScenePath} and {MasterAtlasPath}");
        }

        private static void WireField(UnityEngine.Object target, string fieldName, UnityEngine.Object value)
        {
            var so = new SerializedObject(target);
            var prop = so.FindProperty(fieldName);
            if (prop == null)
            {
                throw new Exception($"Serialized field '{fieldName}' not found on {target.GetType().Name}");
            }
            prop.objectReferenceValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static GameObject CreateUIObject(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go;
        }

        private static void StretchFull(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
        }

        private static GameObject CreatePanel(string name, Transform parent, Color color, Vector2 anchorMin, Vector2 anchorMax)
        {
            var go = CreateUIObject(name, parent);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            var img = go.AddComponent<Image>();
            img.color = color;
            return go;
        }

        private static Text CreateText(string name, Transform parent, string content, int fontSize, TextAnchor align, Color color, Vector2 anchorMin, Vector2 anchorMax)
        {
            var go = CreateUIObject(name, parent);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            var txt = go.AddComponent<Text>();
            txt.text = content;
            txt.fontSize = fontSize;
            txt.alignment = align;
            txt.color = color;
            txt.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            return txt;
        }

        private static Button CreateButton(string name, Transform parent, string label, Color bgColor, Vector2 anchorMin, Vector2 anchorMax)
        {
            var go = CreatePanel(name, parent, bgColor, anchorMin, anchorMax);
            var btn = go.AddComponent<Button>();
            CreateText("Label", go.transform, label, 20, TextAnchor.MiddleCenter, GameHudBootstrap.PaletteCreamText, Vector2.zero, Vector2.one);
            return btn;
        }

        private static Slider CreateSlider(string name, Transform parent, Color fillColor, Vector2 anchorMin, Vector2 anchorMax)
        {
            var go = CreatePanel(name, parent, new Color(0f, 0f, 0f, 0.55f), anchorMin, anchorMax);
            var fillArea = CreateUIObject("FillArea", go.transform);
            StretchFull(fillArea.GetComponent<RectTransform>());
            var fill = CreatePanel("Fill", fillArea.transform, fillColor, Vector2.zero, Vector2.one);
            var slider = go.AddComponent<Slider>();
            slider.fillRect = fill.GetComponent<RectTransform>();
            slider.interactable = false;
            slider.minValue = 0f;
            slider.maxValue = 1f;
            slider.value = 1f;
            return slider;
        }

        [MenuItem("LingChong/2. Apply optimize-web Release Settings")]
        public static void ApplyWebReleaseSettings()
        {
            EnsureBuiltInRenderPipelineEnabled();
            var target = NamedBuildTarget.WebGL;
            // Pin OpenGLES3 (WebGL 2) for universal browser/Mini-Game compatibility
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL, new[] { GraphicsDeviceType.OpenGLES3 });
            PlayerSettings.runInBackground = true;
            PlayerSettings.SetIl2CppCodeGeneration(target, Il2CppCodeGeneration.OptimizeSize);
            PlayerSettings.SetManagedStrippingLevel(target, ManagedStrippingLevel.High);
            PlayerSettings.stripEngineCode = true;
            PlayerSettings.stripUnusedMeshComponents = true;
            PlayerSettings.WebGL.dataCaching = true;
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Brotli;
            PlayerSettings.WebGL.decompressionFallback = false;
            PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.None;
            PlayerSettings.WebGL.debugSymbolMode = WebGLDebugSymbolMode.Off;
            PlayerSettings.WebGL.wasm2023 = true;
            UnityEditor.WebGL.UserBuildSettings.codeOptimization = UnityEditor.WebGL.WasmCodeOptimization.DiskSizeLTO;
            AssetDatabase.SaveAssets();
            Debug.Log($"[WebGLBuildPipeline] Applied optimize-web release settings: il2cpp={PlayerSettings.GetIl2CppCodeGeneration(target)}, strip={PlayerSettings.GetManagedStrippingLevel(target)}, brotli={PlayerSettings.WebGL.compressionFormat}, wasm2023={PlayerSettings.WebGL.wasm2023}, codeOpt={UnityEditor.WebGL.UserBuildSettings.codeOptimization}");
        }

        private static void EnsureBuiltInRenderPipelineEnabled()
        {
            // Unity 7 requires an assigned ScriptableRenderPipeline (Built-In RP is no longer supported at runtime).
            // Create and bind our ultra-lightweight LingChong2DRenderPipelineAsset so sprites + UGUI render with <2 KB overhead.
            Directory.CreateDirectory(Path.Combine(Application.dataPath, "Materials"));
            var rpAsset = AssetDatabase.LoadAssetAtPath<LingChong2DRenderPipelineAsset>(RenderPipelineAssetPath);
            if (rpAsset == null)
            {
                rpAsset = ScriptableObject.CreateInstance<LingChong2DRenderPipelineAsset>();
                AssetDatabase.CreateAsset(rpAsset, RenderPipelineAssetPath);
            }
            GraphicsSettings.defaultRenderPipeline = rpAsset;
            QualitySettings.renderPipeline = rpAsset;
            AssetDatabase.SaveAssets();
            Debug.Log($"[WebGLBuildPipeline] Bound lightweight SRP: defaultRenderPipeline={GraphicsSettings.defaultRenderPipeline?.name}, currentRenderPipeline={GraphicsSettings.currentRenderPipeline?.name}");
        }

        [MenuItem("LingChong/3. Build WebGL Release (<= 4 MiB Core Budget)")]
        public static void BuildWebGLRelease()
        {
            BootstrapMainSceneAndAtlas();
            ApplyWebReleaseSettings();

            var outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Builds", "WebGL"));
            if (Directory.Exists(outDir))
            {
                Directory.Delete(outDir, true);
            }
            Directory.CreateDirectory(outDir);

            var scenes = EditorBuildSettings.scenes
                .Where(s => s.enabled)
                .Select(s => s.path)
                .ToArray();

            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = outDir,
                target = BuildTarget.WebGL,
                options = BuildOptions.None
            });

            if (report.summary.result != BuildResult.Succeeded)
            {
                throw new Exception($"WebGL build failed: {report.summary.result} (errors={report.summary.totalErrors})");
            }

            PatchWebGLIndexHtml(outDir);
            VerifyInitialPackageBudget(outDir);
        }

        private static void PatchWebGLIndexHtml(string webglOutDir)
        {
            var indexPath = Path.Combine(webglOutDir, "index.html");
            if (!File.Exists(indexPath)) return;
            var html = File.ReadAllText(indexPath);
            html = html.Replace("<title>Unity Web Player | client</title>", "<title>灵铳镇地宫 · Unity WebGL</title>");
            if (!html.Contains("webglContextAttributes"))
            {
                html = html.Replace(
                    "streamingAssetsUrl: \"StreamingAssets\",",
                    "streamingAssetsUrl: \"StreamingAssets\",\n        webglContextAttributes: { preserveDrawingBuffer: true },"
                );
            }
            File.WriteAllText(indexPath, html);
        }

        public static long VerifyInitialPackageBudget(string webglOutDir)
        {
            var buildDir = Path.Combine(webglOutDir, "Build");
            if (!Directory.Exists(buildDir))
            {
                throw new DirectoryNotFoundException($"Missing WebGL Build directory: {buildDir}");
            }
            var files = Directory.GetFiles(buildDir, "*", SearchOption.TopDirectoryOnly).Select(f => new FileInfo(f)).ToArray();
            long total = files.Sum(f => f.Length);
            long coreCodeBytes = files.Where(f => !f.Name.Contains(".data")).Sum(f => f.Length);
            double totalMiB = total / (1024.0 * 1024.0);
            double coreMiB = coreCodeBytes / (1024.0 * 1024.0);
            Debug.Log($"[WebGLBuildPipeline] Core WASM+JS size: {coreMiB:F2} MiB (limit 4.00 MiB) | Combined Build/ (incl. CDN .data): {totalMiB:F2} MiB");
            if (coreCodeBytes > MaxInitialPackageBytes)
            {
                throw new Exception($"WebGL core WASM+JS package {coreMiB:F2} MiB exceeds hard 4.00 MiB Mini-Game initial subpackage budget!");
            }
            if (total > MaxInitialPackageBytes)
            {
                Debug.LogWarning($"[WebGLBuildPipeline] Combined Build/ is {totalMiB:F2} MiB; host *.data.br on CDN so Mini-Game initial package stays at {coreMiB:F2} MiB <= 4.00 MiB.");
            }
            return coreCodeBytes;
        }
    }
}
#endif
