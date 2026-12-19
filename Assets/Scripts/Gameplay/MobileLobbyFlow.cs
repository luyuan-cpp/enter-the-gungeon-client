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
        [SerializeField] private Text statusText;
        [SerializeField] private string defaultNickname = "灵铳道长";
        [SerializeField] private string defaultTemplateCode = "STD001";

        public string CurrentAccountId { get; private set; }
        public string CurrentRoomId { get; private set; }
        public string CurrentBattleWsUri { get; private set; }

        private IPlatformService _platform;

        private void Awake()
        {
            _platform = PlatformServiceFactory.CreateDefault();
            if (networkClient != null)
            {
                networkClient.Initialize(_platform);
                networkClient.OnSocketConnected += HandleSocketConnected;
                networkClient.OnSocketDisconnected += HandleSocketDisconnected;
            }
            if (lobbyPanel != null) lobbyPanel.SetActive(true);
            if (hudRoot != null) hudRoot.SetActive(false);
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
            SetStatus("正在连接平台服并匹配联机房间...");
            QuickStartOnlineCoop(
                defaultNickname,
                defaultTemplateCode,
                uri => SetStatus("匹配成功，正在进入地宫..."),
                err => SetStatus("连接失败: " + err)
            );
        }

        private void HandleSocketConnected()
        {
            if (lobbyPanel != null) lobbyPanel.SetActive(false);
            if (hudRoot != null) hudRoot.SetActive(true);
            SetStatus($"已进入房间 {CurrentRoomId}");
        }

        private void HandleSocketDisconnected(string reason)
        {
            SetStatus("联机断开，自动重连中: " + reason);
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
                    var qmBody = $"{{\"account_id\":\"{CurrentAccountId}\",\"max_players\":4,\"template_code\":\"{tpl}\",\"theme_id\":\"theme_red_lantern_hall\"}}";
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
