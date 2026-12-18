using System;
using UnityEngine;

namespace LingChong.Platform
{
    public enum RuntimeBaseKind
    {
        DesktopPC,
        MobileNative,
        WebGLMiniGame,
        ConsoleReserved
    }

    public enum InputScheme
    {
        KeyboardMouse,
        Gamepad,
        TouchDualStick
    }

    [Serializable]
    public struct PlatformCapabilities
    {
        public RuntimeBaseKind RuntimeBase;
        public string PlatformCode;        // "pc" | "mobile" | "minigame_cn" | "minigame_global" | "console"
        public InputScheme DefaultInput;
        public bool RealMoneyIAPVisible;   // Physically false on domestic no-ISBN mini-games
        public bool VoluntaryAdAllowed;    // Always false unless mini-game & feature gate enabled
        public bool RequireWssHttpsOnly;   // True on WebGL/Mini-Games
    }

    public interface IPlatformService
    {
        PlatformCapabilities Capabilities { get; }
        void Login(string preferredNickname, Action<string, string> onSuccess, Action<string> onError);
        void InviteFriends(string roomId, string templateCode);
        void PurchaseCosmetic(string skuId, Action<string> onReceipt, Action<string> onError);
        void ShowVoluntaryRewardedAd(string placement, Action onCompleted, Action<string> onSkippedOrDenied);
        void SaveCloudProgress(string key, string flatJson);
        void ReportTelemetry(string eventName, string flatJson);
    }

    public sealed class DesktopPlatformService : IPlatformService
    {
        public PlatformCapabilities Capabilities => new PlatformCapabilities
        {
            RuntimeBase = RuntimeBaseKind.DesktopPC,
            PlatformCode = "pc",
            DefaultInput = InputScheme.KeyboardMouse,
            RealMoneyIAPVisible = true,
            VoluntaryAdAllowed = false,
            RequireWssHttpsOnly = false
        };

        public void Login(string preferredNickname, Action<string, string> onSuccess, Action<string> onError)
        {
            var id = "pc_" + SystemInfo.deviceUniqueIdentifier.Substring(0, Math.Min(8, SystemInfo.deviceUniqueIdentifier.Length));
            onSuccess?.Invoke(id, string.IsNullOrEmpty(preferredNickname) ? "灵铳道友" : preferredNickname);
        }

        public void InviteFriends(string roomId, string templateCode)
        {
            Debug.Log($"[Invite] 灵铳镇地宫开黑房:{roomId}|模板码:{templateCode}");
        }

        public void PurchaseCosmetic(string skuId, Action<string> onReceipt, Action<string> onError)
        {
            onReceipt?.Invoke("sandbox_desktop_receipt_" + skuId);
        }

        public void ShowVoluntaryRewardedAd(string placement, Action onCompleted, Action<string> onSkippedOrDenied)
        {
            onSkippedOrDenied?.Invoke("ads_disabled_on_desktop");
        }

        public void SaveCloudProgress(string key, string flatJson) => PlayerPrefs.SetString("cloud_" + key, flatJson);
        public void ReportTelemetry(string eventName, string flatJson) => Debug.Log($"[Telemetry:PC] {eventName} {flatJson}");
    }

    public sealed class MobilePlatformService : IPlatformService
    {
        public PlatformCapabilities Capabilities => new PlatformCapabilities
        {
            RuntimeBase = RuntimeBaseKind.MobileNative,
            PlatformCode = "mobile",
            DefaultInput = InputScheme.TouchDualStick,
            RealMoneyIAPVisible = true,
            VoluntaryAdAllowed = false,
            RequireWssHttpsOnly = false
        };

        public void Login(string preferredNickname, Action<string, string> onSuccess, Action<string> onError)
        {
            var id = "mob_" + SystemInfo.deviceUniqueIdentifier.Substring(0, Math.Min(8, SystemInfo.deviceUniqueIdentifier.Length));
            onSuccess?.Invoke(id, string.IsNullOrEmpty(preferredNickname) ? "掌中道友" : preferredNickname);
        }

