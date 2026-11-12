using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 传送门门洞里的夜晚（用户 2026-11-11 选的方案 C）：玩家在房间里时，墙洞外的小镇是白天，门洞里的小镇和夜市是夜晚。
///
/// 门洞里（模板 = 3）画的是 ShopDoor 层：夜市的摊位，和小镇的夜晚替身（NightMarket.BuildDoorNight）。
/// 这个通道画它们之前把全局的主光颜色和雾换成夜晚的值，画完换回去；用的是物体自己的着色器和材质，
/// 所以门洞里的明暗和玩家进门之后看到的一样（进门之后是 <see cref="NightMarket"/> 直接改场景的灯光）。
/// 环境光不在这里换：它是引擎按物体填的，全局变量盖不住（试过），由 NightMarket 按渲染器给。
/// </summary>
public class NightDoorFeature : ScriptableRendererFeature
{
    [Tooltip("门洞里要按夜晚画的层：ShopDoor（夜市的摊位和小镇的夜晚替身）。")]
    public LayerMask layers;
    public int stencilReference = 3;

    /// <summary>NightMarket 每次显示方式变了就设：玩家在房间里、传送门立着时为真。</summary>
    public static bool Active;
    /// <summary>月光的颜色（sRGB）和相对太阳光的强度倍数；夜晚的雾（sRGB）；雾的起止距离。</summary>
    public static Color MoonColor = Color.white, NightFog = Color.black;
    public static float MoonIntensity = 1f, NightFogStart = 70f, NightFogEnd = 1100f;

    Pass _pass;

    public override void Create()
    {
        _pass = new Pass { renderPassEvent = RenderPassEvent.AfterRenderingOpaques };
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (!Active || layers == 0)
            return;
        _pass.layers = layers;
        _pass.stencilReference = stencilReference;
        renderer.EnqueuePass(_pass);
    }

    class Pass : ScriptableRenderPass
    {
        public LayerMask layers;
        public int stencilReference;

        static readonly int k_MainLightColor = Shader.PropertyToID("_MainLightColor");
        static readonly int k_FogColor = Shader.PropertyToID("unity_FogColor");
        static readonly int k_FogParams = Shader.PropertyToID("unity_FogParams");
        static readonly ShaderTagId[] k_Tags =
        {
            new ShaderTagId("UniversalForward"), new ShaderTagId("UniversalForwardOnly"), new ShaderTagId("SRPDefaultUnlit"),
        };
        static readonly System.Collections.Generic.List<ShaderTagId> k_TagList = new(k_Tags);

        class PassData
        {
            public RendererListHandle list;
            public Vector4 dayLight, nightLight, dayFogColor, nightFogColor, dayFogParams, nightFogParams;
        }

        static Vector4 FogParams(float start, float end)
        {
            // 线性雾：z = -1 / (end - start)，w = end / (end - start)。x、y 是指数雾的密度，这里用不到
            float range = Mathf.Max(end - start, 1e-3f);
            float density = RenderSettings.fogDensity;
            return new Vector4(density / Mathf.Sqrt(Mathf.Log(2f)), density / Mathf.Log(2f), -1f / range, end / range);
        }

