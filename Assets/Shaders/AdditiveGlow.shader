// 假的光晕（代替后处理 bloom）：一张四边形，中心亮、往外按距离衰减到 0，颜色相加。
// 不用贴图：衰减在片元里按 uv 到中心的距离算。顶点色是光的颜色和强度。不写深度，不受雾影响。
// 夜市里灯笼、火把、亮窗的光晕和地上的光斑都用它（用户 2026-11-12：bloom 用假的）。
Shader "CallMeMerlin/AdditiveGlow"
{
    Properties
    {
        _Intensity ("Intensity", Float) = 1
        _Falloff ("Falloff", Float) = 2
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+50" "RenderType" = "Transparent" }
        Pass
        {
            Name "AdditiveGlow"
            Blend One One
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
            float _Intensity;
            float _Falloff;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; UNITY_VERTEX_OUTPUT_STEREO };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half d = saturate(1.0 - length(i.uv - 0.5) * 2.0);
                half a = pow(d, _Falloff) * _Intensity * i.color.a;
                return half4(i.color.rgb * a, 0);
            }
            ENDHLSL
        }
    }
}
