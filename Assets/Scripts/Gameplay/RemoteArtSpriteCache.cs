using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Networking;

namespace LingChong.Gameplay
{
    /// <summary>
    /// Runtime CDN/server Nano Banana 3 sprite cache with zero duplicate allocations.
    /// Keeps WebGL initial package <= 4 MiB while loading full-quality transparent PNGs from /art/.
    /// </summary>
    public sealed class RemoteArtSpriteCache : MonoBehaviour
    {
        [SerializeField] private string artBaseUrl = "https://game.example.com/art";
        [SerializeField] private Material sharedEntityMaterial;

        private readonly Dictionary<string, Sprite> _sprites = new Dictionary<string, Sprite>(32);
        private readonly Dictionary<string, List<Action<Sprite>>> _inFlight = new Dictionary<string, List<Action<Sprite>>>(16);
        private Sprite _softCircleSprite;

        public Material SharedEntityMaterial
        {
            get
            {
                if (sharedEntityMaterial == null)
                {
                    var shader = Shader.Find("LingChong/DaoistSpriteHitFlashRim") ?? Shader.Find("Sprites/Default");
                    sharedEntityMaterial = new Material(shader);
                }
                return sharedEntityMaterial;
            }
        }

        public Sprite SoftCircleSprite
        {
            get
            {
                if (_softCircleSprite == null)
                {
                    _softCircleSprite = BuildProceduralCircleSprite(64);
                }
                return _softCircleSprite;
            }
        }

        public void SetArtBaseUrl(string baseUrl)
        {
            if (!string.IsNullOrEmpty(baseUrl))
            {
                artBaseUrl = baseUrl.TrimEnd('/');
            }
        }

        public void PreloadCoreGameplayArt()
        {
            string[] core =
            {
                "ui/dungeon_red_lantern_corridor_bg.png",
                "characters/daoist_gunner_spirit_gun.png",
                "characters/skin_daoist_spring_robe.png",
                "characters/boss_nian_wealth_automaton.png",
                "pets/pet_fortune_toad_free.png",
                "pets/pet_auspicious_pixiu.png",
                "enemies/enemy_lantern_guard.png",
                "enemies/enemy_wealth_guardian_elite.png",
                "enemies/enemy_firecracker_imp.png",
                "props/prop_jade_pillar.png",
                "props/prop_firecracker_barrel.png",
                "props/prop_bagua_portal.png",
                "props/prop_fortune_altar.png",
                "vfx/firecracker_barrage_sprites.png"
            };
            for (int i = 0; i < core.Length; i++)
            {
                GetOrLoadSprite(core[i], null);
            }
        }

        public void GetOrLoadSprite(string relativePath, Action<Sprite> onReady, float pixelsPerUnit = 256f)
        {
            if (string.IsNullOrEmpty(relativePath)) return;
            if (_sprites.TryGetValue(relativePath, out var cached))
            {
                onReady?.Invoke(cached);
                return;
            }
            if (_inFlight.TryGetValue(relativePath, out var waiters))
            {
                if (onReady != null) waiters.Add(onReady);
                return;
            }
            var list = new List<Action<Sprite>>(4);
            if (onReady != null) list.Add(onReady);
            _inFlight[relativePath] = list;
            StartCoroutine(FetchSpriteRoutine(relativePath, pixelsPerUnit));
        }

        private IEnumerator FetchSpriteRoutine(string relativePath, float pixelsPerUnit)
        {
            var url = $"{artBaseUrl.TrimEnd('/')}/{relativePath.TrimStart('/')}";
            using var req = UnityWebRequestTexture.GetTexture(url, nonReadable: true);
            yield return req.SendWebRequest();

            Sprite created = null;
            if (req.result == UnityWebRequest.Result.Success)
            {
                var tex = DownloadHandlerTexture.GetContent(req);
                if (tex != null)
                {
                    tex.filterMode = FilterMode.Bilinear;
                    tex.wrapMode = TextureWrapMode.Clamp;
                    var rect = relativePath == "vfx/firecracker_barrage_sprites.png"
                        ? new Rect(0f, tex.height * 0.5f, tex.width * 0.5f, tex.height * 0.5f)
                        : new Rect(0f, 0f, tex.width, tex.height);
                    created = Sprite.Create(
                        tex,
                        rect,
                        new Vector2(0.5f, 0.5f),
                        pixelsPerUnit
                    );
                    _sprites[relativePath] = created;
                }
            }
            else
            {
                Debug.LogWarning($"[RemoteArtSpriteCache] Failed to load {url}: {req.error}");
            }

            if (_inFlight.TryGetValue(relativePath, out var waiters))
            {
                _inFlight.Remove(relativePath);
                if (created != null)
                {
                    for (int i = 0; i < waiters.Count; i++)
                    {
                        waiters[i]?.Invoke(created);
                    }
                }
            }
        }

        private static Sprite BuildProceduralCircleSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float half = size * 0.5f;
            float r2 = (half - 2f) * (half - 2f);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - half;
                    float dy = y + 0.5f - half;
                    float d2 = dx * dx + dy * dy;
                    float alpha = d2 <= r2 ? Mathf.Clamp01(1f - Mathf.Sqrt(d2 / r2) * 0.65f) : 0f;
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            }
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
        }
    }
}
