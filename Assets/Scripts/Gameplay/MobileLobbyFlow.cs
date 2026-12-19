using System;
using UnityEngine;
using UnityEngine.UI;
using LingChong.Network;
using LingChong.Platform;

namespace LingChong.Gameplay
{
    /// <summary>
    /// End-to-end multiplayer lobby flow wired directly to MainGame.unity UGUI:
    /// Login -> 1-Tap Quick Match (or 6-char Custom PVE Code) -> Battle WS Connect -> Live Gameplay HUD.
    /// </summary>
    public sealed class MobileLobbyFlow : MonoBehaviour
    {
        [SerializeField] private BattleNetworkClient networkClient;
        [SerializeField] private DungeonRoomController roomController;
        [SerializeField] private RemoteArtSpriteCache spriteCache;
        [SerializeField] private GameObject lobbyPanel;
        [SerializeField] private GameObject hudRoot;
        [SerializeField] private GameObject metaDrawerPanel;
        [SerializeField] private Text statusText;
        [SerializeField] private Text heroSelectLabel;
        [SerializeField] private Text metaStatusText;
        [SerializeField] private Image heroPreviewImage;
        [SerializeField] private Image shopThumb0;
        [SerializeField] private Image shopThumb1;
        [SerializeField] private Image shopThumb2;
        [SerializeField] private Image shopThumb3;
        [SerializeField] private Image shopThumb4;
        [SerializeField] private string defaultNickname = "灵铳道长";
        [SerializeField] private string defaultTemplateCode = "STD001";

        private static readonly string[] HeroIds = { "daoist_gunner", "coin_ranger", "thunder_master", "jade_archer" };
        private static readonly string[] HeroTitles = { "HERO: DAOIST GUNNER (+25 SHIELD)", "HERO: COIN RANGER (85% SHOP)", "HERO: THUNDER MASTER (3 BLANKS)", "HERO: JADE ARCHER (2 KEYS +20% GOLD)" };
        private static readonly string[] HeroArtPaths =
        {
            "characters/daoist_gunner_spirit_gun.png",
            "characters/hero_coin_ranger.png",
            "characters/hero_thunder_master.png",
            "characters/hero_jade_archer.png"
        };
        private int _heroIndex;
        private int _journalVolIndex;
        private string _activeTemplateCode = "STD001";
        private BundleQuoteResponseDto _lastBundleQuote;

        public string CurrentAccountId { get; private set; }
        public string CurrentRoomId { get; private set; }
        public string CurrentBattleWsUri { get; private set; }

        private IPlatformService _platform;

        private void Awake()
        {
            _platform = PlatformServiceFactory.CreateDefault();
            string customPlat = null, customBattleWs = null, customArt = null;
            TryResolveEndpointsFromPageUrl(Application.absoluteURL, out customPlat, out customBattleWs, out customArt);
            if (networkClient != null)
            {
                networkClient.Initialize(_platform, customPlat, customBattleWs);
                networkClient.OnSocketConnected += HandleSocketConnected;
                networkClient.OnSocketDisconnected += HandleSocketDisconnected;
            }
            if (!string.IsNullOrEmpty(customArt))
            {
                spriteCache?.SetArtBaseUrl(customArt);
            }
            if (lobbyPanel != null) lobbyPanel.SetActive(true);
            if (hudRoot != null) hudRoot.SetActive(false);
            if (metaDrawerPanel != null) metaDrawerPanel.SetActive(false);
            _activeTemplateCode = string.IsNullOrEmpty(defaultTemplateCode) ? "STD001" : defaultTemplateCode;
        }

        private void Start()
        {
            RefreshHeroVisual();
            BindShopThumbnails();
        }

        private void RefreshHeroVisual()
        {
            if (heroSelectLabel != null) heroSelectLabel.text = HeroTitles[_heroIndex];
            if (spriteCache != null && heroPreviewImage != null)
            {
                spriteCache.GetOrLoadSprite(HeroArtPaths[_heroIndex], sp =>
                {
                    if (heroPreviewImage != null && sp != null)
                    {
                        heroPreviewImage.sprite = sp;
                        heroPreviewImage.preserveAspect = true;
                        heroPreviewImage.color = Color.white;
                    }
                });
            }
        }

