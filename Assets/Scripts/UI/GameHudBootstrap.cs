using System.Runtime.InteropServices;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using LingChong.Network;

namespace LingChong.UI
{
    /// <summary>
    /// Guarantees a live UGUI EventSystem, applies device safe area (notch + mini-game top-right capsule avoidance),
    /// locks the 3-tier typography & color visual contract, supports gamepad first-selected focus & TMP fallback,
    /// and drives HUD strictly via snapshot events (zero Update polling).
    /// </summary>
    public sealed class GameHudBootstrap : MonoBehaviour
    {
        // Locked UI Visual Contract palette (Daoist Jade + Spring Gold + Vermilion)
        public static readonly Color PaletteJadeBg = new Color(0.063f, 0.165f, 0.149f, 0.88f);
        public static readonly Color PaletteGoldTrim = new Color(0.961f, 0.784f, 0.357f, 1f);
        public static readonly Color PaletteVermilion = new Color(0.851f, 0.231f, 0.169f, 1f);
        public static readonly Color PaletteCreamText = new Color(1.000f, 0.965f, 0.890f, 1f);

        // Locked 3-tier typography scale (Title / Body / Caption)
        public const float FontSizeTitle = 28f;
        public const float FontSizeBody = 18f;
        public const float FontSizeCaption = 13f;

        [SerializeField] private RectTransform safeAreaRoot;
        [SerializeField] private GameObject defaultGamepadSelected;
        [SerializeField] private Slider hpSlider;
        [SerializeField] private Slider feverSlider;
        [SerializeField] private Text macroCalloutText;
        [SerializeField] private TMP_Text macroCalloutTmp;

        private Rect _lastSafeArea;

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern int LC_GetMiniGameCapsuleTopMargin();
#endif

        private void Awake()
        {
            Application.targetFrameRate = Application.platform == RuntimePlatform.WebGLPlayer ? -1 : 60;
            EnsureEventSystem();
            ApplySafeArea();
        }

        public void BindNetwork(BattleNetworkClient client, string localAccountId)
        {
            if (client == null) return;
            client.OnSnapshotReceived += snap => HandleSnapshot(snap, localAccountId);
        }

        public static EventSystem EnsureEventSystem()
        {
            var existing = FindAnyObjectByType<EventSystem>();
            if (existing != null) return existing;

            var go = new GameObject("EventSystem");
            var es = go.AddComponent<EventSystem>();
            go.AddComponent<StandaloneInputModule>();
            return es;
        }

        public void FocusDefaultForGamepad()
        {
            var es = EnsureEventSystem();
            if (defaultGamepadSelected != null && es != null)
            {
                es.SetSelectedGameObject(defaultGamepadSelected);
            }
        }

        public void ApplySafeArea()
        {
            if (safeAreaRoot == null || Screen.width <= 0 || Screen.height <= 0) return;
            var sa = Screen.safeArea;
            int capsuleTopPx = 0;
#if UNITY_WEBGL && !UNITY_EDITOR
            capsuleTopPx = LC_GetMiniGameCapsuleTopMargin();
#endif
            if (capsuleTopPx > 0)
            {
                float maxSafeY = Mathf.Max(sa.yMin + 100f, Screen.height - capsuleTopPx);
                sa.yMax = Mathf.Min(sa.yMax, maxSafeY);
            }
            if (sa == _lastSafeArea) return;
            _lastSafeArea = sa;

            var min = sa.position;
            var max = sa.position + sa.size;
            min.x /= Screen.width;
            min.y /= Screen.height;
            max.x /= Screen.width;
            max.y /= Screen.height;
            safeAreaRoot.anchorMin = min;
            safeAreaRoot.anchorMax = max;
        }

        private void HandleSnapshot(RoomSnapshotDto snap, string localAccountId)
        {
            if (snap == null) return;
            if (feverSlider != null)
            {
                feverSlider.value = snap.fever_active ? 1f : Mathf.Clamp01(snap.fever_combo / 8f);
            }
            if (!string.IsNullOrEmpty(snap.macro_callout))
            {
                if (macroCalloutText != null) macroCalloutText.text = snap.macro_callout;
                if (macroCalloutTmp != null) macroCalloutTmp.text = snap.macro_callout;
            }
            if (hpSlider != null && snap.players != null)
            {
                for (int i = 0; i < snap.players.Length; i++)
                {
                    var p = snap.players[i];
                    if (p.account_id == localAccountId && p.max_hp > 0f)
                    {
                        hpSlider.value = Mathf.Clamp01(p.hp / p.max_hp);
                        break;
                    }
                }
            }
        }
    }
}
