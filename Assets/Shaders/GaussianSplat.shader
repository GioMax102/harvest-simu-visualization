// ============================================================================
// Shader: Harvest/GaussianSplat
// Técnica: Renderizado de nubes de Gaussian Splats 3D como billboards en URP.
//   - Cada splat se representa con un quad de 4 vértices que comparten la misma
//     posición central (POSITION), esquina (-1..1) en TEXCOORD0, color RGBA
//     (A = opacidad) en COLOR y radio en metros en TEXCOORD1.x.
//   - Vertex shader: expande las esquinas en espacio de vista (billboard)
//     escalando por el radio del splat, la escala del objeto y _SplatScale.
//   - Fragment shader: evalúa la envolvente gaussiana exp(-2 * r^2) * opacidad
//     y ajusta brillo/saturación.
//   - Dos modos mediante el keyword _SPLAT_BLEND:
//       * Por defecto (opaco sin ordenar): Alpha-to-Coverage + clip con dither
//         de ruido de gradiente intercalado (ZWrite On), evitando artefactos de
//         ordenamiento sin necesidad de ordenar por profundidad en CPU cada frame.
//       * _SPLAT_BLEND activo: mezcla alfa premultiplicada (Blend One
//         OneMinusSrcAlpha, ZWrite Off, Queue Transparent).
//   - Incluye pase ShadowCaster con expansión perpendicular a la luz y clip
//     para que el objeto escaneado proyecte sombras reales en la escena.
// Compatible con URP 17 y SRP Batcher.
// ============================================================================
Shader "Harvest/GaussianSplat"
{
    Properties
    {
        _SplatScale ("Escala de splats", Range(0.1, 6.0)) = 2.6
        _OpacityBoost ("Refuerzo de opacidad", Range(1.0, 8.0)) = 4.0
        _Brightness ("Brillo", Range(0.0, 3.0)) = 1.0
        _Saturation ("Saturación", Range(0.0, 2.5)) = 1.0
        _ShadowCutoff ("Umbral de sombra", Range(0.05, 0.95)) = 0.35

        [Toggle(_SPLAT_BLEND)] _SplatBlend ("Mezcla transparente (_SPLAT_BLEND)", Float) = 0.0
        [HideInInspector] _SrcBlend ("_SrcBlend", Float) = 1.0
        [HideInInspector] _DstBlend ("_DstBlend", Float) = 0.0
        [HideInInspector] _ZWrite ("_ZWrite", Float) = 1.0
        [HideInInspector] _AlphaToMask ("_AlphaToMask", Float) = 1.0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "TransparentCutout"
            "Queue" = "AlphaTest"
        }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float _SplatScale;
            float _OpacityBoost;
            half  _Brightness;
            half  _Saturation;
            half  _ShadowCutoff;
        CBUFFER_END

        // Escala promedio del objeto desde la matriz ObjectToWorld para mantener
        // el tamaño del splat coherente al escalar el Transform.
        float GetObjectAverageScale()
        {
            float4x4 m = GetObjectToWorldMatrix();
            float sx = length(float3(m[0].x, m[1].x, m[2].x));
            float sy = length(float3(m[0].y, m[1].y, m[2].y));
            float sz = length(float3(m[0].z, m[1].z, m[2].z));
            return (sx + sy + sz) * (1.0 / 3.0);
        }

        // Ruido de gradiente intercalado (Jimenez 2014) para dither espacial limpio.
        half InterleavedGradientNoise(float2 pixelPos)
        {
            float3 magic = float3(0.06711056, 0.00583715, 52.9829189);
            return (half)frac(magic.z * frac(dot(pixelPos, magic.xy)));
        }
        ENDHLSL

        Pass
        {
            Name "GaussianSplatForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend [_SrcBlend] [_DstBlend]
            ZWrite [_ZWrite]
            AlphaToMask [_AlphaToMask]
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag

            #pragma shader_feature_local _SPLAT_BLEND
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0; // esquina del quad en [-1, 1]
                float2 uv2        : TEXCOORD1; // uv2.x = radio en metros
                half4  color      : COLOR;     // RGB = color del splat, A = opacidad
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 corner     : TEXCOORD0;
                half4  color      : TEXCOORD1;
                float  fogFactor  : TEXCOORD2;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 centerWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 centerVS = TransformWorldToView(centerWS);

                float radiusWS = input.uv2.x * GetObjectAverageScale() * _SplatScale;
                // Expande la esquina del quad en el plano de la cámara (billboard en espacio de vista).
                centerVS.xy += input.uv * radiusWS;

                output.positionCS = TransformWViewToHClip(centerVS);
                output.corner = input.uv;
                output.color = input.color;
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float r2 = dot(input.corner, input.corner);
                if (r2 > 1.0)
                    discard;

                // Envolvente gaussiana radial exp(-2 * r^2) ponderada por la opacidad del splat.
                half gauss = (half)exp(-2.0 * r2);
                half alpha = saturate(gauss * saturate(input.color.a * _OpacityBoost));

                // Ajuste de brillo y saturación (luminancia Rec.709).
                half3 rgb = input.color.rgb * _Brightness;
                half luma = dot(rgb, half3(0.2126h, 0.7152h, 0.0722h));
                rgb = max(0.0h, lerp(luma.xxx, rgb, _Saturation));
                rgb = MixFog(rgb, (half)input.fogFactor);

                #if defined(_SPLAT_BLEND)
                    // Variante transparente con alfa premultiplicada (Blend One OneMinusSrcAlpha).
                    if (alpha < 0.004h)
                        discard;
                    return half4(rgb * alpha, alpha);
                #else
                    // Modo por defecto: opaco con Alpha-to-Coverage + dither para evitar
                    // la necesidad de ordenar splats por profundidad.
                    half dither = InterleavedGradientNoise(input.positionCS.xy);
                    clip(alpha - dither * 0.85h - 0.04h);
                    return half4(rgb, alpha);
                #endif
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
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag

            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                float2 uv2        : TEXCOORD1;
                half4  color      : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 corner     : TEXCOORD0;
                half   opacity    : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings ShadowVert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);

                float3 centerWS = TransformObjectToWorld(input.positionOS.xyz);

                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 lightDirWS = normalize(_LightPosition - centerWS);
                #else
                    float3 lightDirWS = _LightDirection;
                #endif

                // Expande el splat perpendicularmente a la dirección de la luz.
                float3 upRef = abs(lightDirWS.y) < 0.99 ? float3(0.0, 1.0, 0.0) : float3(1.0, 0.0, 0.0);
                float3 rightWS = normalize(cross(upRef, lightDirWS));
                float3 upWS = cross(lightDirWS, rightWS);

                float radiusWS = input.uv2.x * GetObjectAverageScale() * _SplatScale;
                float3 worldPos = centerWS + (rightWS * input.uv.x + upWS * input.uv.y) * radiusWS;

                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(worldPos, lightDirWS, lightDirWS));
                output.positionCS = ApplyShadowClamping(positionCS);
                output.corner = input.uv;
                output.opacity = input.color.a;
                return output;
            }

            half4 ShadowFrag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);

                float r2 = dot(input.corner, input.corner);
                if (r2 > 1.0)
                    discard;

                half alpha = (half)exp(-2.0 * r2) * saturate(input.opacity * _OpacityBoost);
                clip(alpha - _ShadowCutoff);
                return 0;
            }
            ENDHLSL
        }
    }
    FallBack Off
}
