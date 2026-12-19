using System.Collections.Generic;
using UnityEngine;
using LingChong.Feedback;
using LingChong.InputSystemBridge;
using LingChong.Network;
using LingChong.UI;

namespace LingChong.Gameplay
{
    /// <summary>
    /// Full authoritative multiplayer gameplay controller:
    /// - Zero-GC object pooling for Players, 0-stat Pets, Enemies/Boss, Props, and Bullets
    /// - Assigns real Nano Banana 3 sprites via RemoteArtSpriteCache + DaoistSpriteHitFlashRim shader
    /// - Grounded contact shadows (3-layer value separation)
    /// - 20Hz input pump from UnifiedInputRouter -> BattleNetworkClient.SendInput
    /// - Triggers 4-phase action timing, hit-flash trio, hit-stop, trauma^2 shake, and BGM ducking.
    /// </summary>
    public sealed class DungeonRoomController : MonoBehaviour
    {
        public const float InputSendIntervalSec = 0.05f; // 20Hz matching server-battle tick rate

        [SerializeField] private BattleNetworkClient networkClient;
        [SerializeField] private UnifiedInputRouter inputRouter;
        [SerializeField] private MobileDualStickHUD mobileHud;
        [SerializeField] private GameHudBootstrap hudBootstrap;
        [SerializeField] private GameFeelFeedback feelFeedback;
        [SerializeField] private RemoteArtSpriteCache spriteCache;
        [SerializeField] private Camera mainCamera;
        [SerializeField] private SpriteRenderer arenaBgRenderer;
        [SerializeField] private Transform entityRoot;
        [SerializeField] private float lerpSpeed = 16f;

        private string _localAccountId;
        private string _currentFloorBgKey;
        private RoomSnapshotDto _latest;
        private long _inputSeq;
        private float _inputAccum;
        private bool _sessionActive;

        private readonly Dictionary<string, Vector3> _targetPositions = new Dictionary<string, Vector3>(96);
        private readonly Dictionary<string, Transform> _entityViews = new Dictionary<string, Transform>(96);
        private readonly Dictionary<string, SpriteRenderer> _rendererCache = new Dictionary<string, SpriteRenderer>(96);
        private readonly Dictionary<string, string> _assignedSpriteKey = new Dictionary<string, string>(96);
        private readonly Dictionary<string, CharacterActionFeedback> _feedbackCache = new Dictionary<string, CharacterActionFeedback>(96);
        private readonly Dictionary<string, float> _enemyPrevHp = new Dictionary<string, float>(32);
        private readonly HashSet<string> _activeKeys = new HashSet<string>();
        private readonly List<string> _staleKeys = new List<string>(32);
        private readonly Queue<Transform> _pool = new Queue<Transform>(96);

        private void Awake()
        {
            if (mainCamera == null) mainCamera = Camera.main;
            if (spriteCache == null) spriteCache = GetComponent<RemoteArtSpriteCache>();
        }

        private void Start()
        {
            if (spriteCache != null)
            {
                spriteCache.PreloadCoreGameplayArt();
                BindArenaBackground();
            }
        }

        private void BindArenaBackground(string bgKey = "ui/dungeon_red_lantern_corridor_bg.png")
        {
            if (arenaBgRenderer == null || spriteCache == null || string.IsNullOrEmpty(bgKey)) return;
            if (_currentFloorBgKey == bgKey && arenaBgRenderer.sprite != null) return;
            _currentFloorBgKey = bgKey;
            spriteCache.GetOrLoadSprite(bgKey, sp =>
            {
                if (arenaBgRenderer == null || sp == null || _currentFloorBgKey != bgKey) return;
                arenaBgRenderer.sprite = sp;
                arenaBgRenderer.sortingOrder = -100;
                // Slightly oversize (36x22.5) so camera follow & trauma shake never expose dark edges
                var sz = sp.bounds.size;
                if (sz.x > 0.01f && sz.y > 0.01f)
                {
                    arenaBgRenderer.transform.localScale = new Vector3(36f / sz.x, 22.5f / sz.y, 1f);
                }
            }, pixelsPerUnit: 100f);
        }

