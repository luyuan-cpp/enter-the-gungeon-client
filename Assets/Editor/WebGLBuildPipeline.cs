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
                18, TextAnchor.MiddleLeft, GameHudBootstrap.PaletteCreamText, new Vector2(0.02f, 0.12f), new Vector2(0.24f, 0.48f));
            var coinText = CreateText("CoinLabel", topBar.transform, "COINS 30",
                18, TextAnchor.MiddleRight, GameHudBootstrap.PaletteGoldTrim, new Vector2(0.76f, 0.52f), new Vector2(0.98f, 0.90f));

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

            // 3C. Intermission Spirit Shop Bar (with Reroll / Fortune Altar / Next Room)
            var shopPanel = CreatePanel("SpiritShopPanel", hudRootGo.transform, GameHudBootstrap.PaletteJadeBg,
                new Vector2(0.22f, 0.06f), new Vector2(0.72f, 0.22f));
            var btnReroll = CreateButton("RerollButton", shopPanel.transform, "REROLL (15)", new Color(0.16f, 0.54f, 0.46f, 1f),
                new Vector2(0.04f, 0.18f), new Vector2(0.32f, 0.82f));
            var btnAltar = CreateButton("AltarButton", shopPanel.transform, "ALTAR (-25HP)", GameHudBootstrap.PaletteVermilion,
                new Vector2(0.36f, 0.18f), new Vector2(0.64f, 0.82f));
            var btnNextRoom = CreateButton("NextRoomButton", shopPanel.transform, "NEXT ROOM", GameHudBootstrap.PaletteGoldTrim,
                new Vector2(0.68f, 0.18f), new Vector2(0.96f, 0.82f));
            shopPanel.SetActive(false);

            // 3D. Lobby Overlay Panel (default active, gamepad-focused QuickMatch CTA)
            var lobbyPanel = CreatePanel("LobbyOverlayPanel", safeGo.transform, GameHudBootstrap.PaletteJadeBg,
                new Vector2(0.22f, 0.20f), new Vector2(0.78f, 0.82f));
            CreateText("LobbyTitle", lobbyPanel.transform, "LINGCHONG DUNGEON CO-OP (2-4P)",
                36, TextAnchor.MiddleCenter, GameHudBootstrap.PaletteGoldTrim, new Vector2(0.08f, 0.72f), new Vector2(0.92f, 0.92f));
            var btnQuickMatch = CreateButton("QuickMatchButton", lobbyPanel.transform, "QUICK MATCH / 1-TAP CO-OP",
                GameHudBootstrap.PaletteVermilion, new Vector2(0.18f, 0.36f), new Vector2(0.82f, 0.58f));
            var lobbyStatusText = CreateText("LobbyStatusText", lobbyPanel.transform, "FREE 0-STAT GOLDEN TOAD PET READY",
                20, TextAnchor.MiddleCenter, GameHudBootstrap.PaletteCreamText, new Vector2(0.08f, 0.12f), new Vector2(0.92f, 0.30f));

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
            WireField(dualStickHud, "weaponLabel", weaponText);
            WireField(dualStickHud, "coinLabel", coinText);
            WireField(dualStickHud, "roomBannerLabel", roomBannerText);
            WireField(dualStickHud, "spiritShopPanel", shopPanel);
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
            WireField(lobbyFlow, "statusText", lobbyStatusText);

            var leftDrag = leftStickBase.AddComponent<VirtualStickDragHandler>();
            WireField(leftDrag, "hud", dualStickHud);
            var rightDrag = rightStickBase.AddComponent<VirtualStickDragHandler>();
            WireField(rightDrag, "hud", dualStickHud);
            var rightSo = new SerializedObject(rightDrag);
            rightSo.FindProperty("isRightFireStick").boolValue = true;
            rightSo.ApplyModifiedPropertiesWithoutUndo();

            // Wire persistent UGUI button click listeners into scene YAML
            UnityEventTools.AddPersistentListener(btnQuickMatch.onClick, lobbyFlow.OnQuickMatchButtonClicked);
            UnityEventTools.AddPersistentListener(btnRoll.onClick, dualStickHud.OnDodgeButtonPressed);
            UnityEventTools.AddPersistentListener(btnWeapon.onClick, dualStickHud.OnSwitchWeaponPressed);
            UnityEventTools.AddPersistentListener(btnAutoAim.onClick, dualStickHud.OnToggleAutoAimPressed);
            UnityEventTools.AddPersistentListener(btnReroll.onClick, dualStickHud.OnShopRerollPressed);
            UnityEventTools.AddPersistentListener(btnAltar.onClick, dualStickHud.OnUseAltarPressed);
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