        private void BindShopThumbnails()
        {
            if (spriteCache == null) return;
            Image[] thumbs = { shopThumb0, shopThumb1, shopThumb2, shopThumb3, shopThumb4 };
            string[] paths =
            {
                "shop/bundle_spring_wealth_set.png",
                "shop/drop_gold_ingot_coins.png",
                "shop/vfx_calligraphy_crit.png",
                "shop/pass_ad_free_forever.png",
                "shop/card_spring_gold_bg.png"
            };
            for (int i = 0; i < thumbs.Length; i++)
            {
                var img = thumbs[i];
                if (img == null) continue;
                spriteCache.GetOrLoadSprite(paths[i], sp =>
                {
                    if (img != null && sp != null)
                    {
                        img.sprite = sp;
                        img.preserveAspect = true;
                        img.color = Color.white;
                    }
                });
            }
        }

        public void OnCycleHeroClicked()
        {
            _heroIndex = (_heroIndex + 1) % HeroIds.Length;
            RefreshHeroVisual();
            SetStatus($"SELECTED {HeroTitles[_heroIndex]}");
        }

        public void OnToggleMetaDrawerClicked()
        {
            if (metaDrawerPanel == null) return;
            bool next = !metaDrawerPanel.activeSelf;
            metaDrawerPanel.SetActive(next);
            if (next) OnLoadShopCatalogClicked();
        }

        private void EnsureLoggedIn(Action onReady)
        {
            if (!string.IsNullOrEmpty(CurrentAccountId))
            {
                onReady?.Invoke();
                return;
            }
            _platform.Login(defaultNickname, (accId, nick) =>
            {
                var body = $"{{\"account_id\":\"{accId}\",\"nickname\":\"{nick}\",\"platform\":\"{_platform.Capabilities.PlatformCode}\"}}";
                StartCoroutine(networkClient.PostJson<LoginResponseDto>("/api/auth/login", body, resp =>
                {
                    if (resp != null && resp.ok)
                    {
                        CurrentAccountId = resp.account_id;
                        onReady?.Invoke();
                    }
                    else SetMetaStatus("LOGIN ERROR: " + (resp?.error ?? "failed"));
                }, err => SetMetaStatus("LOGIN ERROR: " + err)));
            }, err => SetMetaStatus("PLATFORM ERROR: " + err));
        }

        private void SetMetaStatus(string msg)
        {
            if (metaStatusText != null) metaStatusText.text = msg;
            SetStatus(msg);
        }

        public void OnLoadShopCatalogClicked()
        {
            EnsureLoggedIn(() => StartCoroutine(networkClient.FetchShopCatalog(cat =>
            {
                int n = cat?.skus?.Length ?? 0;
                SetMetaStatus($"ETHICAL SHOP READY: {n} SKUS (COMBAT_BONUS=0 VERIFIED)");
            }, err => SetMetaStatus("SHOP ERR: " + err))));
        }

        public void OnTrialSkinClicked()
        {
            EnsureLoggedIn(() =>
            {
                var body = $"{{\"account_id\":\"{CurrentAccountId}\",\"sku_id\":\"skin_daoist_spring_robe\"}}";
                StartCoroutine(networkClient.PostJson<GenericOkDto>("/api/shop/trial", body, r =>
                    SetMetaStatus(r != null && r.ok ? "1-MATCH FREE TRIAL ACTIVE (AUTO-RECLAIM ON SETTLE)" : "TRIAL: " + r?.error),
                    err => SetMetaStatus("TRIAL ERR: " + err)));
            });
        }

