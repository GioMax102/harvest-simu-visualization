// Filtro de accesibilidad a pantalla completa (FullScreenPassRendererFeature, después del posproceso).
//  - Daltonismo: una matriz 3×3 en RGB lineal, armada en C# (AccessibilitySettings.VisionMatrix): simulación de
//    Machado, Oliveira y Fernandes (2009, severidad 1) y redistribución del error hacia los canales que sí se ven.
//    Es la identidad cuando no hay ayuda activa.
//  - Invertir: 1 − color en el espacio sRGB (perceptual), y de vuelta a lineal.
// Lo controla AccessibilityFilters; el HUD (Canvas en Screen Space Overlay) no pasa por aquí.
Shader "Harvest/AccessibilityColor"
{
    Properties
    {
        _Row0 ("Fila R", Vector) = (1, 0, 0, 0)
        _Row1 ("Fila G", Vector) = (0, 1, 0, 0)
        _Row2 ("Fila B", Vector) = (0, 0, 1, 0)
        _Invert ("Invertir", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off Cull Off ZTest Always

        Pass
        {
            Name "AccessibilityColor"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

            float4 _Row0, _Row1, _Row2;
            float _Invert;

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half4 color = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, input.texcoord);
                float3 rgb = color.rgb;
                rgb = max(float3(dot(_Row0.xyz, rgb), dot(_Row1.xyz, rgb), dot(_Row2.xyz, rgb)), 0);
                if (_Invert > 0.5)
                    rgb = SRGBToLinear(1 - LinearToSRGB(saturate(rgb)));
                return half4(rgb, color.a);
            }
            ENDHLSL
        }
    }
}
