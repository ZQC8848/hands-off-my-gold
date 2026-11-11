// 悬在空中的法杖的描边：隔着任何东西都看得见（ZTest Always）。
// 同一个 shader 做两种材质，按渲染队列先后画：
//  1. 遮罩（_Width = 0，不写颜色）：把杖自己的轮廓写进模板缓冲；
//  2. 描边（_Width > 0）：把网格沿法线在屏幕上往外推一圈，只画在模板之外，所以只剩一圈边。
// 往外推的量按屏幕算（乘了 w），远近看起来一样粗。网格要用平滑过的法线，不然硬边会裂开。
Shader "CallMeMerlin/WandOutline"
{
    Properties
    {
        _Color ("Color", Color) = (1, 0.85, 0.4, 1)
        _Width ("Width (screen)", Float) = 0.012
        [Enum(UnityEngine.Rendering.CompareFunction)] _StencilComp ("Stencil Comp", Float) = 8
        [Enum(UnityEngine.Rendering.StencilOp)] _StencilPass ("Stencil Pass", Float) = 0
        _ColorMask ("Color Mask", Float) = 15
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Overlay" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Cull Off
            ZTest Always
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            ColorMask [_ColorMask]
            Stencil
            {
                Ref 1
                Comp [_StencilComp]
                Pass [_StencilPass]
            }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };
            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _Width;
                float _StencilComp, _StencilPass, _ColorMask;
            CBUFFER_END

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                float3 nWS = TransformObjectToWorldNormal(v.normalOS);
                float2 nCS = mul((float3x3)UNITY_MATRIX_VP, nWS).xy;
                float len = length(nCS);
                if (len > 1e-5)
                    o.positionCS.xy += nCS / len * _Width * o.positionCS.w;
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                return _Color;
            }
            ENDHLSL
        }
    }
}