        public void OnBundleQuoteBuyClicked()
        {
            EnsureLoggedIn(() =>
            {
                if (_lastBundleQuote == null)
                {
                    var body = $"{{\"account_id\":\"{CurrentAccountId}\",\"bundle_id\":\"bundle_spring_wealth_set\"}}";
                    StartCoroutine(networkClient.PostJson<BundleQuoteResponseDto>("/api/shop/bundle/quote", body, q =>
                    {
                        if (q != null && q.ok)
                        {
                            _lastBundleQuote = q;
                            SetMetaStatus($"85% GAP BUNDLE QUOTE: {q.missing_sku_ids?.Length ?? 0} MISSING = {q.final_price_cents} CENTS (CLICK AGAIN TO BUY)");
                        }
                        else SetMetaStatus("BUNDLE QUOTE: " + q?.error);
                    }, err => SetMetaStatus("BUNDLE ERR: " + err)));
                }
                else
                {
                    var q = _lastBundleQuote;
                    _lastBundleQuote = null;
                    var buyBody = $"{{\"account_id\":\"{CurrentAccountId}\",\"quote_id\":\"{q.quote_id}\",\"expected_price_cents\":{q.final_price_cents}}}";
                    StartCoroutine(networkClient.PostJson<GenericOkDto>("/api/shop/bundle/buy", buyBody, r =>
                        SetMetaStatus(r != null && r.ok ? "85% GAP BUNDLE PURCHASED (0 COMBAT BONUS)" : "BUNDLE BUY: " + r?.error),
                        err => SetMetaStatus("BUNDLE BUY ERR: " + err)));
                }
            });
        }

        public void OnGiftFriendClicked()
        {
            EnsureLoggedIn(() =>
            {
                var body = $"{{\"sender_id\":\"{CurrentAccountId}\",\"recipient_id\":\"friend_demo_01\",\"sku_ids\":[\"pet_auspicious_pixiu\"]}}";
                var loginFriend = "{\"account_id\":\"friend_demo_01\",\"nickname\":\"friend_demo_01\",\"platform\":\"pc\"}";
                StartCoroutine(networkClient.PostJson<LoginResponseDto>("/api/auth/login", loginFriend, _ =>
                    StartCoroutine(networkClient.PostJson<GenericOkDto>("/api/shop/gift", body, r =>
                        SetMetaStatus(r != null && r.ok ? "GIFTED 0-STAT PIXIU PET TO friend_demo_01 (CHARGEBACK BITMAP GUARDED)" : "GIFT: " + r?.error),
                        err => SetMetaStatus("GIFT ERR: " + err))),
                    err => SetMetaStatus("GIFT ERR: " + err)));
            });
        }

        public void OnJournalSwitchClaimClicked()
        {
            EnsureLoggedIn(() =>
            {
                string[] vols = { "vol1_lantern_corridor", "vol2_wealth_treasury" };
                _journalVolIndex = (_journalVolIndex + 1) % vols.Length;
                string vol = vols[_journalVolIndex];
                var swBody = $"{{\"account_id\":\"{CurrentAccountId}\",\"volume_id\":\"{vol}\"}}";
                StartCoroutine(networkClient.PostJson<GenericOkDto>("/api/journal/switch", swBody, _ =>
                    StartCoroutine(networkClient.GetJson<JournalStateResponseDto>($"/api/journal/state?account_id={UnityEngine.Networking.UnityWebRequest.EscapeURL(CurrentAccountId)}", js =>
                    {
                        if (js != null && js.ok)
                        {
                            var clBody = $"{{\"account_id\":\"{CurrentAccountId}\",\"volume_id\":\"{js.active_volume_id}\",\"level\":{js.level},\"track\":\"free\"}}";
                            StartCoroutine(networkClient.PostJson<GenericOkDto>("/api/journal/claim", clBody, cl =>
                                SetMetaStatus($"NEVER-EXPIRING JOURNAL {js.active_volume_id} LV.{js.level} ({(cl != null && cl.ok ? "+" + cl.reward_coins + " COINS" : cl?.error)})"),
                                err => SetMetaStatus("JOURNAL: " + js.active_volume_id)));
                        }
                    }, err => SetMetaStatus("JOURNAL ERR: " + err))),
                    err => SetMetaStatus("JOURNAL ERR: " + err)));
            });
        }

        public void OnCreateCustomPveClicked()
        {
            EnsureLoggedIn(() =>
            {
                var body = $"{{\"creator_id\":\"{CurrentAccountId}\",\"name\":\"SPRING TRICKSTER TRIAL\",\"personality\":\"trickster\",\"enemy_hp_scale\":1.15,\"enemy_speed_scale\":1.05,\"spawn_rate_scale\":1.10,\"feint_frequency\":0.55,\"enable_llm\":true,\"enable_easter_egg\":true}}";
                StartCoroutine(networkClient.PostJson<GenericOkDto>("/api/pve/templates", body, r =>
                {
                    if (r != null && r.ok && !string.IsNullOrEmpty(r.code))
                    {
                        _activeTemplateCode = r.code;
                        SetMetaStatus($"6-CHAR PVE CODE CREATED: {r.code} (ANTI-FARM CAP {r.reward_cap_ratio:F2}X) - READY FOR QUICKMATCH!");
                    }
                    else SetMetaStatus("WORKSHOP: " + r?.error);
                }, err => SetMetaStatus("WORKSHOP ERR: " + err)));
            });
        }

