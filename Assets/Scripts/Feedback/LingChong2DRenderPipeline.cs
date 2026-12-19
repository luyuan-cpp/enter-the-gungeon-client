using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace LingChong.Feedback
{
    /// <summary>
    /// Ultra-lightweight ScriptableRenderPipeline for Unity 7 WebGL / Mobile / PC 2D games:
    /// - Satisfies Unity 7's mandatory SRP requirement without bundling multi-MB URP WASM bloat
    ///   (keeps WebGL core package <= 4.00 MiB).
    /// - Zero per-frame GC allocations (reuses CommandBuffer & ShaderTagIds).
    /// - Renders 2D background + Nano Banana 3 sprites (with DaoistSpriteHitFlashRim shader) + UGUI Overlay.
    /// </summary>
    public sealed class LingChong2DRenderPipeline : RenderPipeline
    {
        private static readonly ShaderTagId TagSrpDefaultUnlit = new ShaderTagId("SRPDefaultUnlit");
        private static readonly ShaderTagId TagAlways = new ShaderTagId("Always");
        private static readonly ShaderTagId TagUniversal2D = new ShaderTagId("Universal2D");
        private static readonly ShaderTagId TagForwardBase = new ShaderTagId("ForwardBase");

        private readonly CommandBuffer _cmd = new CommandBuffer { name = "LingChong2D" };

        public LingChong2DRenderPipeline()
        {
            SupportedRenderingFeatures.active.rendersUIOverlay = true;
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            _cmd.Release();
        }

        protected override void Render(ScriptableRenderContext context, Camera[] cameras)
        {
            if (cameras == null) return;
            for (int i = 0; i < cameras.Length; i++)
            {
                RenderSingleCamera(context, cameras[i]);
            }
        }

        protected override void Render(ScriptableRenderContext context, List<Camera> cameras)
        {
            if (cameras == null) return;
            BeginContextRendering(context, cameras);
            for (int i = 0; i < cameras.Count; i++)
            {
                RenderSingleCamera(context, cameras[i]);
            }
            EndContextRendering(context, cameras);
        }

        private void RenderSingleCamera(ScriptableRenderContext context, Camera cam)
        {
            if (cam == null) return;
            BeginCameraRendering(context, cam);
            context.SetupCameraProperties(cam, false);

            _cmd.Clear();
            _cmd.SetRenderTarget(BuiltinRenderTextureType.CameraTarget);
            _cmd.ClearRenderTarget(true, true, cam.backgroundColor);

            if (cam.TryGetCullingParameters(out var cullParams))
            {
                var cull = context.Cull(ref cullParams);
                var sorting = new SortingSettings(cam)
                {
                    criteria = SortingCriteria.CommonTransparent
                };
                var drawSettings = new DrawingSettings(TagSrpDefaultUnlit, sorting);
                drawSettings.SetShaderPassName(1, TagAlways);
                drawSettings.SetShaderPassName(2, TagUniversal2D);
                drawSettings.SetShaderPassName(3, TagForwardBase);
                var filterSettings = new FilteringSettings(RenderQueueRange.all);
                var rlParams = new RendererListParams(cull, drawSettings, filterSettings);
                _cmd.DrawRendererList(context.CreateRendererList(ref rlParams));
            }

            _cmd.DrawRendererList(context.CreateUIOverlayRendererList(cam, UISubset.All));
            context.ExecuteCommandBuffer(_cmd);
            _cmd.Clear();
            context.Submit();

            EndCameraRendering(context, cam);
        }
    }
}
