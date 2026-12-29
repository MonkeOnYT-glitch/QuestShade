// The in-game camera's version of QSFinalBlit: only its first step. The game draws that camera with ALL the steps of a shader, one over the other,
// so the extra ones that the headset has made every video frame five times as expensive.
Shader "Hidden/QuestShade/FinalBlitLens"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline"}
        LOD 100

        Pass
        {
            Name "QuestShadeBlit"
            ZTest Always
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex QSVert
            #pragma fragment Fragment
            #pragma multi_compile_fragment _ _LINEAR_TO_SRGB_CONVERSION
            #pragma target 4.5
            #if defined(QS_PROCEDURAL)
                #define _USE_DRAW_PROCEDURAL 1
            #endif
            #pragma multi_compile_fragment _ _RECONSTRUCT_VRS_TILES
            #pragma multi_compile_fragment _ _VRS_MASK_MODE
            #pragma multi_compile_local_fragment _ QS_PREPASS
            // Small versions of this pass. A Quest GPU pays for code it doesn't even run (a big shader needs more registers than it has and
            // spills them to memory: 2.0.1 ran at 10-15 fps with everything switched off), so what isn't in use is left out of the program.
            // none = everything, QS_LITE = colours only, QS_LITE_SHADOW = + crisp shadows, QS_LITE_CLOUD = + clouds, QS_LITE_SOFTC = + clouds, with soft
            // shadow edges, QS_LITE_SOFT = the same without clouds. All of them can show the glow: since 2.4.0 that is one look at a small picture per pixel, no longer worth versions of its own.
            #pragma multi_compile_local_fragment _ QS_LITE QS_LITE_SHADOW QS_LITE_CLOUD QS_LITE_SOFTC QS_LITE_SOFT
            // The headset's picture while nothing bends it or breaks it up (QSStack). Only made for two eyes and the small versions, see StripShaders.
            #include "QSFinalBlit.hlsl"
            ENDHLSL
        }
    }
}
