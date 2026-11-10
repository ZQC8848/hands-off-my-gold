// 炸药手的投掷预警线：半透明、两头渐隐、边缘柔和，上面有一段段朝落点流动的亮斑。
// 透明度来自 LineRenderer 的顶点色（沿线的渐变）× 横向的柔边 × 流动的亮斑。
// 颜色和透明通道分开混合（Blend ..., One OneMinusSrcAlpha）：透视 MR 里画面的透明通道决定虚拟内容盖住现实多少，
// 普通的半透明混合会把这个通道写小，线的位置就透出一个洞。
Shader "CoinHeist/WarningLine"
{
    Properties
    {
        _Color ("Color", Color) = (1, 0.12, 0.1, 1)
        _Dashes ("亮斑个数", Float) = 7
        _Speed ("流动速度（每秒几个亮斑）", Float) = 2.2
        _Floor ("亮斑之间的最低亮度", Range(0, 1)) = 0.5
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
        ZWrite Off
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            fixed4 _Color;
            float _Dashes, _Speed, _Floor;

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                // 横向：中间实、两边虚
                float across = 1.0 - abs(i.uv.y * 2.0 - 1.0);
                float edge = smoothstep(0.0, 0.45, across);
                // 沿线：亮斑朝终点（uv.x = 1）流动
                float phase = frac(i.uv.x * _Dashes - _Time.y * _Speed);
                float dash = smoothstep(0.0, 0.35, phase) * (1.0 - smoothstep(0.55, 1.0, phase));
                float a = i.color.a * edge * lerp(_Floor, 1.0, dash);
                fixed3 rgb = _Color.rgb * i.color.rgb + dash * across * 0.25;   // 亮斑中间略微发白
                return fixed4(rgb, saturate(a) * _Color.a);
            }
            ENDCG
        }
    }
}
