// ============================================================================
// Shader: Harvest/HoloRing
// Técnica: Anillo holográfico marcador de agente sobre el suelo.
//   - Unlit transparente con color HDR para integrarse con Bloom en URP.
//   - Perfil radial analítico en espacio UV con ancho configurable (_Width),
//     combinado con un término Fresnel suave para dar relieve en ángulos rasantes.
//   - Pulso periódico con _Time.y y destello de evento controlado por _Pulse (0..1)
//     que intensifica el brillo y emite una onda expansiva secundaria.
// Compatible con URP 17 y SRP Batcher.
// ============================================================================
Shader "Harvest/HoloRing"
{
    Properties
    {
        [HDR] _Color ("Color HDR", Color) = (0.25, 1.35, 0.95, 1.0)
        _Width ("Ancho del anillo", Range(0.01, 0.45)) = 0.10
        _Radius ("Radio del anillo (UV)", Range(0.10, 0.49)) = 0.42
        _Pulse ("Destello de evento (0-1)", Range(0.0, 1.0)) = 0.0
        _PulseSpeed ("Velocidad de pulso", Float) = 2.6
        _FillAlpha ("Opacidad del relleno interior", Range(0.0, 0.5)) = 0.06
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "HoloRingForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Width;
                half _Radius;
                half _Pulse;
                float _PulseSpeed;
                half _FillAlpha;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                half3  normalWS   : TEXCOORD2;
                float  fogFactor  : TEXCOORD3;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = posInputs.positionCS;
                output.positionWS = posInputs.positionWS;
                output.normalWS = (half3)TransformObjectToWorldNormal(input.normalOS);
                output.uv = input.uv;
                output.fogFactor = ComputeFogFactor(posInputs.positionCS.z);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float2 centered = input.uv - 0.5;
                half dist = (half)length(centered);
                if (dist > 0.5h)
                    discard;

                half eventPulse = saturate(_Pulse);

                // Respiración suave con el tiempo + expansión sutil durante eventos.
                half breathe = 0.5h + 0.5h * (half)sin(_Time.y * _PulseSpeed);
                half radius = _Radius + (breathe - 0.5h) * 0.014h + eventPulse * 0.025h;
                half halfW = max(_Width * 0.5h, 0.005h);

                // Perfil radial del anillo principal con borde nítido pero anti-aliased.
                half ringDist = abs(dist - radius);
                half feather = max(halfW * 0.35h, 0.012h);
                half ring = 1.0h - smoothstep(halfW - feather, halfW + feather, ringDist);

                // Onda expansiva secundaria cuando _Pulse > 0.
                half waveRadius = lerp(0.12h, 0.49h, 1.0h - eventPulse);
                half wave = (1.0h - smoothstep(0.0h, 0.055h, abs(dist - waveRadius))) * eventPulse;

                // Relleno interior sutil con degradado radial hacia el borde (estilo fresnel plano).
                half innerMask = 1.0h - smoothstep(radius - halfW, radius, dist);
                half radialRim = pow(saturate(dist / max(radius, 0.01h)), 2.2h);
                half innerFill = innerMask * (_FillAlpha + eventPulse * 0.14h) * (0.35h + 0.65h * radialRim);

                // Término Fresnel en espacio mundo para realzar el borde en ángulos oblicuos.
                half3 viewDirWS = (half3)GetWorldSpaceNormalizeViewDir(input.positionWS);
                half ndv = abs(dot(normalize(input.normalWS), viewDirWS));
                half fresnel = pow(saturate(1.0h - ndv), 2.0h);

                half intensity = saturate(ring + wave * 0.9h + innerFill);
                half hdrBoost = 1.0h + breathe * 0.25h + fresnel * 0.45h + eventPulse * 1.4h;

                half3 color = _Color.rgb * hdrBoost;
                color = MixFog(color, (half)input.fogFactor);
                half alpha = saturate(intensity * _Color.a * (0.85h + 0.15h * breathe + eventPulse * 0.35h));

                return half4(color, alpha);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
