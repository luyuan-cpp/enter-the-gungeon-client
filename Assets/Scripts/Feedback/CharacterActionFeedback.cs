using UnityEngine;

namespace LingChong.Feedback
{
    public enum ActionPhase
    {
        Idle,
        WindUp,     // 60ms anticipation squash
        Burst,      // 90ms stretch & impact burst
        Recovery    // 110ms settle buffer
    }

    /// <summary>
    /// GameDev Skills Dim 4 component:
    /// - 4-phase action timing (WindUp -> Squash/Stretch Burst -> 30~60ms Hit-Stop via GameFeelFeedback -> Recovery)
    /// - Hit-feedback trio via zero-GC MaterialPropertyBlock: white hit-flash + knockback offset + scale punch.
    /// </summary>
    public sealed class CharacterActionFeedback : MonoBehaviour
    {
        public const float WindUpDuration = 0.060f;
        public const float BurstDuration = 0.090f;
        public const float RecoveryDuration = 0.110f;
        public const float HitFlashDuration = 0.095f;

        private static readonly int FlashAmountProp = Shader.PropertyToID("_FlashAmount");

        [SerializeField] private SpriteRenderer targetRenderer;

        private MaterialPropertyBlock _mpb;
        private Vector3 _baseScale = Vector3.one;
        private ActionPhase _phase = ActionPhase.Idle;
        private float _phaseTimer;
        private float _flashLeft;
        private Vector3 _knockbackOffset;

        public ActionPhase CurrentPhase => _phase;

        private void Awake()
        {
            _baseScale = transform.localScale;
            if (targetRenderer == null) targetRenderer = GetComponent<SpriteRenderer>();
            _mpb = new MaterialPropertyBlock();
        }

        public void TriggerActionCycle()
        {
            _phase = ActionPhase.WindUp;
            _phaseTimer = WindUpDuration;
        }

        public void TriggerHitTrio(Vector2 knockbackDir, float knockbackStrength = 0.28f)
        {
            _flashLeft = HitFlashDuration;
            _knockbackOffset = new Vector3(knockbackDir.x, knockbackDir.y, 0f).normalized * knockbackStrength;
            transform.localScale = new Vector3(_baseScale.x * 1.18f, _baseScale.y * 0.84f, _baseScale.z);
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            StepActionPhase(dt);
            StepHitFeedback(dt);
        }

        private void StepActionPhase(float dt)
        {
            if (_phase == ActionPhase.Idle)
            {
                transform.localScale = Vector3.Lerp(transform.localScale, _baseScale, 1f - Mathf.Exp(-18f * dt));
                return;
            }
            _phaseTimer -= dt;
            switch (_phase)
            {
                case ActionPhase.WindUp:
                    transform.localScale = new Vector3(_baseScale.x * 1.14f, _baseScale.y * 0.86f, _baseScale.z);
                    if (_phaseTimer <= 0f)
                    {
                        _phase = ActionPhase.Burst;
                        _phaseTimer = BurstDuration;
                    }
                    break;
                case ActionPhase.Burst:
                    transform.localScale = new Vector3(_baseScale.x * 0.84f, _baseScale.y * 1.20f, _baseScale.z);
                    if (_phaseTimer <= 0f)
                    {
                        _phase = ActionPhase.Recovery;
                        _phaseTimer = RecoveryDuration;
                    }
                    break;
                case ActionPhase.Recovery:
                    transform.localScale = Vector3.Lerp(transform.localScale, _baseScale, 1f - Mathf.Exp(-20f * dt));
                    if (_phaseTimer <= 0f)
                    {
                        _phase = ActionPhase.Idle;
                        transform.localScale = _baseScale;
                    }
                    break;
            }
        }

        private void StepHitFeedback(float dt)
        {
            if (_flashLeft > 0f)
            {
                _flashLeft = Mathf.Max(0f, _flashLeft - dt);
                ApplyFlash(_flashLeft / HitFlashDuration);
            }
            if (_knockbackOffset.sqrMagnitude > 0.0001f)
            {
                _knockbackOffset = Vector3.Lerp(_knockbackOffset, Vector3.zero, 1f - Mathf.Exp(-22f * dt));
            }
        }

        public Vector3 CurrentVisualOffset => _knockbackOffset;

        private void ApplyFlash(float amount)
        {
            if (targetRenderer == null || _mpb == null) return;
            targetRenderer.GetPropertyBlock(_mpb);
            _mpb.SetFloat(FlashAmountProp, Mathf.Clamp01(amount));
            targetRenderer.SetPropertyBlock(_mpb);
        }
    }
}
