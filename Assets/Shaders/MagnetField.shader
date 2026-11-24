// 金币磁铁的吸力范围（用户 2026-11-24）：一个半透明的球，球和地面、别的东西相交的地方盖一层颜色。
// 同一个 shader 做几种材质（见 CoinMagnet），按渲染队列先后画：
//  壳（_Mode 0）：球面本身，正对着看很淡，斜着看（边缘）更亮。两面都画，人站在球里也看得到。
//  盖色（_Mode 1）：平涂。配合深度和模板，只落在"夹在球里面的虚拟物体表面"上：
//      人在球外：先画球的背面、深度测试取"比场景远"，把这些像素记进模板；再画正面、普通深度测试，只画在记过的像素上。
//      人在球里：直接画背面、深度测试取"比场景远"（挡在背面前面的东西都在球里）。
//  代理（_Mode 2）：真实的地板和家具是透视画面，没有网格可盖色。把地板和家具盒子的面画一遍，
//      只留球里面的部分（按到球心的距离裁掉球外的），贴着球面的一圈更亮。
// 预乘混合，颜色和 alpha 一起写（和 VisorLens 一样）：透视画面里真实世界被压暗一点、再加上这层颜色。
// 模板用第 64 位（128 是描边的，低位是墙洞和夜市的），画完由一份"清除"材质清掉。
Shader "CallMeMerlin/MagnetField"
{
    Properties
    {
        _Color ("Fill (rgb) and density (a)", Color) = (1, 0.78, 0.1, 0.18)
        _EdgeColor ("Edge / Rim (a = strength)", Color) = (1, 0.85, 0.35, 0.6)
        _RimPower ("Rim Power", Float) = 2.5
        _Center ("Sphere Centre (world)", Vector) = (0, 0, 0, 0)
        _Radius ("Sphere Radius", Float) = 1
        _Mode ("Mode (0 shell, 1 flat, 2 clipped proxy)", Float) = 0
        _Alpha ("Fade", Range(0, 1)) = 1
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 0
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("ZTest", Float) = 4
        [Enum(UnityEngine.Rendering.CompareFunction)] _StencilComp ("Stencil Comp", Float) = 8
        [Enum(UnityEngine.Rendering.StencilOp)] _StencilPass ("Stencil Pass", Float) = 0
        _ColorMask ("Color Mask", Float) = 15
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" "RenderType" = "Transparent" }
        Pass
        {
            Name "MagnetField"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest [_ZTest]
            Cull [_Cull]
            ColorMask [_ColorMask]
            Stencil
            {
                Ref 64
                ReadMask 64
                WriteMask 64
                Comp [_StencilComp]
                Pass [_StencilPass]
            }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
            half4 _Color;
            half4 _EdgeColor;
            float4 _Center;
            float _Radius;
            half _RimPower;
            half _Mode;
            half _Alpha;
            float _Cull, _ZTest, _StencilComp, _StencilPass, _ColorMask;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; half3 normalWS : TEXCOORD0; float3 positionWS : TEXCOORD1; UNITY_VERTEX_OUTPUT_STEREO };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half3 col = _Color.rgb;
                half a = _Color.a;
                if (_Mode < 0.5)
                {
                    half3 n = normalize(i.normalWS);
                    half3 v = normalize(GetWorldSpaceViewDir(i.positionWS));
                    half rim = pow(1.0 - saturate(abs(dot(n, v))), _RimPower);
                    a = saturate(_Color.a + rim * _EdgeColor.a);
                    col = lerp(_Color.rgb, _EdgeColor.rgb, rim);
                }
                else if (_Mode > 1.5)
                {
                    float d = distance(i.positionWS, _Center.xyz);
                    clip(_Radius - d);
                    half band = smoothstep(_Radius - 0.06, _Radius - 0.008, d);
                    a = lerp(_Color.a, _EdgeColor.a, band);
                    col = lerp(_Color.rgb, _EdgeColor.rgb, band);
                }
                a *= _Alpha;
                return half4(col * a, a);
            }
            ENDHLSL
        }
    }
}