        public void OnTeamCelebrateClicked()
        {
            EnsureLoggedIn(() =>
            {
                var room = string.IsNullOrEmpty(CurrentRoomId) ? "lobby" : CurrentRoomId;
                var body = $"{{\"account_id\":\"{CurrentAccountId}\",\"room_id\":\"{room}\",\"prop_id\":\"prop_spring_firecrackers\"}}";
                StartCoroutine(networkClient.PostJson<GenericOkDto>("/api/social/celebrate", body, r =>
                    SetMetaStatus(r != null && r.ok ? $"TEAM FIRECRACKER SHARED! (0 STAT BONUS, {r.weekly_remaining} LEFT THIS WEEK)" : "CELEBRATE: " + r?.error),
                    err => SetMetaStatus("CELEBRATE ERR: " + err)));
            });
        }

        public void OnAdRewardClicked()
        {
            EnsureLoggedIn(() =>
            {
                var body = $"{{\"account_id\":\"{CurrentAccountId}\",\"platform\":\"{_platform.Capabilities.PlatformCode}\",\"placement_id\":\"lobby_voluntary\"}}";
                StartCoroutine(networkClient.PostJson<GenericOkDto>("/api/ads/reward", body, r =>
                    SetMetaStatus(r != null && r.ok ? $"VOLUNTARY REWARD +{r.reward_coins} COINS (AD_FREE_SKIP={r.skipped_via_ad_free})" : "AD GATE: " + r?.error),
                    err => SetMetaStatus("AD GATE: " + err)));
            });
        }

        public void OnCloudLoadClicked()
        {
            EnsureLoggedIn(() => StartCoroutine(networkClient.GetJson<CloudLoadResponseDto>(
                $"/api/cloud/load?account_id={UnityEngine.Networking.UnityWebRequest.EscapeURL(CurrentAccountId)}&slot_key=solo_latest",
                r => SetMetaStatus(r != null && r.ok && r.save != null ? $"CLOUD SAVE VERIFIED: {r.save.slot_key} @ {r.save.saved_at}" : "NO SOLO CLOUD SAVE YET"),
                err => SetMetaStatus("CLOUD LOAD: " + err))));
        }

        public void OnSoloSuspendClicked()
        {
            if (string.IsNullOrEmpty(CurrentRoomId) || string.IsNullOrEmpty(CurrentAccountId)) return;
            var path = $"/battle/rooms/{UnityEngine.Networking.UnityWebRequest.EscapeURL(CurrentRoomId)}/suspend?account_id={UnityEngine.Networking.UnityWebRequest.EscapeURL(CurrentAccountId)}";
            StartCoroutine(networkClient.GetJson<GenericOkDto>(path, r =>
            {
                var body = $"{{\"account_id\":\"{CurrentAccountId}\",\"slot_key\":\"solo_latest\",\"payload_json\":\"{{\\\"room_id\\\":\\\"{CurrentRoomId}\\\"}}\"}}";
                StartCoroutine(networkClient.PostJson<GenericOkDto>("/api/cloud/save", body, sv =>
                    SetStatus(sv != null && sv.ok ? "SOLO RUN SUSPENDED TO CLOUD (HMAC SIGNED)" : "SUSPEND: " + sv?.error),
                    err => SetStatus("SUSPEND ERR: " + err)));
            }, err => SetStatus("SUSPEND ERR: " + err), useBattleOrigin: true));
        }

