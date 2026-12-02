// ============================================================================
// Shader: Harvest/NightSky
// Técnica: Skybox procedural nocturno para RenderSettings.skybox.
//   - Degradado atmosférico del horizonte (azul profundo) al cenit (casi negro)
//     y hemisferio inferior oscuro.
//   - Campo estelar procedural de doble escala usando hash 3D sobre celdas
//     cuantizadas de la dirección de vista, con parpadeo individual animado
//     por _Time.y y ligera temperatura de color por estrella.
//   - Luna procedural (disco suave + halo atmosférico exponencial) en _MoonDir.
//   - Propiedad _Blend (0..1) que controla la transición crepuscular mezclando
//     un resplandor cálido de atardecer en el horizonte y atenuando las estrellas.
// Compatible con URP 17 y SRP Batcher.
// ============================================================================
Shader "Harvest/NightSky"
{
    Properties
    {
        _ZenithColor ("Color en el cenit", Color) = (0.012, 0.018, 0.045, 1.0)
        _HorizonColor ("Color en el horizonte", Color) = (0.045, 0.075, 0.145, 1.0)
        _GroundColor ("Color bajo el horizonte", Color) = (0.015, 0.020, 0.032, 1.0)
        _DuskColor ("Color de atardecer (horizonte)", Color) = (0.78, 0.34, 0.18, 1.0)
        _DuskZenithColor ("Color de atardecer (cenit)", Color) = (0.12, 0.22, 0.42, 1.0)
        _Blend ("Mezcla crepúsculo (0=noche, 1=atardecer)", Range(0.0, 1.0)) = 0.0

        _MoonDir ("Dirección de la luna", Vector) = (-0.42, 0.56, 0.71, 0.0)
        [HDR] _MoonColor ("Color de la luna", Color) = (1.35, 1.42, 1.65, 1.0)
        _MoonSize ("Radio angular de la luna", Range(0.005, 0.12)) = 0.032
        _MoonHalo ("Intensidad del halo lunar", Range(0.0, 1.5)) = 0.42

        _StarDensity ("Densidad de estrellas", Float) = 190.0
        _StarIntensity ("Brillo de estrellas", Range(0.0, 3.0)) = 1.35
        _TwinkleSpeed ("Velocidad de parpadeo", Float) = 2.2
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Background"
            "RenderType" = "Background"
            "PreviewType" = "Skybox"
        }

        Pass
        {
            Name "NightSkyPass"
            Cull Off
            ZWrite Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4  _ZenithColor;
                half4  _HorizonColor;
                half4  _GroundColor;
                half4  _DuskColor;
                half4  _DuskZenithColor;
                half   _Blend;
                float4 _MoonDir;
                half4  _MoonColor;
                float  _MoonSize;
                half   _MoonHalo;
                float  _StarDensity;
                half   _StarIntensity;
                float  _TwinkleSpeed;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 viewDir    : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float3 Hash33(float3 p)
            {
                p = frac(p * float3(0.1031, 0.1030, 0.0973));
                p += dot(p, p.yxz + 33.33);
                return frac((p.xxy + p.yxx) * p.zyx);
            }

            // Evalúa una capa de estrellas en una grilla 3D proyectada sobre la esfera unitaria.
            half3 StarLayer(float3 dir, float scale, float threshold)
            {
                float3 scaled = dir * scale;
                float3 cell = floor(scaled);
                float3 local = frac(scaled) - 0.5;

                float3 rnd = Hash33(cell);
                if (rnd.x < threshold)
                    return half3(0.0, 0.0, 0.0);

                // Posición desplazada dentro de la celda para romper la regularidad de la grilla.
                float3 starOffset = (rnd - 0.5) * 0.65;
                float dist = length(local - starOffset);

                float radius = lerp(0.06, 0.16, rnd.y);
                half core = (half)smoothstep(radius, 0.0, dist);
                core *= core;

                // Parpadeo individual con fase aleatoria.
                half twinkle = 0.62h + 0.38h * (half)sin(_Time.y * (_TwinkleSpeed * (0.7 + rnd.z * 0.9)) + rnd.x * 62.8318);

                // Variación leve de temperatura (azul frío a blanco cálido).
                half3 tint = lerp(half3(0.75h, 0.86h, 1.0h), half3(1.0h, 0.93h, 0.80h), (half)rnd.z);
                return tint * (core * twinkle * (0.45h + 0.55h * (half)rnd.y));
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.viewDir = input.positionOS.xyz;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float3 dir = normalize(input.viewDir);
                half y = (half)dir.y;
                half dusk = saturate(_Blend);

                // Degradado atmosférico cielo nocturno + mezcla con crepúsculo (_Blend).
                half skyT = pow(saturate(y), 0.48h);
                half3 zenithCol = lerp(_ZenithColor.rgb, _DuskZenithColor.rgb, dusk);
                half3 horizonCol = lerp(_HorizonColor.rgb, _DuskColor.rgb, dusk);
                half3 sky = lerp(horizonCol, zenithCol, skyT);

                // Banda cálida del atardecer concentrada cerca del horizonte cuando _Blend > 0.
                half horizonGlow = exp(-abs(y) * 7.5h) * dusk;
                sky += _DuskColor.rgb * (horizonGlow * 0.55h);

                // Hemisferio bajo el horizonte.
                half groundMask = smoothstep(0.02h, -0.14h, y);
                sky = lerp(sky, _GroundColor.rgb, groundMask);

                // Estrellas: visibles sobre el horizonte y atenuadas en el crepúsculo.
                half horizonFade = smoothstep(0.02h, 0.22h, y);
                half starVisibility = horizonFade * (1.0h - dusk * 0.85h) * _StarIntensity;
                if (starVisibility > 0.001h)
                {
                    half3 stars = StarLayer(dir, _StarDensity, 0.965)
                                + StarLayer(dir, _StarDensity * 0.55, 0.985) * 1.45h;
                    sky += stars * starVisibility;
                }

                // Luna procedural (disco suave + halo atmosférico).
                float3 moonDir = normalize(_MoonDir.xyz);
                float cosAngle = dot(dir, moonDir);
                float angle = acos(clamp(cosAngle, -1.0, 1.0));
                half moonDisc = (half)smoothstep(_MoonSize * 1.18, _MoonSize * 0.82, angle);
                half moonHalo = (half)(exp(-angle * 7.5) * 0.65 + exp(-angle * 2.4) * 0.22) * _MoonHalo;
                half moonMask = smoothstep(-0.04h, 0.08h, y);
                half3 moonContrib = _MoonColor.rgb * (moonDisc + moonHalo) * moonMask * (1.0h - dusk * 0.55h);

                sky += moonContrib;
                return half4(sky, 1.0h);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
