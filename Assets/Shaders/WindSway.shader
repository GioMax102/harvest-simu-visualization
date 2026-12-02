// ============================================================================
// Shader: Harvest/WindSway
// Técnica: Iluminación Lit simplificada para vegetación (maíz, pasto, follaje)
//          con deformación de vértices por viento en GPU.
//   - Desplaza los vértices en dirección _WindDir ponderando cuadráticamente
//     por la altura local (positionOS.y / _SwayHeight), de modo que la base
//     permanece fija al suelo y la copa se flexiona de forma natural.
//   - Usa ruido espacial en coordenadas de mundo (posición del objeto + vértice)
//     para desfasar el movimiento entre plantas adyacentes.
//   - Soporta GPU Instancing (#pragma multi_compile_instancing), SRP Batcher,
//     sombras en tiempo real (UniversalForward + ShadowCaster desplazado),
//     DepthOnly y recorte alfa opcional (_ALPHATEST_ON).
// Compatible con URP 17.
// ============================================================================
Shader "Harvest/WindSway"
{
    Properties
    {
        [MainTexture] _BaseMap ("Mapa Base", 2D) = "white" {}
        [MainColor]   _BaseColor ("Color Base", Color) = (1.0, 1.0, 1.0, 1.0)
        _Cutoff ("Umbral Alpha Clip", Range(0.0, 1.0)) = 0.5
        [Toggle(_ALPHATEST_ON)] _AlphaClip ("Activar Alpha Clip", Float) = 0.0

        _WindStrength ("Fuerza del viento", Range(0.0, 2.0)) = 0.22
        _WindSpeed ("Velocidad del viento", Float) = 1.8
        _WindDir ("Dirección del viento (XZ)", Vector) = (1.0, 0.0, 0.35, 0.0)
        _SwayHeight ("Altura de referencia", Float) = 2.2
        _NoiseScale ("Escala espacial de fase", Float) = 0.18
        _Smoothness ("Suavidad especular", Range(0.0, 1.0)) = 0.15
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 0.0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
        }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4  _BaseColor;
            half   _Cutoff;
            float  _WindStrength;
            float  _WindSpeed;
            float4 _WindDir;
            float  _SwayHeight;
            float  _NoiseScale;
            half   _Smoothness;
        CBUFFER_END

        // Hash suave 2D para variación de ráfagas en espacio mundo.
        float WindHash(float2 p)
        {
            p = frac(p * float2(127.1, 311.7));
            p += dot(p, p + 34.5);
            return frac(p.x * p.y);
        }

        float WindNoise(float2 p)
        {
            float2 i = floor(p);
            float2 f = frac(p);
            float2 u = f * f * (3.0 - 2.0 * f);
            float a = WindHash(i);
            float b = WindHash(i + float2(1.0, 0.0));
            float c = WindHash(i + float2(0.0, 1.0));
            float d = WindHash(i + float2(1.0, 1.0));
            return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
        }

        // Calcula la posición en espacio mundo con desplazamiento por viento.
        // Se reutiliza idénticamente en Forward, ShadowCaster y DepthOnly.
        float3 ApplyWindWorldPosition(float3 positionOS)
        {
            float3 positionWS = TransformObjectToWorld(positionOS);
            float3 pivotWS = TransformObjectToWorld(float3(0.0, 0.0, 0.0));

            // Factor de altura en espacio local: 0 en la raíz, 1 en la cima.
            float h = saturate(positionOS.y / max(_SwayHeight, 0.001));
            float bend = h * h;

            float2 dirXZ = _WindDir.xz;
            float dirLen = length(dirXZ);
            dirXZ = dirLen > 1e-4 ? (dirXZ / dirLen) : float2(1.0, 0.0);
            float2 perpXZ = float2(-dirXZ.y, dirXZ.x);

            // Ráfaga principal + agitación secundaria desfasada por posición en mundo.
            float t = _Time.y * _WindSpeed;
            float2 samplePos = pivotWS.xz * _NoiseScale - dirXZ * (t * 0.35);
            float gust = WindNoise(samplePos) * 2.0 - 0.6;
            float phase = dot(pivotWS.xz, float2(0.73, 1.19)) + dot(positionWS.xz, float2(0.25, 0.17));

            float primary = sin(t + phase) * 0.65 + gust * 0.55;
            float flutter = sin(t * 2.4 + phase * 1.9 + positionOS.y * 2.0) * 0.18;

            float2 offsetXZ = dirXZ * (primary * _WindStrength * bend)
                            + perpXZ * (flutter * _WindStrength * bend);

            positionWS.xz += offsetXZ;
            // Ligero descenso vertical para aproximar conservación de longitud del tallo.
            positionWS.y -= dot(offsetXZ, offsetXZ) * 0.25;
            return positionWS;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Cull [_Cull]
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag

            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS  : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float3 positionWS  : TEXCOORD1;
                half3  normalWS    : TEXCOORD2;
                half3  vertexSH    : TEXCOORD3;
                float  fogFactor   : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 positionWS = ApplyWindWorldPosition(input.positionOS.xyz);
                output.positionWS = positionWS;
                output.positionCS = TransformWorldToHClip(positionWS);
                output.normalWS = (half3)TransformObjectToWorldNormal(input.normalOS);
                output.vertexSH = SampleSHVertex(output.normalWS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half3 EvaluateSimpleLight(Light light, half3 normalWS, half3 viewDirWS, half3 albedo)
            {
                // Iluminación difusa envuelta (wrap Lambert) para traslucidez sutil de hojas.
                half ndl = saturate((dot(normalWS, light.direction) + 0.25h) / 1.25h);
                half atten = (half)(light.distanceAttenuation * light.shadowAttenuation);
                half3 radiance = light.color * atten;

                half3 halfVec = SafeNormalize(light.direction + viewDirWS);
                half specPow = lerp(8.0h, 48.0h, _Smoothness);
                half spec = pow(saturate(dot(normalWS, halfVec)), specPow) * _Smoothness * 0.25h;

                return (albedo * ndl + spec) * radiance;
            }

            half4 Frag(Varyings input, FRONT_FACE_TYPE isFrontFace : FRONT_FACE_SEMANTIC) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                half4 texColor = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                half4 baseCol = texColor * _BaseColor;

                #if defined(_ALPHATEST_ON)
                    clip(baseCol.a - _Cutoff);
                #endif

                half3 normalWS = normalize(input.normalWS);
                normalWS = IS_FRONT_VFACE(isFrontFace, normalWS, -normalWS);
                half3 viewDirWS = (half3)GetWorldSpaceNormalizeViewDir(input.positionWS);

                // Luz principal con sombras en tiempo real.
                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                half3 lighting = SampleSHPixel(input.vertexSH, normalWS) * baseCol.rgb;
                lighting += EvaluateSimpleLight(mainLight, normalWS, viewDirWS, baseCol.rgb);

                // Luces adicionales (faros de vehículos y luminarias nocturnas).
                #if defined(_ADDITIONAL_LIGHTS)
                    InputData inputData = (InputData)0;
                    inputData.positionWS = input.positionWS;
                    inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                    uint pixelLightCount = GetAdditionalLightsCount();
                    LIGHT_LOOP_BEGIN(pixelLightCount)
                        Light addLight = GetAdditionalLight(lightIndex, input.positionWS, half4(1, 1, 1, 1));
                        lighting += EvaluateSimpleLight(addLight, normalWS, viewDirWS, baseCol.rgb);
                    LIGHT_LOOP_END
                #endif

                lighting = MixFog(lighting, (half)input.fogFactor);
                return half4(lighting, baseCol.a);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag

            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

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
                #if defined(_ALPHATEST_ON)
                    float2 uv     : TEXCOORD0;
                #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings ShadowVert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                float3 positionWS = ApplyWindWorldPosition(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);

                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDirectionWS = _LightDirection;
                #endif

                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
                output.positionCS = ApplyShadowClamping(positionCS);

                #if defined(_ALPHATEST_ON)
                    output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                #endif
                return output;
            }

            half4 ShadowFrag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                #if defined(_ALPHATEST_ON)
                    half alpha = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * _BaseColor.a;
                    clip(alpha - _Cutoff);
                #endif
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthVert
            #pragma fragment DepthFrag

            #pragma shader_feature_local_fragment _ALPHATEST_ON
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                #if defined(_ALPHATEST_ON)
                    float2 uv     : TEXCOORD0;
                #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings DepthVert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 positionWS = ApplyWindWorldPosition(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(positionWS);

                #if defined(_ALPHATEST_ON)
                    output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                #endif
                return output;
            }

            half DepthFrag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                #if defined(_ALPHATEST_ON)
                    half alpha = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a * _BaseColor.a;
                    clip(alpha - _Cutoff);
                #endif
                return input.positionCS.z;
            }
            ENDHLSL
        }
    }
    FallBack Off
}
