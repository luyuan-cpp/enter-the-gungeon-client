#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.U2D;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.U2D;
using UnityEngine.UI;
using LingChong.Feedback;
using LingChong.Gameplay;
using LingChong.InputSystemBridge;
using LingChong.Network;
using LingChong.UI;

namespace LingChong.Editor
{
    /// <summary>
    /// Headless scene bootstrapper + SpriteAtlas setup + WebGL release optimizer/builder
    /// with hard initial-package budget verification (<= 4.00 MiB).
    /// Follows GameDev Skills `optimize-web`, `manage-sprite-atlas`, and `game-ui-ux`.
    /// </summary>
    public static class WebGLBuildPipeline
    {
        public const long MaxInitialPackageBytes = 4L * 1024L * 1024L; // 4 MiB hard cap
        public const string MainScenePath = "Assets/Scenes/MainGame.unity";
        public const string MasterAtlasPath = "Assets/Atlases/LingChongMaster.spriteatlasv2";

        [MenuItem("LingChong/1. Bootstrap Main Scene & Master SpriteAtlas")]
        public static void BootstrapMainSceneAndAtlas()
        {
            Directory.CreateDirectory(Path.Combine(Application.dataPath, "Scenes"));
            Directory.CreateDirectory(Path.Combine(Application.dataPath, "Atlases"));

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // 1. Main Camera (bright soft daylight backdrop matching Daoist Red Lantern Corridor)
            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 8f;
            cam.backgroundColor = new Color(0.08f, 0.14f, 0.13f, 1f);
            camGo.AddComponent<AudioListener>();
            camGo.transform.position = new Vector3(0f, 0f, -10f);

            // 2. UGUI EventSystem (mandatory for keyboard/mouse/gamepad/touch UI focus)
            var esGo = new GameObject("EventSystem");
            esGo.AddComponent<EventSystem>();
            esGo.AddComponent<StandaloneInputModule>();

            // 3. SafeArea Canvas + Event-Driven HUD + Mobile Dual-Stick HUD
            var canvasGo = new GameObject("HUDCanvas");
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            var safeGo = new GameObject("SafeAreaRoot");
            safeGo.transform.SetParent(canvasGo.transform, false);
            var safeRect = safeGo.AddComponent<RectTransform>();
            safeRect.anchorMin = Vector2.zero;
            safeRect.anchorMax = Vector2.one;
            safeRect.offsetMin = Vector2.zero;
            safeRect.offsetMax = Vector2.zero;

            // 4. Core Multiplayer Runtime Rig
            var rigGo = new GameObject("LingChongRuntimeRig");
            rigGo.AddComponent<BattleNetworkClient>();
            rigGo.AddComponent<UnifiedInputRouter>();
            rigGo.AddComponent<GameFeelFeedback>();
            rigGo.AddComponent<GameHudBootstrap>();
            rigGo.AddComponent<MobileDualStickHUD>();
            rigGo.AddComponent<DungeonRoomController>();
            rigGo.AddComponent<MobileLobbyFlow>();

            EditorSceneManager.SaveScene(scene, MainScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(MainScenePath, true) };

            // 5. Master SpriteAtlas (prebuild batching, tight packing disabled for 9-slice UI safety)
            if (AssetDatabase.LoadAssetAtPath<SpriteAtlasAsset>(MasterAtlasPath) == null)
            {
                var atlas = new SpriteAtlasAsset();
                atlas.SetPackingSettings(new SpriteAtlasPackingSettings
                {
                    blockOffset = 1,
                    padding = 4,
                    enableRotation = false,
                    enableTightPacking = false
                });
                SpriteAtlasAsset.Save(atlas, MasterAtlasPath);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[WebGLBuildPipeline] Bootstrapped {MainScenePath} and {MasterAtlasPath}");
        }

        [MenuItem("LingChong/2. Apply optimize-web Release Settings")]
        public static void ApplyWebReleaseSettings()
        {
            var target = NamedBuildTarget.WebGL;
            PlayerSettings.SetIl2CppCodeGeneration(target, Il2CppCodeGeneration.OptimizeSize);
            PlayerSettings.SetManagedStrippingLevel(target, ManagedStrippingLevel.High);
            PlayerSettings.stripEngineCode = true;
            PlayerSettings.stripUnusedMeshComponents = true;
            PlayerSettings.WebGL.dataCaching = true;
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Brotli;
            PlayerSettings.WebGL.decompressionFallback = false;
            PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.None;
            PlayerSettings.WebGL.debugSymbolMode = WebGLDebugSymbolMode.Off;
            PlayerSettings.WebGL.wasm2023 = true;
            UnityEditor.WebGL.UserBuildSettings.codeOptimization = UnityEditor.WebGL.WasmCodeOptimization.DiskSizeLTO;
            AssetDatabase.SaveAssets();
            Debug.Log($"[WebGLBuildPipeline] Applied optimize-web release settings: il2cpp={PlayerSettings.GetIl2CppCodeGeneration(target)}, strip={PlayerSettings.GetManagedStrippingLevel(target)}, brotli={PlayerSettings.WebGL.compressionFormat}, wasm2023={PlayerSettings.WebGL.wasm2023}, codeOpt={UnityEditor.WebGL.UserBuildSettings.codeOptimization}");
        }

        [MenuItem("LingChong/3. Build WebGL Release (<= 4 MiB Budget)")]
        public static void BuildWebGLRelease()
        {
            BootstrapMainSceneAndAtlas();
            ApplyWebReleaseSettings();

            var outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Builds", "WebGL"));
            if (Directory.Exists(outDir))
            {
                Directory.Delete(outDir, true);
            }
            Directory.CreateDirectory(outDir);

            var scenes = EditorBuildSettings.scenes
                .Where(s => s.enabled)
                .Select(s => s.path)
                .ToArray();

            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = outDir,
                target = BuildTarget.WebGL,
                options = BuildOptions.None
            });

