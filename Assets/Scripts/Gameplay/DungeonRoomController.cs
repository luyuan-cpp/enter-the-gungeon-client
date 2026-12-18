using System.Collections.Generic;
using UnityEngine;
using LingChong.Feedback;
using LingChong.Network;

namespace LingChong.Gameplay
{
    /// <summary>
    /// Authoritative multiplayer snapshot renderer with zero-GC object pooling, smooth interpolation,
    /// 0-stat auspicious pet companion follow, grounded contact shadows (3-layer value separation),
    /// and GameFeelFeedback + CharacterActionFeedback triggers (hit-stop, trauma^2 shake, BGM ducking, hit trio).
    /// </summary>
    public sealed class DungeonRoomController : MonoBehaviour
    {
        [SerializeField] private BattleNetworkClient networkClient;
        [SerializeField] private MobileDualStickHUD mobileHud;
        [SerializeField] private GameFeelFeedback feelFeedback;
        [SerializeField] private Transform entityRoot;
        [SerializeField] private float lerpSpeed = 16f;

        private string _localAccountId;
        private RoomSnapshotDto _latest;
        private readonly Dictionary<string, Vector3> _targetPositions = new Dictionary<string, Vector3>(64);
        private readonly Dictionary<string, Transform> _entityViews = new Dictionary<string, Transform>(64);
        private readonly Dictionary<string, CharacterActionFeedback> _feedbackCache = new Dictionary<string, CharacterActionFeedback>(64);
        private readonly Dictionary<string, float> _enemyPrevHp = new Dictionary<string, float>(32);
        private readonly HashSet<string> _activeKeys = new HashSet<string>();
        private readonly List<string> _staleKeys = new List<string>(32);
        private readonly Queue<Transform> _pool = new Queue<Transform>(64);

        public void BeginSession(string localAccountId)
        {
            _localAccountId = localAccountId;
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
        }

        private Transform AcquirePooledEntity(string key, Vector3 spawnPos, float scale)
        {
            if (_entityViews.TryGetValue(key, out var existing) && existing != null)
            {
                return existing;
            }
            Transform tr;
            if (_pool.Count > 0)
            {
                tr = _pool.Dequeue();
                tr.gameObject.SetActive(true);
            }
            else
            {
                var go = new GameObject("Entity");
                go.transform.SetParent(entityRoot, false);
                go.AddComponent<SpriteRenderer>();
                go.AddComponent<CharacterActionFeedback>();
                tr = go.transform;
            }
            tr.name = key;
            tr.position = spawnPos;
            tr.localScale = Vector3.one * scale;
            _entityViews[key] = tr;
            _feedbackCache[key] = tr.GetComponent<CharacterActionFeedback>();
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
                _feedbackCache.Remove(k);
                _targetPositions.Remove(k);
            }
        }

        private void HandleSnapshot(RoomSnapshotDto snap)
        {
            _latest = snap;
            mobileHud?.ApplySnapshotToMobileHud(snap, _localAccountId);
            _activeKeys.Clear();

            if (snap.players != null)
            {
                for (int i = 0; i < snap.players.Length; i++)
                {
                    var p = snap.players[i];
                    var pos = new Vector3(p.x, p.y, 0f);
                    var key = "p_" + p.account_id;
                    _activeKeys.Add(key);
                    _targetPositions[key] = pos;
                    AcquirePooledEntity(key, pos, 1f);

                    // 0-stat auspicious pet companion follows behind player (pure visual charm, combat_bonus == 0)
                    if (!string.IsNullOrEmpty(p.pet_id))
                    {
                        var petKey = "pet_" + p.account_id;
                        var petGoal = pos + new Vector3(-0.9f, -0.55f, 0f);
                        _activeKeys.Add(petKey);
                        _targetPositions[petKey] = petGoal;
                        AcquirePooledEntity(petKey, petGoal, 0.55f);
                    }
                }
            }

            if (snap.enemies != null)
            {
                for (int i = 0; i < snap.enemies.Length; i++)
                {
                    var e = snap.enemies[i];
                    var pos = new Vector3(e.x, e.y, 0f);
                    var key = "e_" + e.id;
                    _activeKeys.Add(key);
                    _targetPositions[key] = pos;
                    AcquirePooledEntity(key, pos, e.is_boss ? 1.8f : 1f);

                    // Trigger Hit-Feedback Trio (white flash + knockback + squash) on damage delta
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

            if (snap.bullets != null)
            {
                for (int i = 0; i < snap.bullets.Length; i++)
                {
                    var b = snap.bullets[i];
                    var pos = new Vector3(b.x, b.y, 0f);
                    var key = "b_" + b.id;
                    _activeKeys.Add(key);
                    _targetPositions[key] = pos;
                    AcquirePooledEntity(key, pos, 0.35f);
                }
            }

            ReleaseStaleEntities();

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
                    else if (ev.kind == "boss_phase" || ev.kind == "fever")
                    {
                        feelFeedback.AddTrauma(0.65f);
                        feelFeedback.DuckBgmForBurst("BGMVolumeDb", -10f, 0.35f, 0.55f);
                    }
                }
            }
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
