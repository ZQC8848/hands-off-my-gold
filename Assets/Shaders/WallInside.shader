// 墙碎块的侧面（厚度面），只用在还连在墙上的碎块上。
// 和标准 Lit 的区别只有一条：带商店传送门的门洞规则（玩家在房间里时门洞里不画，在夜市里时只在门洞里画）。墙的正面（VoronoiCrackWall）在门洞里本来就不画，
// 侧面以前用标准 Lit，没有这条规则，于是从门洞里看过去，后面那面墙的碎块侧面排成一条条细线，像裂缝（用户 2026-11-11）。
// 光照和 VoronoiCrackWall 一样：主光的漫反射加环境光，不接收阴影，不受雾影响。
// 掉下来的碎块还是用原来的标准 Lit 材质（它们可以出现在门洞前面）。
Shader "CallMeMerlin/WallInside"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (0.32, 0.28, 0.25, 1)
        // 商店传送门的门洞规则（BreakableWall.SetMarketView 设）：
        //   玩家在房间里：门洞里（模板值 3）不画墙 —— Ref 3，Comp NotEqual(6)，ReadMask 255；
        //   玩家在夜市里：墙只在门洞里画（模板第 2 位，值 4 或 5）—— Ref 4，Comp Equal(3)，ReadMask 4。
        [HideInInspector] _DoorStencilRef ("Door Stencil Ref", Int) = 3
        [HideInInspector] _DoorStencilComp ("Door Stencil Comp", Int) = 6
        [HideInInspector] _DoorStencilReadMask ("Door Stencil Read Mask", Int) = 255
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Stencil
            {
                Ref [_DoorStencilRef]
                ReadMask [_DoorStencilReadMask]
                Comp [_DoorStencilComp]
            }
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
            half4 _BaseColor;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; half3 normalWS : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half3 n = normalize(i.normalWS);
                Light mainLight = GetMainLight();
                half3 lit = _BaseColor.rgb * (mainLight.color * saturate(dot(n, mainLight.direction)) + SampleSH(n));
                return half4(lit, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            Stencil
            {
                Ref [_DoorStencilRef]
                ReadMask [_DoorStencilReadMask]
                Comp [_DoorStencilComp]
            }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                return o;
            }

            half4 frag(Varyings i) : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
