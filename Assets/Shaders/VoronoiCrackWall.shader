// Wall surface that draws cracks along the boundaries of its Voronoi fragments.
//
// The seeds live on a jittered grid: every grid cell (_CellSize meters) holds one seed whose offset
// comes from an integer hash of the cell coordinates and _PatternSeed. BreakableWall uses the same hash
// in C# to cut the wall into the Voronoi cells of those seeds, so the cracks drawn here are exactly the
// fragment seams. Because the seeds are computed, not uploaded, a wall can be any size and a pixel only
// looks at the 3x3 / 5x5 cells around it. Wall-space positions (meters from the wall's lower-left
// corner) come from UV2, baked per vertex, so the cracks stay on a fragment after it breaks off.
//
// Cracks only appear inside the reveal radius of a hit (_WallHits: xy = wall-space point, z = radius,
// w = depth). Depth widens the cracks near the hit point; repeated hits on the same spot mostly add depth.
//
// _Overlay = 1 is for real walls seen through passthrough: the wall writes depth (so whatever is behind
// it stays hidden) but outputs alpha 0 except on the cracks, which are composited over the real wall as
// premultiplied dark color. _Overlay = 0 is the solid gray wall (editor prototype, fallen fragments).
Shader "CallMeMerlin/VoronoiCrackWall"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (0.55, 0.55, 0.57, 1)
        _BaseMap ("Base Map", 2D) = "white" {}
        _CrackColor ("Crack Color", Color) = (0.06, 0.05, 0.05, 1)
        [HDR] _CrackGlow ("Crack Glow", Color) = (0, 0, 0, 0)
        _CrackWidth ("Crack Width (m)", Range(0.001, 0.05)) = 0.012
        _CrackWobble ("Crack Wobble (m)", Range(0, 0.02)) = 0.004
        _RevealSoftness ("Reveal Softness (m)", Range(0.01, 0.5)) = 0.12
        _DepthWidth ("Extra Width per Depth", Range(0, 3)) = 1.6
        _MaxCrackWidth ("Max Crack Width (m)", Range(0.005, 0.1)) = 0.05
        _ChipShadow ("Chipped Edge Shadow", Range(0, 1)) = 0.45
        _CellSize ("Cell Size (m)", Float) = 0.45
        _Jitter ("Seed Jitter", Range(0, 1)) = 0.85
        _PatternSeed ("Pattern Seed", Float) = 1234
        [Toggle] _Overlay ("Overlay On Passthrough", Float) = 0
        [HDR] _ShockColor ("Shockwave Color", Color) = (1, 0.93, 0.78, 1)
        _ShockWidth ("Shockwave Width (m)", Range(0.01, 0.3)) = 0.07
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
            // 商店传送门的门洞规则，见 Properties 里的说明
            Stencil
            {
                Ref [_DoorStencilRef]
                ReadMask [_DoorStencilReadMask]
                Comp [_DoorStencilComp]
            }
            // One Zero in both modes: the overlay must replace whatever is behind with its own
            // (mostly transparent) value so the real wall shows through.
            Blend One Zero
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            #define MAX_HITS 16

            // No UnityPerMaterial cbuffer: the hit array is a per-material value set with
            // Material.SetVectorArray, which the SRP Batcher would not upload.
            float4 _BaseColor;
            float4 _BaseMap_ST;
            float4 _CrackColor;
            float4 _CrackGlow;
            float _CrackWidth;
            float _CrackWobble;
            float _RevealSoftness;
            float _DepthWidth;
            float _MaxCrackWidth;
            float _ChipShadow;
            float _CellSize;
            float _Jitter;
            float _PatternSeed;
            float _Overlay;

            float4 _WallHits[MAX_HITS];
            float _WallHitCount;

            // Shockwave rings from something pounding on the far side: xy = wall-space point,
            // z = current radius, w = strength (1 -> 0).
            #define MAX_SHOCKS 4
            float4 _WallShocks[MAX_SHOCKS];
            float _WallShockCount;
            float4 _ShockColor;
            float _ShockWidth;

            float ShockRing(float2 p)
            {
                int count = (int)_WallShockCount;
                float ring = 0;
                for (int i = 0; i < MAX_SHOCKS; i++)
                {
                    if (i >= count) break;
                    float4 s = _WallShocks[i];
                    float d = abs(distance(p, s.xy) - s.z);
                    // Sharp bright front with a soft trail.
                    ring = max(ring, (1.0 - smoothstep(0.0, _ShockWidth, d)) * s.w);
                }
                return ring;
            }

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                float2 wallPos : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 wallPos : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                o.wallPos = v.wallPos;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                return o;
            }

            // PCG hash. BreakableWall.Pcg is the same function; keep them identical.
            uint Pcg(uint v)
            {
                uint state = v * 747796405u + 2891336453u;
                uint word = ((state >> ((state >> 28u) + 4u)) ^ state) * 277803737u;
                return (word >> 22u) ^ word;
            }

            // Seed position inside cell c, in cell units relative to the cell's corner.
            float2 SeedInCell(int2 c)
            {
                uint h = Pcg(asuint(c.x) + Pcg(asuint(c.y) + Pcg((uint)_PatternSeed)));
                float2 j = float2(h & 0xFFFFu, h >> 16) / 65535.0 - 0.5;
                return 0.5 + j * _Jitter;
            }

            // Distance (meters) from p to the nearest Voronoi edge of the grid seeds.
            float VoronoiEdgeDistance(float2 p)
            {
                float2 q = p / _CellSize;
                int2 n = (int2)floor(q);
                float2 f = q - n;

                float md = 8.0;
                int2 mg = 0;
                float2 mr = 0;
                for (int j = -1; j <= 1; j++)
                for (int i = -1; i <= 1; i++)
                {
                    int2 g = int2(i, j);
                    float2 r = g + SeedInCell(n + g) - f;
                    float d = dot(r, r);
                    if (d < md) { md = d; mr = r; mg = g; }
                }

                md = 8.0;
                for (int j2 = -2; j2 <= 2; j2++)
                for (int i2 = -2; i2 <= 2; i2++)
                {
                    int2 g = mg + int2(i2, j2);
                    float2 r = g + SeedInCell(n + g) - f;
                    float2 dr = r - mr;
                    if (dot(dr, dr) > 1e-6)
                        md = min(md, dot(0.5 * (mr + r), normalize(dr)));
                }
                return md * _CellSize;
            }

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1, 0));
                float c = Hash21(i + float2(0, 1));
                float d = Hash21(i + float2(1, 1));
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            // x = reveal (0 outside every hit radius, 1 well inside), y = crack width in meters,
            // z = local depth (hit depth weighted towards its center).
            float3 CrackReveal(float2 p)
            {
                int count = (int)_WallHitCount;
                float reveal = 0;
                float width = 0;
                float depth = 0;
                for (int i = 0; i < MAX_HITS; i++)
                {
                    if (i >= count) break;
                    float4 h = _WallHits[i];
                    float d = distance(p, h.xy);
                    float r = saturate((h.z - d) / _RevealSoftness);
                    if (r <= 0) continue;
                    float center = saturate(1.0 - d / max(h.z, 1e-3));
                    float localDepth = h.w * center;
                    float w = _CrackWidth * (0.35 + 0.65 * r) * (1.0 + _DepthWidth * localDepth);
                    reveal = max(reveal, r);
                    width = max(width, w);
                    depth = max(depth, localDepth * r);
                }
                return float3(reveal, min(width, _MaxCrackWidth), depth);
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                float crack = 0;
                float chip = 0;
                float3 rw = CrackReveal(i.wallPos);
                if (rw.x > 0)
                {
                    float edge = VoronoiEdgeDistance(i.wallPos);
                    edge += (ValueNoise(i.wallPos * 40.0) - 0.5) * 2.0 * _CrackWobble;
                    float halfWidth = 0.5 * rw.y;
                    float aa = max(fwidth(edge), 1e-4);
                    float fade = saturate(rw.x * 3.0);
                    crack = (1.0 - smoothstep(halfWidth - aa, halfWidth + aa, abs(edge))) * fade;
                    // Chipped, shadowed band on both sides of a deep crack; absent on fresh hairline cracks.
                    float band = halfWidth * (1.5 + 1.5 * rw.z);
                    chip = (1.0 - smoothstep(halfWidth, band, abs(edge))) * saturate(rw.z) * _ChipShadow * fade;
                }

                float shock = _WallShockCount > 0.5 ? ShockRing(i.wallPos) * 0.85 : 0.0;

                if (_Overlay > 0.5)
                {
                    // Premultiplied: crack color where cracked, black shadow for the chipped band,
                    // alpha 0 (passthrough) everywhere else. The shockwave ring goes on top.
                    half alpha = saturate(crack + chip * (1.0 - crack));
                    half3 rgb = _CrackColor.rgb * crack + _CrackGlow.rgb * crack;
                    rgb = rgb * (1.0 - shock) + _ShockColor.rgb * shock;
                    alpha = alpha + shock * (1.0 - alpha);
                    return half4(rgb, alpha);
                }

                half3 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb * _BaseColor.rgb;
                float3 n = normalize(i.normalWS);
                Light mainLight = GetMainLight();
                half3 lit = albedo * (mainLight.color * saturate(dot(n, mainLight.direction)) + SampleSH(n));
                half3 color = lit * (1.0 - chip);
                color = lerp(color, _CrackColor.rgb, crack) + _CrackGlow.rgb * crack;
                color = lerp(color, _ShockColor.rgb, shock);
                // Alpha 1: an opaque wall fully covers the passthrough behind it.
                return half4(color, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            // 商店传送门的门洞规则，见 Properties 里的说明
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