        public void InviteFriends(string roomId, string templateCode)
        {
            Debug.Log($"[Invite] 灵铳镇地宫开黑房:{roomId}|模板码:{templateCode}");
        }

        public void PurchaseCosmetic(string skuId, Action<string> onReceipt, Action<string> onError)
        {
            onReceipt?.Invoke("sandbox_mobile_receipt_" + skuId);
        }

        public void ShowVoluntaryRewardedAd(string placement, Action onCompleted, Action<string> onSkippedOrDenied)
        {
            onSkippedOrDenied?.Invoke("ads_disabled_by_default");
        }

        public void SaveCloudProgress(string key, string flatJson) => PlayerPrefs.SetString("cloud_" + key, flatJson);
        public void ReportTelemetry(string eventName, string flatJson) => Debug.Log($"[Telemetry:Mobile] {eventName} {flatJson}");
    }

    public sealed class WebGLMiniGamePlatformService : IPlatformService
    {
        private readonly bool _domesticNoIsbn;
        private readonly bool _adFeatureEnabled;

        public WebGLMiniGamePlatformService(bool domesticNoIsbn = true, bool adFeatureEnabled = false)
        {
            _domesticNoIsbn = domesticNoIsbn;
            _adFeatureEnabled = adFeatureEnabled;
        }

        public PlatformCapabilities Capabilities => new PlatformCapabilities
        {
            RuntimeBase = RuntimeBaseKind.WebGLMiniGame,
            PlatformCode = _domesticNoIsbn ? "minigame_cn" : "minigame_global",
            DefaultInput = Application.isMobilePlatform ? InputScheme.TouchDualStick : InputScheme.KeyboardMouse,
            RealMoneyIAPVisible = !_domesticNoIsbn, // Physically hide real-money IAP on domestic no-ISBN mini-games
            VoluntaryAdAllowed = _adFeatureEnabled,
            RequireWssHttpsOnly = true
        };

        public void Login(string preferredNickname, Action<string, string> onSuccess, Action<string> onError)
        {
            var id = "wx_" + Guid.NewGuid().ToString("N").Substring(0, 8);
            onSuccess?.Invoke(id, string.IsNullOrEmpty(preferredNickname) ? "小游戏道友" : preferredNickname);
        }

        public void InviteFriends(string roomId, string templateCode)
        {
            Debug.Log($"[MiniGameShare] room={roomId} template={templateCode}");
        }

        public void PurchaseCosmetic(string skuId, Action<string> onReceipt, Action<string> onError)
        {
            if (_domesticNoIsbn)
            {
                onError?.Invoke("iap_physically_hidden_on_minigame_cn");
                return;
            }
            onReceipt?.Invoke("sandbox_webgl_receipt_" + skuId);
        }

        public void ShowVoluntaryRewardedAd(string placement, Action onCompleted, Action<string> onSkippedOrDenied)
        {
            if (!_adFeatureEnabled)
            {
                onSkippedOrDenied?.Invoke("voluntary_ad_disabled");
                return;
            }
            onCompleted?.Invoke();
        }

        public void SaveCloudProgress(string key, string flatJson) => PlayerPrefs.SetString("cloud_" + key, flatJson);
        public void ReportTelemetry(string eventName, string flatJson) => Debug.Log($"[Telemetry:WebGL] {eventName} {flatJson}");
    }

    public static class PlatformServiceFactory
    {
        public static IPlatformService CreateDefault(bool domesticMiniGameNoIsbn = true, bool adEnabled = false)
        {
#if UNITY_WEBGL
            return new WebGLMiniGamePlatformService(domesticMiniGameNoIsbn, adEnabled);
#elif UNITY_ANDROID || UNITY_IOS || UNITY_OPENHARMONY
            return new MobilePlatformService();
#else
            return new DesktopPlatformService();
#endif
        }
    }
}
