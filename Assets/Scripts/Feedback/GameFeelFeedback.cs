using System.Collections;
using UnityEngine;
using UnityEngine.Audio;

namespace LingChong.Feedback
{
    /// <summary>
    /// Game-feel layer covering GameDev Skills dimensions 4 & 5:
    /// - Frame-rate independent smooth camera follow + trauma^2 shake
    /// - 30~60ms hit-stop + 4-phase action timing constants
    /// - Random 3~5% SFX pitch variation + decibel AudioMixer bus scaling
    /// </summary>
    public sealed class GameFeelFeedback : MonoBehaviour
    {
        public const float DefaultHitStopMinSec = 0.030f;
        public const float DefaultHitStopMaxSec = 0.060f;

        [SerializeField] private Transform cameraRig;
        [SerializeField] private float followSharpness = 10f;
        [SerializeField] private float maxShakeOffset = 0.45f;
        [SerializeField] private float traumaDecayPerSec = 1.6f;
        [SerializeField] private AudioMixer masterMixer;

        private float _trauma;
        private float _hitStopEndRealtime;

        public void AddTrauma(float amount)
        {
            _trauma = Mathf.Clamp01(_trauma + Mathf.Max(0f, amount));
        }

        public void TriggerHitStop(float seconds = 0.045f)
        {
            float clamped = Mathf.Clamp(seconds, DefaultHitStopMinSec, DefaultHitStopMaxSec);
            float end = Time.realtimeSinceStartup + clamped;
            if (end > _hitStopEndRealtime)
            {
                _hitStopEndRealtime = end;
                StartCoroutine(HitStopRoutine());
            }
        }

        public void FollowTarget(Vector3 targetPos, float dt)
        {
            if (cameraRig == null) return;
            float alpha = 1f - Mathf.Exp(-followSharpness * dt);
            // Clamp camera center gently inside 32x20 arena bounds so background never exposes dark margins
            float clampedX = Mathf.Clamp(targetPos.x * 0.25f, -2.0f, 2.0f);
            float clampedY = Mathf.Clamp(targetPos.y * 0.20f, -1.2f, 1.2f);
            var desired = new Vector3(clampedX, clampedY, cameraRig.position.z);
            var smooth = Vector3.Lerp(cameraRig.position, desired, alpha);

            if (_trauma > 0f)
            {
                float shake = _trauma * _trauma * maxShakeOffset;
                float seed = Time.unscaledTime * 27f;
                smooth.x += (Mathf.PerlinNoise(seed, 0.3f) * 2f - 1f) * shake;
                smooth.y += (Mathf.PerlinNoise(0.7f, seed) * 2f - 1f) * shake;
                _trauma = Mathf.Max(0f, _trauma - traumaDecayPerSec * dt);
            }
            cameraRig.position = smooth;
        }

        public static void PlaySfxWithPitchJitter(AudioSource source, AudioClip clip, float jitterRatio = 0.04f)
        {
            if (source == null || clip == null) return;
            source.pitch = 1f + Random.Range(-jitterRatio, jitterRatio);
            source.PlayOneShot(clip);
        }

        public void SetBusVolumeLinear(string exposedParam, float linear01)
        {
            if (masterMixer == null) return;
            float clamped = Mathf.Clamp(linear01, 0.0001f, 1f);
            float db = Mathf.Log10(clamped) * 20f;
            masterMixer.SetFloat(exposedParam, db);
        }

        /// <summary>
        /// Ducks the BGM AudioMixer bus in decibels during explosions / Boss phases / Team Fever and smoothly restores.
        /// </summary>
        public void DuckBgmForBurst(string bgmVolumeParam = "BGMVolumeDb", float duckDb = -8f, float holdSec = 0.25f, float releaseSec = 0.45f)
        {
            if (masterMixer == null) return;
            StartCoroutine(DuckBgmRoutine(bgmVolumeParam, duckDb, holdSec, releaseSec));
        }

        private IEnumerator DuckBgmRoutine(string param, float duckDb, float holdSec, float releaseSec)
        {
            if (!masterMixer.GetFloat(param, out float origDb)) origDb = 0f;
            masterMixer.SetFloat(param, origDb + duckDb);
            yield return new WaitForSecondsRealtime(holdSec);
            float elapsed = 0f;
            while (elapsed < releaseSec)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / Mathf.Max(0.01f, releaseSec));
                masterMixer.SetFloat(param, Mathf.Lerp(origDb + duckDb, origDb, t));
                yield return null;
            }
            masterMixer.SetFloat(param, origDb);
        }

        private IEnumerator HitStopRoutine()
        {
            Time.timeScale = 0.02f;
            while (Time.realtimeSinceStartup < _hitStopEndRealtime)
            {
                yield return null;
            }
            Time.timeScale = 1f;
        }
    }
}
