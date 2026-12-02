// ============================================================================
// Shader: Harvest/GrainStream
// Técnica: Chorro de grano procedural animado para el sinfín de descarga.
//   - Sin texturas: genera granos y estrías mediante ruido de valor 2D
//     (value noise con interpolación Hermite suave) en dos octavas.
//   - Animación en espacio UV desplazando uv.y con _Time.y * _Speed.
//   - Atenuación analítica (smoothstep) en los bordes laterales (tubo en uv.x)
//     y en los extremos inicial/final del chorro (uv.y).
//   - Mezcla alfa-aditiva premultiplicada (Blend One OneMinusSrcAlpha) que
//     conserva cuerpo bajo luz diurna y añade brillo cálido por grano.
//   - Propiedad _Flow (0..1) para encender/apagar el flujo suavemente.
// Compatible con URP 17 y SRP Batcher.
// ============================================================================
Shader "Harvest/GrainStream"
{
    Properties
    {
        [HDR] _Color ("Color de grano", Color) = (0.96, 0.78, 0.16, 1.0)
        _Speed ("Velocidad de caída", Float) = 3.5
        _Flow ("Flujo (0-1)", Range(0.0, 1.0)) = 1.0
        _NoiseScale ("Escala de ruido (XY)", Vector) = (7.0, 14.0, 0.0, 0.0)
        _EdgeFade ("Suavizado de bordes UV.x", Range(0.05, 0.49)) = 0.28
        _Glow ("Brillo aditivo", Range(0.0, 1.5)) = 0.35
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
            Name "GrainStreamForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend One OneMinusSrcAlpha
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
                float _Speed;
                half _Flow;
                float4 _NoiseScale;
                half _EdgeFade;
                half _Glow;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float  fogFactor  : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            // Hash determinista 2D -> [0, 1] para ruido de valor sin texturas.
            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            // Ruido de valor 2D con interpolación cúbica de Hermite.
            float ValueNoise(float2 uv)
            {
                float2 i = floor(uv);
                float2 f = frac(uv);
                float2 u = f * f * (3.0 - 2.0 * f);

                float a = Hash21(i + float2(0.0, 0.0));
                float b = Hash21(i + float2(1.0, 0.0));
                float c = Hash21(i + float2(0.0, 1.0));
                float d = Hash21(i + float2(1.0, 1.0));

                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs posInputs = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = posInputs.positionCS;
                output.uv = input.uv;
                output.fogFactor = ComputeFogFactor(posInputs.positionCS.z);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                half flow = saturate(_Flow);
                if (flow <= 0.001h)
                    discard;

                float2 uv = input.uv;

                // Desvanecimiento suave en los bordes laterales del tubo (UV.x)
                // y en el inicio/final del chorro (UV.y).
                half fadeX = smoothstep(0.0h, _EdgeFade, (half)uv.x)
                           * smoothstep(1.0h, 1.0h - _EdgeFade, (half)uv.x);
                half fadeY = smoothstep(0.0h, 0.08h, (half)uv.y)
                           * smoothstep(1.0h, 0.72h, (half)uv.y);

                // Dos capas de ruido desplazándose a distinta velocidad para simular granos cayendo.
                float t = _Time.y * _Speed;
                float2 p1 = float2(uv.x * _NoiseScale.x, uv.y * _NoiseScale.y - t);
                float2 p2 = float2(uv.x * (_NoiseScale.x * 2.3) + 3.7, uv.y * (_NoiseScale.y * 1.9) - t * 1.45);

                half n1 = (half)ValueNoise(p1);
                half n2 = (half)ValueNoise(p2);
                half grains = saturate(n1 * 0.65h + n2 * 0.55h);

                // Núcleo denso en el centro + granos individuales alrededor.
                half core = smoothstep(0.22h, 0.82h, grains * (0.55h + 0.45h * flow));
                half sparkle = smoothstep(0.68h, 0.96h, n2);

                half alpha = saturate(core * fadeX * fadeY * flow * _Color.a);
                if (alpha <= 0.002h)
                    discard;

                // Variación cálida entre grano dorado y núcleo más oscuro.
                half3 grainTint = lerp(_Color.rgb * 0.78h, _Color.rgb * 1.25h, grains);
                half3 litColor = grainTint + _Color.rgb * (sparkle * _Glow);
                litColor = MixFog(litColor, (half)input.fogFactor);

                // Salida premultiplicada con leve exceso aditivo para efecto alfa-aditivo.
                half outAlpha = saturate(alpha * 0.88h);
                half3 outRgb = litColor * (outAlpha + sparkle * alpha * _Glow * 0.45h);
                return half4(outRgb, outAlpha);
            }
            ENDHLSL
        }
    }
    FallBack Off
}
