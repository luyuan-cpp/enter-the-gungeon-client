using System;
using UnityEngine;
using UnityEngine.UI;
using LingChong.InputSystemBridge;
using LingChong.Network;

namespace LingChong.Gameplay
{
    /// <summary>
    /// Mobile dual-stick touch HUD: left move joystick, right aim/fire joystick (with tap-to-auto-aim),
    /// Dodge Roll with radial cooldown, Weapon Switch, Rescue, and Intermission Spirit Shop actions.
    /// </summary>
    public sealed class MobileDualStickHUD : MonoBehaviour
    {
        [SerializeField] private UnifiedInputRouter inputRouter;
        [SerializeField] private RectTransform leftStickBase;
        [SerializeField] private RectTransform leftStickKnob;
        [SerializeField] private RectTransform rightStickBase;
        [SerializeField] private RectTransform rightStickKnob;
        [SerializeField] private float stickMaxRadius = 72f;

        [SerializeField] private Image dodgeCooldownFill;
        [SerializeField] private Image topHudBgImage;
        [SerializeField] private RemoteArtSpriteCache spriteCache;
        [SerializeField] private Text weaponLabel;
        [SerializeField] private Text coinLabel;
        [SerializeField] private Text blanksKeysLabel;
        [SerializeField] private Text roomBannerLabel;
        [SerializeField] private GameObject spiritShopPanel;
        [SerializeField] private Text offer0Label;
        [SerializeField] private Text offer1Label;
        [SerializeField] private Text offer2Label;
        [SerializeField] private Text offer3Label;
        [SerializeField] private Slider bossHpSlider;
        [SerializeField] private Text bossNameLabel;

        public event Action<ClientInputDto> OnCommandAction;

        private bool _autoAimEnabled = true;
        private int _currentWeaponIndex;
        private readonly string[] _offerIds = new string[4];

        private void Start()
        {
            if (spriteCache != null && topHudBgImage != null)
            {
                spriteCache.GetOrLoadSprite("ui/hud_core_panel.png", sp =>
                {
                    if (topHudBgImage != null && sp != null)
                    {
                        topHudBgImage.sprite = sp;
                        topHudBgImage.color = new Color(1f, 1f, 1f, 0.92f);
                    }
                }, pixelsPerUnit: 100f);
            }
        }

        public void OnLeftStickDrag(Vector2 localDelta)
        {
            var clamped = Vector2.ClampMagnitude(localDelta, stickMaxRadius);
            if (leftStickKnob != null) leftStickKnob.anchoredPosition = clamped;
            if (inputRouter != null) inputRouter.SetVirtualLeftStick(clamped / stickMaxRadius);
        }

        public void OnLeftStickRelease()
        {
            if (leftStickKnob != null) leftStickKnob.anchoredPosition = Vector2.zero;
            if (inputRouter != null) inputRouter.SetVirtualLeftStick(Vector2.zero);
        }

        public void OnRightStickDrag(Vector2 localDelta)
        {
            var clamped = Vector2.ClampMagnitude(localDelta, stickMaxRadius);
            if (rightStickKnob != null) rightStickKnob.anchoredPosition = clamped;
            if (inputRouter != null) inputRouter.SetVirtualRightStick(clamped / stickMaxRadius, firing: true);
        }

        public void OnRightStickTapFire(bool held)
        {
            if (inputRouter != null) inputRouter.SetVirtualRightStick(Vector2.zero, firing: held);
        }

        public void OnRightStickRelease()
        {
            if (rightStickKnob != null) rightStickKnob.anchoredPosition = Vector2.zero;
            if (inputRouter != null) inputRouter.SetVirtualRightStick(Vector2.zero, firing: false);
        }

        public void OnDodgeButtonPressed() => inputRouter?.TriggerVirtualDodgeRoll();
        public void OnRescueButtonChanged(bool held) => inputRouter?.SetVirtualRescue(held);

        public void OnSwitchWeaponPressed()
        {
            _currentWeaponIndex = (_currentWeaponIndex + 1) % 4;
            OnCommandAction?.Invoke(new ClientInputDto { type = "switch_weapon", weapon_index = _currentWeaponIndex });
        }

        public void OnToggleAutoAimPressed()
        {
            _autoAimEnabled = !_autoAimEnabled;
            OnCommandAction?.Invoke(new ClientInputDto { type = "auto_aim", auto_aim = _autoAimEnabled });
        }

        public void OnShopBuyPressed(string itemId) =>
            OnCommandAction?.Invoke(new ClientInputDto { type = "shop_buy", shop_item_id = itemId });

        public void OnShopRerollPressed() =>
            OnCommandAction?.Invoke(new ClientInputDto { type = "shop_reroll" });

