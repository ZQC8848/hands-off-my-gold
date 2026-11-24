// 激光墨镜的镜片：红色的有色玻璃（用户 2026-11-24）。透过它看，后面的东西（虚拟的和透视画面里的真实世界）都变暗、染红。
// 做法：预乘混合，颜色和 alpha 一起写。透视画面最后是"画面颜色 + 真实世界 ×（1 − 画面 alpha）"，
// 所以镜片这里 alpha 写成 a，真实世界被压暗到 (1 − a)，再加上 红色 × a；对虚拟的东西也是同一个式子。
// （项目里别的半透明材质只改颜色不动 alpha，那样真实世界不会变暗，只是多一层光，不像玻璃。）
// 两面都画（镜片是一张单面的片，从后面也要看得见）；不写深度；队列比商品球早一点，摆在球里时先画镜片。
// 斜着看更浓、更亮（玻璃的边缘反光）；再加一道很淡的斜向高光。
Shader "CallMeMerlin/VisorLens"
{
    Properties
    {
        _Color ("Tint (rgb) and density (a)", Color) = (1, 0.08, 0.10, 0.55)
        _RimColor ("Rim Color (a = strength)", Color) = (1, 0.45, 0.40, 0.75)
        _RimPower ("Rim Power", Float) = 2.2
        _Glint ("Glint Strength", Range(0, 1)) = 0.18
        _Alpha ("Fade", Range(0, 1)) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-10" "RenderType" = "Transparent" }
        Pass
        {
            Name "VisorLens"
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
            half4 _Color;
            half4 _RimColor;
            half _RimPower;
            half _Glint;
            half _Alpha;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; half3 normalWS : TEXCOORD0; float3 viewWS : TEXCOORD1; float2 uv : TEXCOORD2; UNITY_VERTEX_OUTPUT_STEREO };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.viewWS = GetWorldSpaceViewDir(positionWS);
                o.uv = v.uv;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half3 n = normalize(i.normalWS);
                half3 v = normalize(i.viewWS);
                half facing = abs(dot(n, v));                       // 两面都画：背面也当正面算
                half rim = pow(1.0 - saturate(facing), _RimPower) * _RimColor.a;
                // 一道斜向的高光带，位置跟着视线挪一点
                half band = i.uv.x * 0.9 + i.uv.y * 0.6 + dot(v, half3(0.35, 0.2, 0.0));
                half glint = smoothstep(0.06, 0.0, abs(frac(band) - 0.5) - 0.02) * _Glint;
                half a = saturate(lerp(_Color.a, 1.0, rim)) * _Alpha;
                half3 tint = lerp(_Color.rgb, _RimColor.rgb, rim);
                // 预乘：颜色已经乘过 alpha；高光是加上去的，不增加遮挡
                return half4(tint * a + glint * _Alpha * half3(1.0, 0.75, 0.7), a);
            }
            ENDHLSL
        }
    }
}
