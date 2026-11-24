// 激光在地板、家具顶面上烧出来的焦痕（用户 2026-11-24）：一串贴在表面上的小圆斑，中间黑、边缘柔，刚烧出来时中间还有一点余烬的橙光。
// 预乘混合、颜色和 alpha 一起写：黑色要靠 alpha 才能把透视画面里的真实地板压暗（只加颜色的话黑色什么都不加）。
// 顶点色：a = 整体的淡入淡出，r = 余烬还剩多少；uv 是圆斑里的位置，uv1.x 是每个圆斑自己的随机数（边缘的不规则）。
Shader "CallMeMerlin/Scorch"
{
    Properties
    {
        _Color ("Char Color (a = max darkness)", Color) = (0.03, 0.02, 0.02, 0.85)
        _Ember ("Ember Color", Color) = (1, 0.35, 0.05, 1)
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-20" "RenderType" = "Transparent" }
        Pass
        {
            Name "Scorch"
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
            half4 _Color;
            half4 _Ember;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; float2 seed : TEXCOORD1; half4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half seed : TEXCOORD1; half4 color : COLOR; UNITY_VERTEX_OUTPUT_STEREO };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv;
                o.seed = v.seed.x;
                o.color = v.color;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half2 p = i.uv * 2.0 - 1.0;
                half ang = atan2(p.y, p.x);
                // 边缘不是正圆：半径随角度起伏一点
                half r = length(p) / (0.9 + 0.1 * sin(ang * 3.0 + i.seed * 40.0) * sin(ang * 2.0 + i.seed * 17.0));
                half body = smoothstep(1.0, 0.35, r);
                half a = body * _Color.a * i.color.a;
                half ember = i.color.r * smoothstep(0.75, 0.0, r) * i.color.a;
                return half4(_Color.rgb * a + _Ember.rgb * ember, a);
            }
            ENDHLSL
        }
    }
}
