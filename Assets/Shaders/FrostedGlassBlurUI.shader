// Real background-blur UI shader. Unlike FrostedGlassUI.shader (procedural noise,
// no scene sampling), this one actually blurs whatever renders behind the UI
// element via _CameraOpaqueTexture, so it needs "Opaque Texture" enabled on the
// active URP asset. Everything except the blur mechanism (gradient tint, edge
// glow, sheen, UI masking/clip-rect, instancing/stereo setup) matches
// FrostedGlassUI.shader.
Shader "UI/FrostedGlassBlur"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)

        [Header(Gradient)]
        _ColorTop ("Top Color", Color) = (0.85, 0.9, 1.0, 0.35)
        _ColorBottom ("Bottom Color", Color) = (0.6, 0.65, 0.85, 0.35)
        _Opacity ("Overall Opacity", Range(0,1)) = 1.0

        [Header(Blur)]
        _BlurAmount ("Blur Amount", Range(0,1)) = 0.5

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
            #pragma target 3.0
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
                float4 screenPos : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            float4 _MainTex_ST;
            fixed4 _Color;
            float4 _ClipRect;

            // Bound globally by URP when "Opaque Texture" is enabled on the active
            // URP asset. Required for this shader to see anything other than black.
            sampler2D _CameraOpaqueTexture;
            float4 _CameraOpaqueTexture_TexelSize;
            float4 _CameraOpaqueTexture_ST;

            fixed4 _ColorTop;
            fixed4 _ColorBottom;
            float _Opacity;

            float _BlurAmount;

            fixed4 _EdgeGlowColor;
            float _EdgeGlowWidth;
            float _EdgeGlowIntensity;

            fixed4 _SheenColor;
            float _SheenWidth;
            float _SheenPosition;
            float _SheenIntensity;

            // Max blur radius in texels at _BlurAmount = 1. Not exposed as a
            // property on purpose (the shader only has the one slider requested).
            #define MAX_BLUR_PIXELS 24.0
            #define BLUR_SAMPLES 12

            // Vogel disk: a cheap, even-coverage circular sample pattern (golden-angle
            // spiral), good for a one-pass approximate Gaussian-ish blur.
            float2 VogelDiskSample(int i, int count)
            {
                const float GoldenAngle = 2.39996323;
                float r = sqrt((i + 0.5) / count);
                float theta = i * GoldenAngle;
                float s, c;
                sincos(theta, s, c);
                return float2(r * c, r * s);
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
                OUT.screenPos = ComputeScreenPos(OUT.vertex);

                OUT.texcoord = TRANSFORM_TEX(v.texcoord, _MainTex);
                OUT.color = v.color * _Color;
                return OUT;
            }

            fixed4 frag(v2f IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);

                float2 uv = IN.texcoord;

                // Screen UV of this pixel, stereo-adjusted so each eye samples its
                // own half/slice of the opaque texture rather than the other eye's.
                float2 screenUV = IN.screenPos.xy / IN.screenPos.w;
                screenUV = UnityStereoScreenSpaceUVAdjust(screenUV, _CameraOpaqueTexture_ST);

                // Real blur of whatever is behind this UI element.
                float radiusTexels = _BlurAmount * MAX_BLUR_PIXELS;
                float2 texel = _CameraOpaqueTexture_TexelSize.xy;
                float3 bg = tex2D(_CameraOpaqueTexture, screenUV).rgb; // center tap
                float totalWeight = 1.0;
                [unroll]
                for (int i = 0; i < BLUR_SAMPLES; i++)
                {
                    float2 offset = VogelDiskSample(i, BLUR_SAMPLES) * radiusTexels * texel;
                    bg += tex2D(_CameraOpaqueTexture, screenUV + offset).rgb;
                    totalWeight += 1.0;
                }
                bg /= totalWeight;

                // Vertical gradient tint, overlaid on the blurred background.
                fixed4 gradient = lerp(_ColorBottom, _ColorTop, uv.y);
                fixed3 baseColor = lerp(bg, gradient.rgb, gradient.a);

                // Edge glow: brighten near the rect border (feathered).
                float edgeDist = min(min(uv.x, 1 - uv.x), min(uv.y, 1 - uv.y));
                float edge = 1 - smoothstep(0, _EdgeGlowWidth, edgeDist);
                baseColor += _EdgeGlowColor.rgb * edge * _EdgeGlowIntensity * _EdgeGlowColor.a;

                // Diagonal sheen band.
                float diag = (uv.x + uv.y) * 0.5;
                float sheen = 1 - smoothstep(0, _SheenWidth, abs(diag - _SheenPosition));
                baseColor += _SheenColor.rgb * sheen * _SheenIntensity * _SheenColor.a;

                float alpha = _Opacity;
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
