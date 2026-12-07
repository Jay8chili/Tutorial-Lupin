// Frosted glass UI shader for world-space Canvas panels.
// No GrabPass / _CameraOpaqueTexture dependency: avoids the cost and the
// OpenGL ES + single-pass-instanced VR pitfalls of screen-space blur.
// Frost is faked with object-space procedural noise (identical per eye,
// so it is stereo-stable) plus a tintable vertical gradient, edge glow
// and diagonal sheen.
Shader "UI/FrostedGlass"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)

        [Header(Gradient)]
        _ColorTop ("Top Color", Color) = (0.85, 0.9, 1.0, 0.35)
        _ColorBottom ("Bottom Color", Color) = (0.6, 0.65, 0.85, 0.35)
        _Opacity ("Overall Opacity", Range(0,1)) = 1.0

        [Header(Frost)]
        _FrostAmount ("Frost Amount", Range(0,1)) = 0.5
        _NoiseScale ("Frost Noise Scale", Range(1,200)) = 60
        _Brightness ("Frost Brightness", Range(0,2)) = 1.0

        [Header(Edge Glow)]
        _EdgeGlowColor ("Edge Glow Color", Color) = (1,1,1,0.6)
        _EdgeGlowWidth ("Edge Glow Width", Range(0.001,0.5)) = 0.08
        _EdgeGlowIntensity ("Edge Glow Intensity", Range(0,4)) = 1.5

        [Header(Sheen)]
        _SheenColor ("Sheen Color", Color) = (1,1,1,0.25)
        _SheenWidth ("Sheen Width", Range(0.01,1)) = 0.18
        _SheenPosition ("Sheen Position", Range(-0.5,1.5)) = 0.75
        _SheenIntensity ("Sheen Intensity", Range(0,4)) = 1.0

        [Header(UI Masking)]
        _StencilComp ("Stencil Comparison", Float) = 8
        _Stencil ("Stencil ID", Float) = 0
        _StencilOp ("Stencil Operation", Float) = 0
        _StencilWriteMask ("Stencil Write Mask", Float) = 255
        _StencilReadMask ("Stencil Read Mask", Float) = 255
        _ColorMask ("Color Mask", Float) = 15
        [Toggle(UNITY_UI_ALPHACLIP)] _UseUIAlphaClip ("Use Alpha Clip", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "RenderType" = "Transparent"
            "PreviewType" = "Plane"
            "CanUseSpriteAtlas" = "True"
        }

        Stencil
        {
            Ref [_Stencil]
            Comp [_StencilComp]
            Pass [_StencilOp]
            ReadMask [_StencilReadMask]
            WriteMask [_StencilWriteMask]
        }

        Cull Off
        Lighting Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        ColorMask [_ColorMask]

        Pass
        {
            Name "Default"
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 2.0
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ UNITY_UI_CLIP_RECT
            #pragma multi_compile_local _ UNITY_UI_ALPHACLIP

            #include "UnityCG.cginc"
            #include "UnityUI.cginc"

            struct appdata_t
            {
                float4 vertex   : POSITION;
                float4 color    : COLOR;
                float2 texcoord : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 vertex   : SV_POSITION;
                fixed4 color    : COLOR;
                float2 texcoord : TEXCOORD0;
                float4 worldPosition : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Color;
            float4 _ClipRect;

            fixed4 _ColorTop;
            fixed4 _ColorBottom;
            float _Opacity;

            float _FrostAmount;
            float _NoiseScale;
            float _Brightness;

            fixed4 _EdgeGlowColor;
            float _EdgeGlowWidth;
            float _EdgeGlowIntensity;

            fixed4 _SheenColor;
            float _SheenWidth;
            float _SheenPosition;
            float _SheenIntensity;

            // Cheap object-space hash noise. Same result per eye (depends only on
            // local UV, not screen position), so there is no stereo flicker.
            float hash21(float2 p)
            {
                p = frac(p * float2(123.34, 345.45));
                p += dot(p, p + 34.345);
                return frac(p.x * p.y);
            }

            float valueNoise(float2 uv)
            {
                float2 i = floor(uv);
                float2 f = frac(uv);
                float a = hash21(i);
                float b = hash21(i + float2(1,0));
                float c = hash21(i + float2(0,1));
                float d = hash21(i + float2(1,1));
                float2 u = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            float frostNoise(float2 uv, float scale)
            {
                float n = valueNoise(uv * scale) * 0.6
                        + valueNoise(uv * scale * 2.13) * 0.3
                        + valueNoise(uv * scale * 4.7) * 0.1;
                return n;
            }

            v2f vert(appdata_t v)
            {
                v2f OUT;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                UNITY_TRANSFER_INSTANCE_ID(v, OUT);

                OUT.worldPosition = v.vertex;
                OUT.vertex = UnityObjectToClipPos(OUT.worldPosition);

                OUT.texcoord = TRANSFORM_TEX(v.texcoord, _MainTex);
                OUT.color = v.color * _Color;
                return OUT;
            }

            fixed4 frag(v2f IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);

                float2 uv = IN.texcoord;

                // Vertical gradient tint.
                fixed4 gradient = lerp(_ColorBottom, _ColorTop, uv.y);

                // Procedural frost noise, blended by _FrostAmount.
                float n = frostNoise(uv, _NoiseScale);
                fixed3 frostColor = gradient.rgb * (1.0 + (n - 0.5) * 0.6) * _Brightness;
                fixed3 baseColor = lerp(gradient.rgb, frostColor, _FrostAmount);

                // Edge glow: brighten near the rect border (feathered).
                float edgeDist = min(min(uv.x, 1 - uv.x), min(uv.y, 1 - uv.y));
                float edge = 1 - smoothstep(0, _EdgeGlowWidth, edgeDist);
                baseColor += _EdgeGlowColor.rgb * edge * _EdgeGlowIntensity * _EdgeGlowColor.a;

                // Diagonal sheen band.
                float diag = (uv.x + uv.y) * 0.5;
                float sheen = 1 - smoothstep(0, _SheenWidth, abs(diag - _SheenPosition));
                baseColor += _SheenColor.rgb * sheen * _SheenIntensity * _SheenColor.a;

                float alpha = gradient.a * _Opacity;
                alpha = saturate(alpha + edge * _EdgeGlowColor.a * 0.3 + sheen * _SheenColor.a * 0.2);

                fixed4 tex = tex2D(_MainTex, uv);
                fixed4 color = fixed4(baseColor, alpha) * IN.color * tex.a;

                #ifdef UNITY_UI_CLIP_RECT
                color.a *= UnityGet2DClipping(IN.worldPosition.xy, _ClipRect);
                #endif

                #ifdef UNITY_UI_ALPHACLIP
                clip(color.a - 0.001);
                #endif

                return color;
            }
            ENDCG
        }
    }
}