        public void BeginSession(string localAccountId)
        {
            _localAccountId = localAccountId;
            _sessionActive = true;
            _inputSeq = 0;
            _inputAccum = 0f;

            if (entityRoot == null)
            {
                var rootGo = new GameObject("PooledEntities");
                entityRoot = rootGo.transform;
            }
            if (networkClient != null)
            {
                networkClient.OnSnapshotReceived -= HandleSnapshot;
                networkClient.OnSnapshotReceived += HandleSnapshot;
            }
            if (mobileHud != null)
            {
                mobileHud.OnCommandAction -= HandleHudCommand;
                mobileHud.OnCommandAction += HandleHudCommand;
            }
            hudBootstrap?.BindNetwork(networkClient, localAccountId);
            spriteCache?.PreloadCoreGameplayArt();
            BindArenaBackground();
        }

        private void HandleHudCommand(ClientInputDto cmd)
        {
            if (networkClient != null && cmd != null)
            {
                networkClient.SendInput(cmd);
            }
        }

        private Transform AcquirePooledEntity(string key, Vector3 spawnPos, float scale, string artRelPath, int sortingOrder, bool withShadow)
        {
            Transform tr;
            SpriteRenderer sr;
            if (_entityViews.TryGetValue(key, out var existing) && existing != null)
            {
                tr = existing;
                sr = _rendererCache[key];
            }
            else
            {
                if (_pool.Count > 0)
                {
                    tr = _pool.Dequeue();
                    tr.gameObject.SetActive(true);
                    sr = tr.GetComponent<SpriteRenderer>();
                }
                else
                {
                    var go = new GameObject("Entity");
                    go.transform.SetParent(entityRoot, false);
                    sr = go.AddComponent<SpriteRenderer>();
                    go.AddComponent<CharacterActionFeedback>();

                    var shadowGo = new GameObject("GroundShadow");
                    shadowGo.transform.SetParent(go.transform, false);
                    shadowGo.transform.localPosition = new Vector3(0f, -0.42f, 0f);
                    shadowGo.transform.localScale = new Vector3(0.85f, 0.32f, 1f);
                    var shadowSr = shadowGo.AddComponent<SpriteRenderer>();
                    shadowSr.color = new Color(0f, 0f, 0f, 0.42f);
                    shadowSr.sortingOrder = -5;
                    if (spriteCache != null) shadowSr.sprite = spriteCache.SoftCircleSprite;

                    tr = go.transform;
                }
                tr.name = key;
                tr.position = spawnPos;
                tr.localScale = Vector3.one * scale;
                if (spriteCache != null)
                {
                    sr.sharedMaterial = spriteCache.SharedEntityMaterial;
                }
                _entityViews[key] = tr;
                _rendererCache[key] = sr;
                _feedbackCache[key] = tr.GetComponent<CharacterActionFeedback>();
            }

            sr.sortingOrder = sortingOrder;
            if (tr.childCount > 0)
            {
                tr.GetChild(0).gameObject.SetActive(withShadow);
            }

            if (spriteCache != null && !string.IsNullOrEmpty(artRelPath))
            {
                if (!_assignedSpriteKey.TryGetValue(key, out var curPath) || curPath != artRelPath)
                {
                    _assignedSpriteKey[key] = artRelPath;
                    if (artRelPath == "__hazard__")
                    {
                        sr.sprite = spriteCache.SoftCircleSprite;
                        sr.color = new Color(1f, 0.45f, 0.16f, 0.40f);
                    }
                    else
                    {
                        sr.color = Color.white;
                        var capturedSr = sr;
                        var capturedKey = key;
                        spriteCache.GetOrLoadSprite(artRelPath, sp =>
                        {
                            if (capturedSr != null && _assignedSpriteKey.TryGetValue(capturedKey, out var k) && k == artRelPath)
                            {
                                capturedSr.sprite = sp;
                            }
                        });
                    }
                }
            }
            return tr;
        }

