// Sky for the arena seen through wall and ceiling holes. The camera clears to transparent for
// passthrough, so the regular skybox cannot be used; this dome sits on the Arena layer and is drawn by
// the stencil-limited Arena renderer feature like the rest of the arena.
//
// The look is a port of "Stylized/Sky" (Customizable Skybox), the skybox of DemoXRHands, so the dome can
// copy the Sunset4 material's values: same property names, same math. Differences: URP HLSL, Cull Front
// (seen from inside), the view direction is measured from the dome center instead of the world origin,
// and the sun direction comes from URP's main light.
Shader "CallMeMerlin/ArenaSkyDome"
{
    Properties
    {
        [Header(Sun Disc)]
        _SunDiscColor ("Color", Color) = (1, 1, 1, 1)
        _SunDiscMultiplier ("Multiplier", float) = 25
        _SunDiscExponent ("Exponent", float) = 125000

        [Header(Sun Halo)]
        _SunHaloColor ("Color", Color) = (0.8970588, 0.7760561, 0.6661981, 1)
        _SunHaloExponent ("Exponent", float) = 125
        _SunHaloContribution ("Contribution", Range(0, 1)) = 0.75

        [Header(Horizon Line)]
        _HorizonLineColor ("Color", Color) = (0.9044118, 0.8872592, 0.7913603, 1)
        _HorizonLineExponent ("Exponent", float) = 4
        _HorizonLineContribution ("Contribution", Range(0, 1)) = 0.25

        [Header(Sky Gradient)]
        _SkyGradientTop ("Top", Color) = (0.172549, 0.5686274, 0.6941177, 1)
        _SkyGradientBottom ("Bottom", Color) = (0.764706, 0.8156863, 0.8509805, 1)
        _SkyGradientExponent ("Exponent", float) = 2.5
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Background" "RenderType" = "Opaque" }
        Pass
        {
            Name "SkyDome"
            Tags { "LightMode" = "UniversalForward" }
            Cull Front
            ZWrite Off
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _SunDiscColor;
                float _SunDiscExponent;
                float _SunDiscMultiplier;
                float4 _SunHaloColor;
                float _SunHaloExponent;
                float _SunHaloContribution;
                float4 _HorizonLineColor;
                float _HorizonLineExponent;
                float _HorizonLineContribution;
                float4 _SkyGradientTop;
                float4 _SkyGradientBottom;
                float _SkyGradientExponent;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 dirWS : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(positionWS);
                o.dirWS = positionWS - GetObjectToWorldMatrix()._m03_m13_m23;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 dir = normalize(i.dirWS);
                float3 sunDir = GetMainLight().direction;

                float maskHorizon = dot(dir, float3(0, 1, 0));
                float maskSunDir = dot(dir, sunDir);

                float maskSun = pow(saturate(maskSunDir), _SunDiscExponent);
                maskSun = saturate(maskSun * _SunDiscMultiplier);

                float3 sunHaloColor = _SunHaloColor.rgb * _SunHaloContribution;
                float bellCurve = pow(saturate(maskSunDir), _SunHaloExponent * saturate(abs(maskHorizon)));
                float horizonSoften = 1 - pow(1 - saturate(maskHorizon), 50);
                sunHaloColor *= saturate(bellCurve * horizonSoften);

                float3 horizonLineColor = _HorizonLineColor.rgb * saturate(pow(1 - abs(maskHorizon), _HorizonLineExponent));
                horizonLineColor = lerp(0, horizonLineColor, _HorizonLineContribution);

                float3 skyGradientColor = lerp(_SkyGradientTop.rgb, _SkyGradientBottom.rgb, pow(1 - saturate(maskHorizon), _SkyGradientExponent));

                float3 finalColor = lerp(saturate(sunHaloColor + horizonLineColor + skyGradientColor), _SunDiscColor.rgb, maskSun);
                return half4(finalColor, 1);
            }
            ENDHLSL
        }
    }
}
