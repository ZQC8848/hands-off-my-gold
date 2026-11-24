// 戴上激光墨镜之后盖在整个画面上的红色滤镜：一块跟着头走的面片，和镜片（VisorLens）是同一种混合 ——
// 预乘、颜色和 alpha 一起写，所以后面的东西（虚拟的和透视画面里的真实世界）一起变暗、染红。
// _Color.a 是浓度（由 LaserVisor 按过热程度调）；四周比中间浓一点，像隔着镜片看。不做深度测试，盖在所有东西上面
// （平面界面在更后面的渲染步骤里画，不受影响）。
Shader "CallMeMerlin/VisorFilter"
{
    Properties
    {
        _Color ("Tint (rgb) and density (a)", Color) = (1, 0.08, 0.10, 0.18)
        _Edge ("Extra density at the edge", Range(0, 1)) = 0.25
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+900" "RenderType" = "Transparent" }
        Pass
        {
            Name "VisorFilter"
            Blend One OneMinusSrcAlpha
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
            half _Edge;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half2 d = (i.uv - 0.5) * 2.0;
                half a = saturate(_Color.a * (1.0 + _Edge * saturate(dot(d, d) * 2.5)));
                return half4(_Color.rgb * a, a);
            }
            ENDHLSL
        }
    }
}