        private void ReleaseStaleEntities()
        {
            _staleKeys.Clear();
            foreach (var kv in _entityViews)
            {
                if (!_activeKeys.Contains(kv.Key))
                {
                    _staleKeys.Add(kv.Key);
                }
            }
            for (int i = 0; i < _staleKeys.Count; i++)
            {
                string k = _staleKeys[i];
                if (_entityViews.TryGetValue(k, out var tr) && tr != null)
                {
                    tr.gameObject.SetActive(false);
                    _pool.Enqueue(tr);
                }
                _entityViews.Remove(k);
                _rendererCache.Remove(k);
                _assignedSpriteKey.Remove(k);
                _feedbackCache.Remove(k);
                _targetPositions.Remove(k);
            }
        }

        private void HandleSnapshot(RoomSnapshotDto snap)
        {
            _latest = snap;
            if (!string.IsNullOrEmpty(snap.floor_bg_key))
            {
                BindArenaBackground(snap.floor_bg_key);
            }
            mobileHud?.ApplySnapshotToMobileHud(snap, _localAccountId);
            _activeKeys.Clear();

            // 1. Arena Props & EtG Floor Pickups
            if (snap.props != null)
            {
                for (int i = 0; i < snap.props.Length; i++)
                {
                    var pr = snap.props[i];
                    if (!pr.active) continue;
                    var pos = new Vector3(pr.x, pr.y, 0f);
                    var key = "pr_" + pr.id;
                    string art = pr.kind switch
                    {
                        "pillar" => "props/prop_jade_pillar.png",
                        "firecracker_barrel" => "props/prop_firecracker_barrel.png",
                        "portal" => "props/prop_bagua_portal.png",
                        "spirit_shop" => "props/prop_fortune_altar.png",
                        "fortune_altar" => "props/prop_fortune_altar.png",
                        "table_up" => "props/prop_flip_table_up.png",
                        "table_flipped" => "props/prop_flip_table_flipped.png",
                        "chest_closed" => "props/prop_treasure_chest_closed.png",
                        "chest_open" => "props/prop_treasure_chest_open.png",
                        "pickup_heart" => "pickups/pickup_heart_peach.png",
                        "pickup_armor" => "pickups/pickup_jade_armor.png",
                        "pickup_key" => "pickups/pickup_gold_key.png",
                        "pickup_blank" => "pickups/pickup_blank_talisman.png",
                        "pickup_upgrade" => "pickups/pickup_weapon_crate.png",
                        _ => "__hazard__"
                    };
                    bool isPickup = pr.kind != null && pr.kind.StartsWith("pickup_");
                    float sc = pr.kind == "hazard_zone" ? pr.radius * 2f : isPickup ? 0.48f : Mathf.Max(0.85f, pr.radius * 0.90f);
                    _activeKeys.Add(key);
                    _targetPositions[key] = pos;
                    AcquirePooledEntity(key, pos, sc, art, pr.kind == "hazard_zone" ? -20 : isPickup ? 8 : 0, pr.kind != "hazard_zone" && pr.kind != "portal");
                }
            }

            // 2. Players (4 aligned heroes + festive skin) & 0-stat Auspicious Companion Pets
            if (snap.players != null)
            {
                for (int i = 0; i < snap.players.Length; i++)
                {
                    var p = snap.players[i];
                    var pos = new Vector3(p.x, p.y, 0f);
                    var key = "p_" + p.account_id;
                    string skinArt = p.skin_id == "skin_daoist_spring_robe"
                        ? "characters/skin_daoist_spring_robe.png"
                        : p.hero_id switch
                        {
                            "coin_ranger" => "characters/hero_coin_ranger.png",
                            "thunder_master" => "characters/hero_thunder_master.png",
                            "jade_archer" => "characters/hero_jade_archer.png",
                            _ => "characters/daoist_gunner_spirit_gun.png"
                        };
                    _activeKeys.Add(key);
                    _targetPositions[key] = pos;
                    AcquirePooledEntity(key, pos, 0.72f, skinArt, 20, true);
                    if (_rendererCache.TryGetValue(key, out var psr) && psr != null)
                    {
                        psr.flipX = p.facing_x < -0.1f;
                        psr.color = p.downed ? new Color(1f, 1f, 1f, 0.45f) : Color.white;
                    }
                    if (p.rolling && _feedbackCache.TryGetValue(key, out var pfb) && pfb != null && pfb.CurrentPhase == ActionPhase.Idle)
                    {
                        pfb.TriggerActionCycle();
                    }

                    // 0-stat auspicious pet companion follows behind player (combat_bonus == 0)
                    if (!string.IsNullOrEmpty(p.pet_id))
                    {
                        var petKey = "pet_" + p.account_id;
                        float bob = Mathf.Sin(Time.time * 5.5f + i) * 0.12f;
                        var petGoal = pos + new Vector3(-0.95f, -0.45f + bob, 0f);
                        string petArt = p.pet_id == "pet_auspicious_pixiu"
                            ? "pets/pet_auspicious_pixiu.png"
                            : "pets/pet_fortune_toad_free.png";
                        _activeKeys.Add(petKey);
                        _targetPositions[petKey] = petGoal;
                        AcquirePooledEntity(petKey, petGoal, 0.42f, petArt, 19, true);
                    }
                }
            }

            // 3. Enemies & 3-Phase Boss
            if (snap.enemies != null)
            {
                for (int i = 0; i < snap.enemies.Length; i++)
                {
                    var e = snap.enemies[i];
                    var pos = new Vector3(e.x, e.y, 0f);
                    var key = "e_" + e.id;
                    string enemyArt = e.archetype == "gilded_gatling_lion" ? "characters/boss_gilded_gatling_lion.png"
                        : e.is_boss ? "characters/boss_nian_wealth_automaton.png"
                        : e.archetype == "wealth_guardian_elite" ? "enemies/enemy_wealth_guardian_elite.png"
                        : e.archetype == "firecracker_imp" ? "enemies/enemy_firecracker_imp.png"
                        : e.archetype == "shotgun_bronze" ? "enemies/enemy_shotgun_bronze.png"
                        : e.archetype == "talisman_mage" ? "enemies/enemy_talisman_mage.png"
                        : e.archetype == "slime_ingot" ? "enemies/enemy_slime_ingot.png"
                        : "enemies/enemy_lantern_guard.png";
                    _activeKeys.Add(key);
                    _targetPositions[key] = pos;
                    AcquirePooledEntity(key, pos, e.is_boss ? 1.35f : 0.78f, enemyArt, 15, true);

                    if (_rendererCache.TryGetValue(key, out var esr) && esr != null)
                    {
                        esr.color = e.exposed ? new Color(1f, 0.94f, 0.55f, 1f) : Color.white;
                    }
                    if (_enemyPrevHp.TryGetValue(e.id, out float prevHp) && e.hp < prevHp)
                    {
                        if (_feedbackCache.TryGetValue(key, out var fb) && fb != null)
                        {
                            fb.TriggerHitTrio(Vector2.up, e.is_boss ? 0.16f : 0.30f);
                        }
                    }
                    _enemyPrevHp[e.id] = e.hp;
                }
            }

            // 4. Bullets
            if (snap.bullets != null)
            {
                for (int i = 0; i < snap.bullets.Length; i++)
                {
                    var b = snap.bullets[i];
                    var pos = new Vector3(b.x, b.y, 0f);
                    var key = "b_" + b.id;
                    _activeKeys.Add(key);
                    _targetPositions[key] = pos;
                    AcquirePooledEntity(key, pos, b.owner_type == "enemy" ? 0.28f : 0.32f, "vfx/firecracker_barrage_sprites.png", 30, false);
                }
            }

            ReleaseStaleEntities();

            // 5. GameFeelFeedback (hit-stop, trauma^2 shake, BGM ducking)
            if (snap.events != null && feelFeedback != null)
            {
                for (int i = 0; i < snap.events.Length; i++)
                {
                    var ev = snap.events[i];
                    if (ev.kind == "crit" || ev.kind == "synergy" || ev.kind == "barrel")
                    {
                        feelFeedback.AddTrauma(ev.kind == "barrel" ? 0.55f : 0.30f);
                        feelFeedback.TriggerHitStop(ev.kind == "synergy" ? 0.050f : 0.035f);
                        if (ev.kind == "barrel" || ev.kind == "synergy")
                        {
                            feelFeedback.DuckBgmForBurst();
                        }
                    }
                    else if (ev.kind == "boss_phase" || ev.kind == "fever" || ev.kind == "blank")
                    {
                        feelFeedback.AddTrauma(0.65f);
                        feelFeedback.DuckBgmForBurst("BGMVolumeDb", -10f, 0.35f, 0.55f);
                    }
                }
            }
        }

