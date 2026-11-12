// 传送门门洞上的"夜色"：一张盖在门洞上的四边形，把门洞里已经画好的东西（白天的小镇、夜市的摊位）乘上一层深蓝，
// 看起来像夜晚。这样玩家在房间里时，墙洞外的小镇还是白天，只有门洞里是夜晚（用户 2026-11-11）；
// 真正的夜晚（月光、星空、亮窗）进了门才切换。
// 只在模板 = 3（门洞）的地方画；按深度测试，挡在门前面的东西不受影响；灯笼的光晕在它之后相加，不会被压暗。
Shader "CallMeMerlin/DoorNightTint"
{
    Properties
    {
        _Tint ("Tint", Color) = (0.26, 0.32, 0.58, 1)
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-10" "RenderType" = "Transparent" }
        Pass
        {
            Name "DoorNightTint"
            Blend DstColor Zero, Zero One
            ZWrite Off
            ZTest LEqual
            Cull Off
            Stencil { Ref 3 Comp Equal }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
            half4 _Tint;
            CBUFFER_END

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

            half4 frag(Varyings i) : SV_Target
            {
                return half4(_Tint.rgb, 1);
            }
            ENDHLSL
        }
    }
}