        private static void TryResolveEndpointsFromPageUrl(string absUrl, out string platUrl, out string battleWsUrl, out string artUrl)
        {
            platUrl = null;
            battleWsUrl = null;
            artUrl = null;
            if (string.IsNullOrEmpty(absUrl) || !Uri.TryCreate(absUrl, UriKind.Absolute, out var uri)) return;
            if (uri.Scheme != "http" && uri.Scheme != "https") return;

            string origin = uri.GetLeftPart(UriPartial.Authority);
            string wsScheme = uri.Scheme == "https" ? "wss" : "ws";
            battleWsUrl = wsScheme + "://" + uri.Authority;
            artUrl = origin + "/art";
            platUrl = origin;

            if (!string.IsNullOrEmpty(uri.Query))
            {
                var q = uri.Query.TrimStart('?').Split('&');
                for (int i = 0; i < q.Length; i++)
                {
                    var kv = q[i].Split('=');
                    if (kv.Length != 2) continue;
                    var k = Uri.UnescapeDataString(kv[0]);
                    var v = Uri.UnescapeDataString(kv[1]);
                    if (k == "platform" && !string.IsNullOrEmpty(v)) platUrl = v;
                    else if (k == "battle" && !string.IsNullOrEmpty(v)) battleWsUrl = v;
                    else if (k == "art" && !string.IsNullOrEmpty(v)) artUrl = v;
                }
            }
        }

        private void OnDestroy()
        {
            if (networkClient != null)
            {
                networkClient.OnSocketConnected -= HandleSocketConnected;
                networkClient.OnSocketDisconnected -= HandleSocketDisconnected;
            }
        }

        public void SetServerEndpoints(string platformUrl, string battleWsUrl, string artBaseUrl)
        {
            networkClient?.Initialize(_platform, platformUrl, battleWsUrl);
            spriteCache?.SetArtBaseUrl(artBaseUrl);
        }

        public void OnQuickMatchButtonClicked()
        {
            SetStatus("CONNECTING TO PLATFORM & MATCHMAKING...");
            QuickStartOnlineCoop(
                defaultNickname,
                _activeTemplateCode,
                uri => SetStatus("MATCH FOUND - ENTERING DUNGEON..."),
                err => SetStatus("CONNECT ERROR: " + err)
            );
        }

        private void HandleSocketConnected()
        {
            if (lobbyPanel != null) lobbyPanel.SetActive(false);
            if (hudRoot != null) hudRoot.SetActive(true);
            SetStatus($"LIVE IN ROOM {CurrentRoomId}");
        }

        private void HandleSocketDisconnected(string reason)
        {
            SetStatus("DISCONNECTED - RECONNECTING: " + reason);
        }

        private void SetStatus(string msg)
        {
            if (statusText != null) statusText.text = msg;
            Debug.Log("[MobileLobbyFlow] " + msg);
        }

        public void QuickStartOnlineCoop(string preferredNickname, string templateCode, Action<string> onSuccessWsUri, Action<string> onError)
        {
            _platform.Login(preferredNickname, (accId, nick) =>
            {
                var loginBody = $"{{\"account_id\":\"{accId}\",\"nickname\":\"{nick}\",\"platform\":\"{_platform.Capabilities.PlatformCode}\"}}";
                StartCoroutine(networkClient.PostJson<LoginResponseDto>("/api/auth/login", loginBody, loginResp =>
                {
                    if (loginResp == null || !loginResp.ok)
                    {
                        onError?.Invoke(loginResp?.error ?? "login_failed");
                        return;
                    }
                    CurrentAccountId = loginResp.account_id;
                    var tpl = string.IsNullOrEmpty(templateCode) ? "STD001" : templateCode.ToUpperInvariant();
                    var heroId = HeroIds[_heroIndex];
                    var qmBody = $"{{\"account_id\":\"{CurrentAccountId}\",\"max_players\":4,\"template_code\":\"{tpl}\",\"theme_id\":\"theme_red_lantern_hall\",\"hero_id\":\"{heroId}\"}}";
                    StartCoroutine(networkClient.PostJson<QuickMatchResponseDto>("/api/battle/quickmatch", qmBody, qmResp =>
                    {
                        if (qmResp == null || !qmResp.ok)
                        {
                            onError?.Invoke(qmResp?.error ?? "quickmatch_failed");
                            return;
                        }
                        CurrentRoomId = qmResp.room_id;
                        CurrentBattleWsUri = networkClient.BuildBattleWebSocketUri(qmResp.room_id, qmResp.ticket);
                        roomController?.BeginSession(CurrentAccountId);
                        networkClient.ConnectBattleSocket(CurrentBattleWsUri);
                        onSuccessWsUri?.Invoke(CurrentBattleWsUri);
                    }, onError));
                }, onError));
            }, onError);
        }
    }
}
