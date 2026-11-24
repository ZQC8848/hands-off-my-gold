// 墙壁修复枪投出来的扫描范围（用户 2026-11-23 选的"利落的扫描线"）。一个网格里有四种东西，用 uv1.x 区分：
//   0 四棱锥的侧面：中间几乎透明，靠近棱的地方亮一点；一道道细横纹从枪口流向墙面；快到墙的那一段淡出
//   1 线（棱线、墙上的角括号）：中心亮，向两侧柔和衰减
//   2 墙上的底光：很淡的一层，边上稍亮；一条扫描线上下来回扫，后面带一条拖尾（uv1.y = 扫到哪儿，uv1.z = 方向）
// 顶点颜色的 alpha 是这一处的基础亮度。叠加发光，不写深度。整体带一点不规则的闪烁。
// alpha 通道也加进去：PICO 用画面的 alpha 决定真实世界露出多少，不加的话光在透视画面上看不见。
Shader "CallMeMerlin/RepairBeam"
{
    Properties
    {
        _Color ("Tint", Color) = (0.3, 0.85, 1, 1)
        _Intensity ("Intensity", Float) = 1
        _EdgeWidth ("Side edge glow width", Range(0.01, 0.5)) = 0.07
        _Stripes ("Stripes along the cone", Float) = 4
        _StripeSpeed ("Stripe speed", Float) = 1.1
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+50" "RenderType" = "Transparent" }
        Pass
        {
            Name "RepairBeam"
            Blend SrcAlpha One, One OneMinusSrcAlpha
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
            half _Intensity, _EdgeWidth, _Stripes, _StripeSpeed;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
                float3 uv : TEXCOORD0;     // (u·q, v·q, q)：见 RepairGun.Quad
                float4 kind : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float3 uv : TEXCOORD0;
                float4 kind : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.color = v.color;
                o.uv = v.uv;
                o.kind = v.kind;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half kind = i.kind.x;
                float2 uv = i.uv.xy / max(i.uv.z, 1e-5);
                half u = uv.x, v = uv.y;
                half a;
                if (kind < 0.5)
                {
                    // 侧面：到最近那条棱的距离
                    half d = min(u, 1.0 - u);
                    half edge = exp(-d / _EdgeWidth) * 0.38;
                    // 细横纹往墙那边流
                    half along = i.kind.w;
                    half s = frac(along * _Stripes - _Time.y * _StripeSpeed);
                    half stripe = smoothstep(0.0, 0.03, s) * smoothstep(0.09, 0.03, s);
                    // 横纹在面的中间很淡、靠棱处亮一点
                    stripe *= 0.07 + 0.30 * exp(-d / (_EdgeWidth * 2.0));
                    half ends = smoothstep(0.0, 0.05, along) * smoothstep(1.0, 0.80, along);
                    a = (edge + stripe + 0.006) * ends;
                }
                else if (kind < 1.5)
                {
                    // 线：中心一条亮芯，外面一圈柔光
                    half c = 1.0 - abs(u * 2.0 - 1.0);
                    a = smoothstep(0.55, 0.95, c) + c * c * 0.35;
                }
                else
                {
                    // 墙上的底光
                    half ex = min(u, 1.0 - u), ey = min(v, 1.0 - v);
                    half border = exp(-min(ex, ey) / 0.05) * 0.30;
                    half d = (i.kind.y - v) * i.kind.z;      // 扫描线后面是正的
                    half trail = d > 0.0 ? exp(-d * 9.0) * 0.55 : 0.0;
                    half core = smoothstep(0.012, 0.0, abs(i.kind.y - v));
                    a = 0.02 + border * 0.6 + trail * 0.7 + core;
                    a *= smoothstep(0.0, 0.01, min(ex, ey));
                }
                // 不规则的轻微闪烁
                half flicker = 0.93 + 0.04 * sin(_Time.y * 37.0) + 0.03 * sin(_Time.y * 91.7 + 1.3);
                a = saturate(a * i.color.a * _Intensity * flicker);
                return half4(_Color.rgb * i.color.rgb, a);
            }
            ENDHLSL
        }
    }
}