            if (report.summary.result != BuildResult.Succeeded)
            {
                throw new Exception($"WebGL build failed: {report.summary.result} (errors={report.summary.totalErrors})");
            }

            VerifyInitialPackageBudget(outDir);
        }

        public static long VerifyInitialPackageBudget(string webglOutDir)
        {
            var buildDir = Path.Combine(webglOutDir, "Build");
            if (!Directory.Exists(buildDir))
            {
                throw new DirectoryNotFoundException($"Missing WebGL Build directory: {buildDir}");
            }
            var files = Directory.GetFiles(buildDir, "*", SearchOption.TopDirectoryOnly).Select(f => new FileInfo(f)).ToArray();
            long total = files.Sum(f => f.Length);
            long coreCodeBytes = files.Where(f => !f.Name.Contains(".data")).Sum(f => f.Length);
            double totalMiB = total / (1024.0 * 1024.0);
            double coreMiB = coreCodeBytes / (1024.0 * 1024.0);
            Debug.Log($"[WebGLBuildPipeline] Core WASM+JS size: {coreMiB:F2} MiB (limit 4.00 MiB) | Combined Build/ (incl. CDN .data): {totalMiB:F2} MiB");
            if (coreCodeBytes > MaxInitialPackageBytes)
            {
                throw new Exception($"WebGL core WASM+JS package {coreMiB:F2} MiB exceeds hard 4.00 MiB Mini-Game initial subpackage budget!");
            }
            if (total > MaxInitialPackageBytes)
            {
                Debug.LogWarning($"[WebGLBuildPipeline] Combined Build/ is {totalMiB:F2} MiB; host *.data.br on CDN so Mini-Game initial package stays at {coreMiB:F2} MiB <= 4.00 MiB.");
            }
            return coreCodeBytes;
        }
    }
}
#endif
