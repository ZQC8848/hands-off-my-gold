// 游戏界面的底板、按钮、指示线（用户 2026-11-23 选的"深色圆角板"）：顶点颜色，不受光照，不透明度可以整体调（_Alpha）。
// 永远画在最前面（不做深度测试），先后顺序靠材质的 renderQueue。
// alpha 通道也写进去：PICO 用画面的 alpha 决定真实世界露出多少，不写的话底板在透视画面上是透明的。
Shader "CallMeMerlin/UiPanel"
{
    Properties
    {
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _Alpha ("Alpha", Float) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Overlay" "RenderType" = "Transparent" }
        Pass
        {
            Name "UiPanel"
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
            half4 _Color;
            half _Alpha;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; half4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; half4 color : COLOR; UNITY_VERTEX_OUTPUT_STEREO };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.color = v.color * _Color;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                return half4(i.color.rgb, i.color.a * _Alpha);
            }
            ENDHLSL
        }
    }
}
