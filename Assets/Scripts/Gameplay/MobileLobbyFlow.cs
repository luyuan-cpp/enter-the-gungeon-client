using System;
using UnityEngine;
using LingChong.Network;
using LingChong.Platform;

namespace LingChong.Gameplay
{
    /// <summary>
    /// End-to-end mobile multiplayer lobby flow:
    /// Login -> 1-Tap Quick Match (or 6-char Custom PVE Code) -> Battle WS URI -> Match Settlement.
    /// </summary>
    public sealed class MobileLobbyFlow : MonoBehaviour
    {
        [SerializeField] private BattleNetworkClient networkClient;
        [SerializeField] private DungeonRoomController roomController;

        public string CurrentAccountId { get; private set; }
        public string CurrentRoomId { get; private set; }
        public string CurrentBattleWsUri { get; private set; }

        private IPlatformService _platform;

        private void Awake()
        {
            _platform = PlatformServiceFactory.CreateDefault();
            networkClient?.Initialize(_platform);
        }

        public void QuickStartOnlineCoop(string preferredNickname, string templateCode, Action<string> onReadyWsUri, Action<string> onError)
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
                        onReadyWsUri?.Invoke(CurrentBattleWsUri);
                    }, onError));
                }, onError));
            }, onError);
        }
    }
}