        // 这个项目的 URP 开着兼容模式（不走 RenderGraph），实际执行的是这个；下面的 RecordRenderGraph 留给以后关掉兼容模式时用
        [System.Obsolete]
        public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
        {
            var lightData = renderingData.lightData;
            if (lightData.mainLightIndex < 0)
                return;
            var sun = lightData.visibleLights[lightData.mainLightIndex];
            float intensity = sun.light != null ? sun.light.intensity : 1f;
            var cmd = CommandBufferPool.Get("NightDoor");
            cmd.SetGlobalVector(k_MainLightColor, MoonColor.linear * (intensity * MoonIntensity));
            cmd.SetGlobalVector(k_FogColor, CoreUtils.ConvertSRGBToActiveColorSpace(NightFog));
            cmd.SetGlobalVector(k_FogParams, FogParams(NightFogStart, NightFogEnd));






            context.ExecuteCommandBuffer(cmd);
            cmd.Clear();

            var draw = CreateDrawingSettings(k_TagList, ref renderingData, renderingData.cameraData.defaultOpaqueSortFlags);
            var filter = new FilteringSettings(RenderQueueRange.opaque, layers, 1u);
            var state = new RenderStateBlock(RenderStateMask.Stencil)
            {
                stencilReference = stencilReference,
                stencilState = new StencilState(true, 255, 255, CompareFunction.Equal, StencilOp.Keep, StencilOp.Keep, StencilOp.Keep),
            };
            context.DrawRenderers(renderingData.cullResults, ref draw, ref filter, ref state);

            cmd.SetGlobalVector(k_MainLightColor, sun.finalColor);
            cmd.SetGlobalVector(k_FogColor, CoreUtils.ConvertSRGBToActiveColorSpace(RenderSettings.fogColor));
            cmd.SetGlobalVector(k_FogParams, FogParams(RenderSettings.fogStartDistance, RenderSettings.fogEndDistance));
            context.ExecuteCommandBuffer(cmd);
            CommandBufferPool.Release(cmd);
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var resources = frameData.Get<UniversalResourceData>();
            var renderingData = frameData.Get<UniversalRenderingData>();
            var cameraData = frameData.Get<UniversalCameraData>();
            var lightData = frameData.Get<UniversalLightData>();
            if (lightData.mainLightIndex < 0)
                return;

            using var builder = renderGraph.AddRasterRenderPass<PassData>("NightDoor", out var data);

            var sun = lightData.visibleLights[lightData.mainLightIndex];
            data.dayLight = sun.finalColor;
            float intensity = sun.light != null ? sun.light.intensity : 1f;
            data.nightLight = MoonColor.linear * (intensity * MoonIntensity);
            data.dayFogColor = CoreUtils.ConvertSRGBToActiveColorSpace(RenderSettings.fogColor);
            data.nightFogColor = CoreUtils.ConvertSRGBToActiveColorSpace(NightFog);
            data.dayFogParams = FogParams(RenderSettings.fogStartDistance, RenderSettings.fogEndDistance);
            data.nightFogParams = FogParams(NightFogStart, NightFogEnd);

            var draw = RenderingUtils.CreateDrawingSettings(k_TagList, renderingData, cameraData, lightData, cameraData.defaultOpaqueSortFlags);
            var filter = new FilteringSettings(RenderQueueRange.opaque, layers, 1u);
            var state = new RenderStateBlock(RenderStateMask.Stencil)
            {
                stencilReference = stencilReference,
                stencilState = new StencilState(true, 255, 255, CompareFunction.Equal, StencilOp.Keep, StencilOp.Keep, StencilOp.Keep),
            };
            var tagValues = new NativeArray<ShaderTagId>(1, Allocator.Temp);
            var blocks = new NativeArray<RenderStateBlock>(1, Allocator.Temp);
            tagValues[0] = ShaderTagId.none;
            blocks[0] = state;
            var param = new RendererListParams(renderingData.cullResults, draw, filter)
            {
                tagValues = tagValues,
                stateBlocks = blocks,
                isPassTagName = false,
            };
            data.list = renderGraph.CreateRendererList(param);
            tagValues.Dispose();
            blocks.Dispose();

            builder.UseRendererList(data.list);
            builder.SetRenderAttachment(resources.activeColorTexture, 0);
            builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.Write);
            if (resources.mainShadowsTexture.IsValid())
                builder.UseTexture(resources.mainShadowsTexture);
            builder.AllowGlobalStateModification(true);
            builder.AllowPassCulling(false);

            builder.SetRenderFunc(static (PassData d, RasterGraphContext ctx) =>
            {
                var cmd = ctx.cmd;
                cmd.SetGlobalVector(k_MainLightColor, d.nightLight);
                cmd.SetGlobalVector(k_FogColor, d.nightFogColor);
                cmd.SetGlobalVector(k_FogParams, d.nightFogParams);






                cmd.DrawRendererList(d.list);
                cmd.SetGlobalVector(k_MainLightColor, d.dayLight);
                cmd.SetGlobalVector(k_FogColor, d.dayFogColor);
                cmd.SetGlobalVector(k_FogParams, d.dayFogParams);
            });
        }
    }
}
