// Type-05 scanner lens flare / light-source origin glow shader for Lethal Company's HDRP.
//
// Additive billboard seated at the scanner emitter aperture so the scanning beam visibly originates
// from a bright optical source with a hot core, soft radial bloom halo and subtle anamorphic streak.
Shader "Y4NGZ/Type05/ScanFlare"
{
    Properties
    {
        [HDR] _Color ("Flare Color", Color) = (1.0, 0.0, 0.36, 1.0)
        _Intensity ("Intensity", Range(0, 6)) = 2.2
        _StreakStrength ("Anamorphic Streak", Range(0, 2)) = 0.85
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "HDRenderPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent+1"
            "IgnoreProjector" = "True"
            "PreviewType" = "Plane"
        }

        Pass
        {
            Name "Type05ScanFlare"
            Tags { "LightMode" = "SRPDefaultUnlit" }

            Blend SrcAlpha One
            ZWrite Off
            ZTest LEqual
            Cull Off

            CGPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0

            #include "UnityCG.cginc"

            float4 _Color;
            float _Intensity;
            float _StreakStrength;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv     : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv  : TEXCOORD0;
            };

            v2f Vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            float4 Frag(v2f i) : SV_Target
            {
                float2 p = i.uv * 2.0 - 1.0;
                float r = length(p);

                // Subtle shimmer so the optical emitter feels alive.
                float flicker = 0.92 + 0.08 * sin(_Time.y * 19.0);

                // Tight white-hot emitter core + broad colored halo.
                float core = exp(-r * r * 36.0);
                float halo = pow(saturate(1.0 - r), 2.6) * 0.72;

                // Horizontal anamorphic optical streak + faint vertical cross diffraction.
                float hStreak = exp(-abs(p.y) * 26.0) * exp(-abs(p.x) * 3.0) * _StreakStrength;
                float vStreak = exp(-abs(p.x) * 32.0) * exp(-abs(p.y) * 5.0) * (_StreakStrength * 0.35);

                // Ensure edges of the quad strictly reach zero.
                float quadMask = smoothstep(1.0, 0.72, max(abs(p.x), abs(p.y)));
                float shape = (core + halo + hStreak + vStreak) * quadMask * flicker;

                float3 hotCore = float3(1.0, 0.95, 0.97) * (core * 1.4);
                float3 rgb = (_Color.rgb * shape + hotCore) * _Intensity;
                float alpha = saturate(shape);

                return float4(rgb, alpha);
            }
            ENDCG
        }
    }

    Fallback Off
}
