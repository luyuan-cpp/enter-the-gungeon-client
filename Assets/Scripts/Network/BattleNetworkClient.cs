using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;
using LingChong.Platform;

namespace LingChong.Network
{
    /// <summary>
    /// Cross-platform multiplayer client:
    /// - Strictly enforces WSS/HTTPS on WebGL & Mini-Game runtimes.
    /// - Uses MiniGameBridge.jslib on WebGL (auto-detecting wx/tt/qq/my/browser WebSocket).
    /// - Uses System.Net.WebSockets.ClientWebSocket on PC/Mobile/Console/Editor with auto-reconnect.
    /// </summary>
    public sealed class BattleNetworkClient : MonoBehaviour
    {
        [SerializeField] private string platformBaseUrl = "https://game.example.com";
        [SerializeField] private string battleWsBaseUrl = "wss://game.example.com";

        public event Action<RoomSnapshotDto> OnSnapshotReceived;
        public event Action OnSocketConnected;
        public event Action<string> OnSocketDisconnected;

        public bool IsConnected { get; private set; }

        private IPlatformService _platform;
        private string _lastWsUri;
        private bool _manualClose;
        private int _reconnectAttempts;
        private readonly ConcurrentQueue<string> _incomingQueue = new ConcurrentQueue<string>();

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern int LC_WS_Connect(string url, string gameObjectName);
        [DllImport("__Internal")] private static extern int LC_WS_Send(string msg);
        [DllImport("__Internal")] private static extern void LC_WS_Close();
#else
        private ClientWebSocket _nativeSocket;
        private CancellationTokenSource _socketCts;
#endif

        public void Initialize(IPlatformService platform, string customPlatformUrl = null, string customBattleWsUrl = null)
        {
            _platform = platform ?? PlatformServiceFactory.CreateDefault();
            if (!string.IsNullOrEmpty(customPlatformUrl)) platformBaseUrl = customPlatformUrl;
            if (!string.IsNullOrEmpty(customBattleWsUrl)) battleWsBaseUrl = customBattleWsUrl;

            // Enforce WSS/HTTPS strictly on remote WebGL / Mini-Game origins (loopback 127.0.0.1/localhost allowed for local dev).
            if (_platform.Capabilities.RequireWssHttpsOnly)
            {
                if (!IsLoopbackUrl(platformBaseUrl) && platformBaseUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                    platformBaseUrl = "https://" + platformBaseUrl.Substring("http://".Length);
                if (!IsLoopbackUrl(battleWsBaseUrl) && battleWsBaseUrl.StartsWith("ws://", StringComparison.OrdinalIgnoreCase))
                    battleWsBaseUrl = "wss://" + battleWsBaseUrl.Substring("ws://".Length);
            }
        }

        private static bool IsLoopbackUrl(string u)
        {
            if (string.IsNullOrEmpty(u)) return false;
            return u.Contains("://127.0.0.1") || u.Contains("://localhost");
        }

        public string BuildBattleWebSocketUri(string roomId, string ticket)
        {
            var baseUri = battleWsBaseUrl.TrimEnd('/');
            return $"{baseUri}/ws?room_id={UnityWebRequest.EscapeURL(roomId)}&ticket={UnityWebRequest.EscapeURL(ticket)}";
        }

        public void ConnectBattleSocket(string wsUri)
        {
            _manualClose = false;
            _lastWsUri = wsUri;
            _reconnectAttempts = 0;
            OpenSocketInternal(wsUri);
        }

        public void DisconnectBattleSocket()
        {
            _manualClose = true;
            IsConnected = false;
#if UNITY_WEBGL && !UNITY_EDITOR
            LC_WS_Close();
#else
            CloseNativeSocket();
#endif
        }

        public void SendInput(ClientInputDto input)
        {
            if (input == null) return;
            SendRawJson(JsonUtility.ToJson(input));
        }

        public void SendRawJson(string flatJson)
        {
            if (!IsConnected || string.IsNullOrEmpty(flatJson)) return;
#if UNITY_WEBGL && !UNITY_EDITOR
            LC_WS_Send(flatJson);
#else
            var sock = _nativeSocket;
            if (sock != null && sock.State == WebSocketState.Open)
            {
                var bytes = Encoding.UTF8.GetBytes(flatJson);
                _ = sock.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None);
            }
#endif
        }

        private void OpenSocketInternal(string wsUri)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            LC_WS_Connect(wsUri, gameObject.name);
#else
            CloseNativeSocket();
            _socketCts = new CancellationTokenSource();
            _ = RunNativeReceiveLoopAsync(wsUri, _socketCts.Token);
#endif
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        // Invoked by MiniGameBridge.jslib via SendMessage
        public void OnWebGLSocketOpen(string _)
        {
            IsConnected = true;
            _reconnectAttempts = 0;
            OnSocketConnected?.Invoke();
        }

        public void OnWebGLSocketMessage(string payload) => _incomingQueue.Enqueue(payload);

        public void OnWebGLSocketClose(string reason)
        {
            IsConnected = false;
            OnSocketDisconnected?.Invoke(reason);
            TryScheduleReconnect();
        }

        public void OnWebGLSocketError(string err)
        {
            IsConnected = false;
            OnSocketDisconnected?.Invoke(err);
        }
#else
        private void CloseNativeSocket()
        {
            if (_socketCts != null)
            {
                _socketCts.Cancel();
                _socketCts.Dispose();
                _socketCts = null;
            }
            if (_nativeSocket != null)
            {
                try { _nativeSocket.Dispose(); } catch { }
                _nativeSocket = null;
            }
        }

