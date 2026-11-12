using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

/// <summary>
/// 传送门的门洞里是"另一个时间"的小镇（用户 2026-11-11 选的方案 C）：
///   玩家在房间里（白天）：门洞里（模板 = 3）是夜晚的小镇和夜市 —— <see cref="Slot.NightThroughDoor"/>；
///   玩家在夜市里（夜晚）：门洞里看到房间，房间墙洞外（模板 = 5）是白天的小镇 —— <see cref="Slot.DayThroughDoor"/>。
///
/// 两种情况画的都不是小镇本身，而是它的一份替身（NightMarket.BuildTownCopies，各自在一个只给这个通道用的层上）。
/// 这个通道画它们之前把全局的主光颜色和雾换成那个时间的值，画完换回当前的值；用的是物体自己的着色器和材质，
/// 所以和"真的在那个时间"看到的一样。
/// 环境光不在这里换：它是引擎按物体填的，全局变量盖不住（试过三种办法），由 NightMarket 按渲染器给。
///
/// 渲染器里放两个这个通道，各管一个 <see cref="Slot"/>。类名沿用最早只有夜晚那一个时的名字。
/// </summary>
public class NightDoorFeature : ScriptableRendererFeature
{
    public enum Slot { NightThroughDoor = 0, DayThroughDoor = 1 }

    public Slot slot;
    [Tooltip("这个通道画的层：夜晚的是 ShopDoor（夜市的摊位和小镇的夜晚替身），白天的是 ShopDay（小镇的白天替身）。")]
    public LayerMask layers;
    public int stencilReference = 3;

    /// <summary>某一个时间的灯光。NightMarket 设。</summary>
    public class Look
    {
        /// <summary>现在要不要画。</summary>
        public bool active;
        /// <summary>主光的最终颜色（线性空间，已经乘了强度）。</summary>
        public Vector4 light;
        /// <summary>雾的颜色（sRGB）和起止距离（线性雾）。</summary>
        public Color fog;
        public float fogStart, fogEnd;
    }

    public static readonly Look[] Looks = { new Look(), new Look() };

    Pass _pass;

    public override void Create()
    {
        _pass = new Pass { renderPassEvent = RenderPassEvent.AfterRenderingOpaques };
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        var look = Looks[(int)slot];
        if (!look.active || layers == 0)
            return;
        _pass.look = look;
        _pass.layers = layers;
        _pass.stencilReference = stencilReference;
        renderer.EnqueuePass(_pass);
    }

    class Pass : ScriptableRenderPass
    {
        public Look look;
        public LayerMask layers;
        public int stencilReference;

        static readonly int k_MainLightColor = Shader.PropertyToID("_MainLightColor");
        static readonly int k_FogColor = Shader.PropertyToID("unity_FogColor");
        static readonly int k_FogParams = Shader.PropertyToID("unity_FogParams");
        static readonly System.Collections.Generic.List<ShaderTagId> k_TagList = new()
        {
            new ShaderTagId("UniversalForward"), new ShaderTagId("UniversalForwardOnly"), new ShaderTagId("SRPDefaultUnlit"),
        };

        class PassData
        {
            public RendererListHandle list;
            public Vector4 nowLight, light, nowFogColor, fogColor, nowFogParams, fogParams;
        }

        static Vector4 FogParams(float start, float end)
        {
            // 线性雾：z = -1 / (end - start)，w = end / (end - start)。x、y 是指数雾的密度，这里用不到
            float range = Mathf.Max(end - start, 1e-3f);
            float density = RenderSettings.fogDensity;
            return new Vector4(density / Mathf.Sqrt(Mathf.Log(2f)), density / Mathf.Log(2f), -1f / range, end / range);
        }

        RenderStateBlock StencilEqual()
        {
            return new RenderStateBlock(RenderStateMask.Stencil)
            {
                stencilReference = stencilReference,
                stencilState = new StencilState(true, 255, 255, CompareFunction.Equal, StencilOp.Keep, StencilOp.Keep, StencilOp.Keep),
            };
        }

        // 这个项目的 URP 开着兼容模式（不走 RenderGraph），实际执行的是这个；下面的 RecordRenderGraph 留给以后关掉兼容模式时用
        [System.Obsolete]
        public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
        {
            var lightData = renderingData.lightData;
            if (lightData.mainLightIndex < 0)
                return;
            var sun = lightData.visibleLights[lightData.mainLightIndex];
            var cmd = CommandBufferPool.Get("TimeThroughDoor");
            cmd.SetGlobalVector(k_MainLightColor, look.light);
            cmd.SetGlobalVector(k_FogColor, CoreUtils.ConvertSRGBToActiveColorSpace(look.fog));
            cmd.SetGlobalVector(k_FogParams, FogParams(look.fogStart, look.fogEnd));
            context.ExecuteCommandBuffer(cmd);
            cmd.Clear();

            var draw = CreateDrawingSettings(k_TagList, ref renderingData, renderingData.cameraData.defaultOpaqueSortFlags);
            var filter = new FilteringSettings(RenderQueueRange.opaque, layers);
            var state = StencilEqual();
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

            using var builder = renderGraph.AddRasterRenderPass<PassData>("TimeThroughDoor", out var data);

            data.nowLight = lightData.visibleLights[lightData.mainLightIndex].finalColor;
            data.light = look.light;
            data.nowFogColor = CoreUtils.ConvertSRGBToActiveColorSpace(RenderSettings.fogColor);
            data.fogColor = CoreUtils.ConvertSRGBToActiveColorSpace(look.fog);
            data.nowFogParams = FogParams(RenderSettings.fogStartDistance, RenderSettings.fogEndDistance);
            data.fogParams = FogParams(look.fogStart, look.fogEnd);

            var draw = RenderingUtils.CreateDrawingSettings(k_TagList, renderingData, cameraData, lightData, cameraData.defaultOpaqueSortFlags);
            var filter = new FilteringSettings(RenderQueueRange.opaque, layers);
            var tagValues = new NativeArray<ShaderTagId>(1, Allocator.Temp);
            var blocks = new NativeArray<RenderStateBlock>(1, Allocator.Temp);
            tagValues[0] = ShaderTagId.none;
            blocks[0] = StencilEqual();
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
                cmd.SetGlobalVector(k_MainLightColor, d.light);
                cmd.SetGlobalVector(k_FogColor, d.fogColor);
                cmd.SetGlobalVector(k_FogParams, d.fogParams);
                cmd.DrawRendererList(d.list);
                cmd.SetGlobalVector(k_MainLightColor, d.nowLight);
                cmd.SetGlobalVector(k_FogColor, d.nowFogColor);
                cmd.SetGlobalVector(k_FogParams, d.nowFogParams);
            });
        }
    }
}
