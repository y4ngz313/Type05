// Type-05 scanning volumetric beam and internal laser rays shader for Lethal Company's HDRP.
//
// Uses the render-proven SRPDefaultUnlit forward transparent pass (same path as FlyingTV_ParticleUnlit.shader
// and BB_DustUnlit.shader), additive blending (SrcAlpha / One), ZWrite Off, Cull Off.
//
// Mesh convention (unit pyramid along +Z from z = 0..1):
//   uv.x : 0..1 across each face/ray ribbon (0.5 = centre line, 0 and 1 = edges)
//   uv.y : 0 at scanner aperture -> 1 at beam end
//   color.r : 0 = outer volumetric frustum shell, 1 = internal crisp laser/lidar ray sheet
//   color.g : per-sheet phase offset (0..1) so internal ray sheets sweep out of phase
//   color.a : authored base alpha weight
Shader "Y4NGZ/Type05/ScanBeam"
{
    Properties
    {
        [HDR] _Color ("Beam Color", Color) = (1.0, 0.0, 0.36, 1.0)
        _AlphaScale ("Alpha Scale", Range(0, 3)) = 1.0
        _CoreBoost ("Source Core Boost", Range(0.5, 6)) = 2.4
        _AxialFalloff ("Axial Falloff Power", Range(0.4, 4)) = 1.45
        _EdgePower ("Fresnel Edge Power", Range(0.5, 4)) = 1.65
        _RayStrength ("Ray Streak Strength", Range(0, 3)) = 1.35
        _SweepSpeed ("Scan Sweep Speed", Range(0, 8)) = 2.2
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "HDRenderPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
            "PreviewType" = "Plane"
        }

        Pass
        {
            Name "Type05ScanBeam"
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
            float _AlphaScale;
            float _CoreBoost;
            float _AxialFalloff;
            float _EdgePower;
            float _RayStrength;
            float _SweepSpeed;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 color  : COLOR;
                float2 uv     : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos       : SV_POSITION;
                float4 color     : COLOR;
                float2 uv        : TEXCOORD0;
                float3 worldPos  : TEXCOORD1;
                float3 worldNorm : TEXCOORD2;
            };

            v2f Vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                o.uv = v.uv;
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.worldNorm = UnityObjectToWorldNormal(v.normal);
                return o;
            }

            float4 Frag(v2f i) : SV_Target
            {
                float u = i.uv.x;
                float v = saturate(i.uv.y);
                float isRay = i.color.r;
                float phase = i.color.g * 6.2831853;

                float3 viewVec = _WorldSpaceCameraPos - i.worldPos;
                float camDist = length(viewVec);
                float3 viewDir = viewVec / max(camDist, 1e-4);
                float ndotv = abs(dot(normalize(i.worldNorm), viewDir));

                // Soft fade right off the scanner aperture and smooth attenuation along the beam length.
                float nearOrigin = smoothstep(0.0, 0.035, v);
                float axial = pow(saturate(1.0 - v), _AxialFalloff);
                float throat = 1.0 + _CoreBoost * exp(-v * 7.5);

                // Soft edge fade across each face/ribbon so no hard polygon silhouette shows.
                float edgeMask = sin(saturate(u) * 3.14159265);
                float softEdge = pow(saturate(edgeMask), lerp(1.15, 1.85, isRay));

                // View-angle Fresnel softening: stronger on outer pyramid shell, gentler on internal ray sheets.
                float fresnel = pow(saturate(ndotv), lerp(_EdgePower, 0.45, isRay));

                // Radial laser shafts radiating straight out from the aperture.
                float t = _Time.y;
                float rayA = 0.5 + 0.5 * sin(u * 31.4159 + phase + sin(t * 1.1 + phase) * 0.6);
                float rayB = 0.5 + 0.5 * sin(u * 56.5487 - phase * 1.7 + t * 0.4);
                float shafts = pow(saturate(rayA * 0.65 + rayB * 0.35), 2.4);

                // Sweeping lidar scan band moving smoothly along/across the beam.
                float sweepPos = 0.5 + 0.42 * sin(t * _SweepSpeed + phase);
                float sweepBand = exp(-pow((u - sweepPos) * 7.5, 2.0));

                // Fine axial scan pulse travelling outward from the emitter.
                float pulse = 0.85 + 0.15 * sin(v * 24.0 - t * 9.0 + phase);

                // Outer shell gives cohesive volumetric body; internal sheets carve crisp laser rays through air.
                float shellDensity = (0.28 + 0.38 * shafts + 0.25 * sweepBand) * softEdge * fresnel;
                float rayDensity = (0.16 + _RayStrength * (0.65 * shafts + 0.55 * sweepBand)) * softEdge * fresnel;
                float density = lerp(shellDensity, rayDensity, isRay);

                // Avoid harsh near-plane clipping if a player steps straight into the beam.
                float camFade = smoothstep(0.12, 0.45, camDist);

                float alpha = saturate(density * nearOrigin * axial * camFade * i.color.a * _AlphaScale);

                // Slight white-hot tint right at the scanner throat and brightest laser cores.
                float hot = saturate(exp(-v * 10.0) * 0.55 + isRay * sweepBand * 0.25);
                float3 rgb = lerp(_Color.rgb, float3(1.0, 0.92, 0.95) * max(_Color.r, max(_Color.g, _Color.b)), hot) * throat * pulse;

                return float4(rgb, alpha);
            }
            ENDCG
        }
    }

    Fallback Off
}