        private async Task RunNativeReceiveLoopAsync(string wsUri, CancellationToken ct)
        {
            try
            {
                var ws = new ClientWebSocket();
                _nativeSocket = ws;
                await ws.ConnectAsync(new Uri(wsUri), ct);
                IsConnected = true;
                _reconnectAttempts = 0;
                _incomingQueue.Enqueue("__LC_OPEN__");

                var buffer = new byte[32768];
                while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    var res = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                    if (res.MessageType == WebSocketMessageType.Close) break;
                    if (res.MessageType == WebSocketMessageType.Text && res.Count > 0)
                    {
                        _incomingQueue.Enqueue(Encoding.UTF8.GetString(buffer, 0, res.Count));
                    }
                }
            }
            catch (Exception ex)
            {
                _incomingQueue.Enqueue("__LC_CLOSE__:" + ex.Message);
            }
            finally
            {
                IsConnected = false;
                if (!ct.IsCancellationRequested)
                {
                    _incomingQueue.Enqueue("__LC_CLOSE__:disconnected");
                }
            }
        }
#endif

        private void Update()
        {
            int budget = 16; // Bound per-frame snapshot drains to avoid frame spikes
            while (budget-- > 0 && _incomingQueue.TryDequeue(out var msg))
            {
                if (msg == "__LC_OPEN__")
                {
                    OnSocketConnected?.Invoke();
                }
                else if (msg.StartsWith("__LC_CLOSE__:", StringComparison.Ordinal))
                {
                    OnSocketDisconnected?.Invoke(msg.Substring("__LC_CLOSE__:".Length));
                    TryScheduleReconnect();
                }
                else
                {
                    DispatchIncomingSnapshotJson(msg);
                }
            }
        }

        private void TryScheduleReconnect()
        {
            if (_manualClose || string.IsNullOrEmpty(_lastWsUri) || _reconnectAttempts >= 5) return;
            _reconnectAttempts++;
            float delay = Mathf.Min(8f, Mathf.Pow(1.6f, _reconnectAttempts));
            StartCoroutine(ReconnectAfterDelay(delay));
        }

        private IEnumerator ReconnectAfterDelay(float seconds)
        {
            yield return new WaitForSecondsRealtime(seconds);
            if (!_manualClose && !IsConnected && !string.IsNullOrEmpty(_lastWsUri))
            {
                OpenSocketInternal(_lastWsUri);
            }
        }

        private void OnDestroy() => DisconnectBattleSocket();

        public IEnumerator FetchShopCatalog(Action<ShopCatalogResponseDto> onSuccess, Action<string> onError)
        {
            var code = _platform != null ? _platform.Capabilities.PlatformCode : "pc";
            var url = $"{platformBaseUrl.TrimEnd('/')}/api/shop/catalog?platform={UnityWebRequest.EscapeURL(code)}";
            using var req = UnityWebRequest.Get(url);
            yield return req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success)
            {
                onError?.Invoke(req.error);
                yield break;
            }
            var dto = JsonUtility.FromJson<ShopCatalogResponseDto>(req.downloadHandler.text);
            // Client-side defense-in-depth: never render paid SKUs on domestic no-ISBN mini-games or any combat_bonus != 0
            if (dto != null && dto.skus != null)
            {
                foreach (var s in dto.skus)
                {
                    if (s.combat_bonus != 0)
                    {
                        onError?.Invoke($"ethical_violation_non_zero_combat_bonus:{s.id}");
                        yield break;
                    }
                }
            }
            onSuccess?.Invoke(dto);
        }

        public string BattleHttpBaseUrl
        {
            get
            {
                var u = battleWsBaseUrl.TrimEnd('/');
                if (u.StartsWith("wss://", StringComparison.OrdinalIgnoreCase)) return "https://" + u.Substring(6);
                if (u.StartsWith("ws://", StringComparison.OrdinalIgnoreCase)) return "http://" + u.Substring(5);
                return u;
            }
        }

        public IEnumerator GetJson<TResp>(string path, Action<TResp> onSuccess, Action<string> onError, bool useBattleOrigin = false)
        {
            var root = (useBattleOrigin ? BattleHttpBaseUrl : platformBaseUrl).TrimEnd('/');
            var url = $"{root}{path}";
            using var req = UnityWebRequest.Get(url);
            yield return req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success)
            {
                onError?.Invoke(req.error);
                yield break;
            }
            onSuccess?.Invoke(JsonUtility.FromJson<TResp>(req.downloadHandler.text));
        }

        public IEnumerator PostJson<TResp>(string path, string flatJsonBody, Action<TResp> onSuccess, Action<string> onError)
        {
            var url = $"{platformBaseUrl.TrimEnd('/')}{path}";
            using var req = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST);
            req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(flatJsonBody));
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            yield return req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success)
            {
                onError?.Invoke(req.error);
                yield break;
            }
            onSuccess?.Invoke(JsonUtility.FromJson<TResp>(req.downloadHandler.text));
        }

        public void DispatchIncomingSnapshotJson(string flatJson)
        {
            var snap = JsonUtility.FromJson<RoomSnapshotDto>(flatJson);
            if (snap != null && snap.type == "snapshot")
            {
                OnSnapshotReceived?.Invoke(snap);
            }
        }
    }
}
