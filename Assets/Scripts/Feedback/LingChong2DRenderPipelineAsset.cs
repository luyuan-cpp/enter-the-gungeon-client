using UnityEngine;
using UnityEngine.Rendering;

namespace LingChong.Feedback
{
    /// <summary>
    /// ScriptableObject RenderPipelineAsset (filename matches class name for Unity Player serialization).
    /// </summary>
    [CreateAssetMenu(menuName = "LingChong/2D Render Pipeline Asset", fileName = "LingChong2DPipeline")]
    public sealed class LingChong2DRenderPipelineAsset : RenderPipelineAsset<LingChong2DRenderPipeline>
    {
        protected override RenderPipeline CreatePipeline() => new LingChong2DRenderPipeline();
    }
}
