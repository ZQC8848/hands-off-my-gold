// Marks the area of a breakable wall: writes stencil = _StencilRef where the mask quad is drawn,
// no color and no depth. The arena (stencil Equal 1) can only appear inside this area, and only where no
// intact wall fragment in front wrote depth, i.e. through holes.
Shader "CallMeMerlin/StencilHoleMask"
{
    Properties
    {
        _StencilRef ("Stencil Ref", Int) = 1
        // 平时无条件写（Comp Always = 8）。玩家在夜市里时，墙洞的遮罩只在传送门的门洞里写：
        // Ref 5，Comp Equal(3)，ReadMask 4 —— 模板第 2 位是 1 的地方（门洞写的是 4）改成 5。见 BreakableWall.SetMarketView。
        _StencilComp ("Stencil Comp", Int) = 8
        _StencilReadMask ("Stencil Read Mask", Int) = 255
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry-20" "RenderType" = "Opaque" }
        Pass
        {
            Name "StencilHoleMask"
            ColorMask 0
            ZWrite Off
            ZTest LEqual
            Cull Off
            Stencil
            {
                Ref [_StencilRef]
                ReadMask [_StencilReadMask]
                Comp [_StencilComp]
                Pass Replace
            }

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
