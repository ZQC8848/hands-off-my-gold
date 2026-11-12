// 商店里封住商品的东西：半透明的淡红色球、缠在外面的锁链、挂在正面的锁（用户 2026-11-12：三样都是半透明质感，
// 锁链和锁的颜色和球接近、更深一些）。
// 不受场景光照：颜色 = 底色 × 一点固定方向的明暗 + 边缘的亮边（越斜着看越亮、越不透明），再加一层闪光（购买失败时锁闪红）。
// _Alpha 整体淡出（购买成功时球和链环消失）。不写深度；只改颜色不改 alpha 通道（夜市里画面已经被盖满，alpha 留给透视用）。
Shader "CallMeMerlin/ShopSeal"
{
    Properties
    {
        _Color ("Color", Color) = (1, 0.45, 0.45, 0.28)
        _RimColor ("Rim Color", Color) = (1, 0.75, 0.75, 0.9)
        _RimPower ("Rim Power", Float) = 2.5
        _Flash ("Flash", Color) = (0, 0, 0, 0)
        _Alpha ("Alpha", Float) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" }
        Pass
        {
            Name "ShopSeal"
            Blend SrcAlpha OneMinusSrcAlpha, Zero One
            ZWrite Off
            ZTest LEqual
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
            half4 _Color;
            half4 _RimColor;
            half _RimPower;
            half4 _Flash;
            half _Alpha;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; half3 normalWS : TEXCOORD0; float3 viewWS : TEXCOORD1; UNITY_VERTEX_OUTPUT_STEREO };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.viewWS = GetWorldSpaceViewDir(positionWS);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half3 n = normalize(i.normalWS);
                half3 v = normalize(i.viewWS);
                half rim = pow(1.0 - saturate(dot(n, v)), _RimPower);
                half shade = 0.75 + 0.25 * saturate(dot(n, normalize(half3(0.3, 0.9, 0.2))));
                half3 color = lerp(_Color.rgb * shade, _RimColor.rgb, rim * _RimColor.a) + _Flash.rgb * _Flash.a;
                half alpha = saturate(lerp(_Color.a, 1.0, rim * _RimColor.a) + _Flash.a * 0.5) * _Alpha;
                return half4(color, alpha);
            }
            ENDHLSL
        }
    }
}
