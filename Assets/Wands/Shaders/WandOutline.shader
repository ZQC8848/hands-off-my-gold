// 悬在空中的法杖的描边：隔着任何东西都看得见（ZTest Always）。
// 同一个 shader 做两种材质，按渲染队列先后画：
//  1. 遮罩（_Width = 0，不写颜色）：把杖自己的轮廓写进模板缓冲；
//  2. 描边（_Width > 0）：把网格沿法线在屏幕上往外推一圈，只画在模板之外，所以只剩一圈边。
// 往外推的量是现实里的固定宽度（_Width，米），所以离远了描边跟着杖一起变细；
// 再用屏幕比例夹一下（_MinScreen ~ _MaxScreen）：太远时不至于细到看不见，贴脸时不至于粗得离谱。
// 网格要用平滑过的法线，不然硬边会裂开。
// 模板只用最高位（128）：低位的 1 被房间墙洞的遮罩（StencilHoleMask）占着，共用的话描边在墙洞范围内会被切掉。
Shader "CallMeMerlin/WandOutline"
{
    Properties
    {
        _Color ("Color", Color) = (1, 0.85, 0.4, 1)
        _Width ("Width (meters)", Float) = 0.006
        _MinScreen ("Min Width (screen)", Float) = 0.002
        _MaxScreen ("Max Width (screen)", Float) = 0.012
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
                Ref 128
                ReadMask 128
                WriteMask 128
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
                float _Width, _MinScreen, _MaxScreen;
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
                if (len > 1e-5 && _Width > 0)
                {
                    // 现实里 _Width 米在屏幕上占多少：乘投影矩阵的缩放，除以 w
                    float screen = clamp(_Width * abs(UNITY_MATRIX_P[1][1]) / max(o.positionCS.w, 1e-4), _MinScreen, _MaxScreen);
                    o.positionCS.xy += nCS / len * screen * o.positionCS.w;
                }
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