        public void OnShopSealPressed(string relicId) =>
            OnCommandAction?.Invoke(new ClientInputDto { type = "shop_seal", seal_relic_id = relicId });

        public void OnUseAltarPressed() =>
            OnCommandAction?.Invoke(new ClientInputDto { type = "use_altar" });

        public void OnShopSkipPressed() =>
            OnCommandAction?.Invoke(new ClientInputDto { type = "shop_skip" });

        public void OnUseBlankPressed() =>
            OnCommandAction?.Invoke(new ClientInputDto { type = "use_blank" });

        public void OnFlipTablePressed() =>
            OnCommandAction?.Invoke(new ClientInputDto { type = "flip_table" });

        public void OnOpenChestPressed() =>
            OnCommandAction?.Invoke(new ClientInputDto { type = "open_chest" });

        public void OnBuyOffer0Pressed() => BuyOfferSlot(0);
        public void OnBuyOffer1Pressed() => BuyOfferSlot(1);
        public void OnBuyOffer2Pressed() => BuyOfferSlot(2);
        public void OnBuyOffer3Pressed() => BuyOfferSlot(3);
        public void OnSealOffer2Pressed() => SealOfferSlot(2);
        public void OnSealOffer3Pressed() => SealOfferSlot(3);

        private void BuyOfferSlot(int idx)
        {
            if (idx >= 0 && idx < _offerIds.Length && !string.IsNullOrEmpty(_offerIds[idx]))
                OnShopBuyPressed(_offerIds[idx]);
        }

        private void SealOfferSlot(int idx)
        {
            if (idx >= 0 && idx < _offerIds.Length && !string.IsNullOrEmpty(_offerIds[idx]))
                OnShopSealPressed(_offerIds[idx]);
        }

        public void OnEnterNextRoomPressed() =>
            OnCommandAction?.Invoke(new ClientInputDto { type = "next_room" });

        public void ApplySnapshotToMobileHud(RoomSnapshotDto snap, string localAccountId)
        {
            if (snap == null) return;
            if (roomBannerLabel != null)
                roomBannerLabel.text = $"ROOM {snap.wave}/{snap.max_waves} - {snap.phase.ToUpperInvariant()}";
            if (spiritShopPanel != null)
            {
                spiritShopPanel.SetActive(snap.phase == "intermission");
                if (snap.phase == "intermission" && snap.shop_offers != null)
                {
                    Text[] labels = { offer0Label, offer1Label, offer2Label, offer3Label };
                    for (int i = 0; i < 4; i++)
                    {
                        if (i < snap.shop_offers.Length)
                        {
                            var o = snap.shop_offers[i];
                            _offerIds[i] = o.id;
                            if (labels[i] != null)
                                labels[i].text = o.sold ? "SOLD" : $"{o.id.ToUpperInvariant()} ({o.cost})";
                        }
                        else
                        {
                            _offerIds[i] = null;
                            if (labels[i] != null) labels[i].text = "-";
                        }
                    }
                }
            }

            // Boss HP bar
            EnemyViewDto boss = null;
            if (snap.enemies != null)
            {
                foreach (var e in snap.enemies)
                {
                    if (e.is_boss) { boss = e; break; }
                }
            }
            if (bossHpSlider != null)
            {
                bossHpSlider.gameObject.SetActive(boss != null);
                if (boss != null && boss.max_hp > 0f) bossHpSlider.value = Mathf.Clamp01(boss.hp / boss.max_hp);
            }
            if (bossNameLabel != null && boss != null)
                bossNameLabel.text = boss.archetype == "gilded_gatling_lion"
                    ? $"GILDED GATLING LION - PHASE {boss.boss_phase}"
                    : $"NIAN WEALTH BOSS - PHASE {boss.boss_phase}";

            // Local player weapon, coins, blanks, keys, synergy & dodge roll radial cooldown
            if (snap.players != null)
            {
                foreach (var p in snap.players)
                {
                    if (p.account_id != localAccountId) continue;
                    if (dodgeCooldownFill != null) dodgeCooldownFill.fillAmount = p.roll_cooldown_ratio;
                    if (weaponLabel != null)
                    {
                        string syn = string.IsNullOrEmpty(p.active_synergy) ? "" : " [SYN]";
                        weaponLabel.text = $"{(string.IsNullOrEmpty(p.weapon_id) ? "SPIRIT_GUN" : p.weapon_id.ToUpperInvariant())} T{p.weapon_tier}{syn}";
                    }
                    if (coinLabel != null) coinLabel.text = $"COINS {p.coins}";
                    if (blanksKeysLabel != null) blanksKeysLabel.text = $"BLANKS {p.blanks} | KEYS {p.keys}";
                    break;
                }
            }
        }
    }
}