        private void Update()
        {
            if (!_sessionActive || networkClient == null || !networkClient.IsConnected || inputRouter == null) return;
            // Enter the Gungeon keyboard bindings: Q Blank, E Flip Table, F Open Chest
            if (Input.GetKeyDown(KeyCode.Q)) networkClient.SendInput(new ClientInputDto { type = "use_blank" });
            if (Input.GetKeyDown(KeyCode.E)) networkClient.SendInput(new ClientInputDto { type = "flip_table" });
            if (Input.GetKeyDown(KeyCode.F)) networkClient.SendInput(new ClientInputDto { type = "open_chest" });

            _inputAccum += Time.deltaTime;
            if (_inputAccum < InputSendIntervalSec) return;
            _inputAccum -= InputSendIntervalSec;

            Vector3 localPos = Vector3.zero;
            if (!string.IsNullOrEmpty(_localAccountId))
            {
                _targetPositions.TryGetValue("p_" + _localAccountId, out localPos);
            }
            var frame = inputRouter.SampleFrame(mainCamera, localPos, InputSendIntervalSec);
            if (frame.SwitchWeaponDelta != 0)
            {
                networkClient.SendInput(new ClientInputDto { type = "switch_weapon", weapon_index = -1 });
            }
            networkClient.SendInput(new ClientInputDto
            {
                type = "input",
                seq = ++_inputSeq,
                move_x = frame.Move.x,
                move_y = frame.Move.y,
                aim_x = frame.Aim.x,
                aim_y = frame.Aim.y,
                fire = frame.Fire,
                dodge_roll = frame.DodgeRoll,
                rescue = frame.Rescue
            });
        }

        private void LateUpdate()
        {
            float dt = Time.deltaTime;
            float t = 1f - Mathf.Exp(-lerpSpeed * dt);
            foreach (var kv in _entityViews)
            {
                if (kv.Value != null && _targetPositions.TryGetValue(kv.Key, out var goal))
                {
                    var offset = (_feedbackCache.TryGetValue(kv.Key, out var fb) && fb != null)
                        ? fb.CurrentVisualOffset
                        : Vector3.zero;
                    kv.Value.position = Vector3.Lerp(kv.Value.position, goal + offset, t);
                }
            }
            if (feelFeedback != null && !string.IsNullOrEmpty(_localAccountId) &&
                _targetPositions.TryGetValue("p_" + _localAccountId, out var localPos))
            {
                feelFeedback.FollowTarget(localPos, dt);
            }
        }
    }
}
