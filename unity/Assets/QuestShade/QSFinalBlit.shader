Shader "Hidden/QuestShade/FinalBlit"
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
            #pragma multi_compile_local _ QS_PROCEDURAL
            #if defined(QS_PROCEDURAL)
                #define _USE_DRAW_PROCEDURAL 1
            #endif
            #pragma multi_compile_fragment _ _RECONSTRUCT_VRS_TILES
            #pragma multi_compile_fragment _ _VRS_MASK_MODE
            #pragma multi_compile_local _ QS_STEREO_MULTIVIEW QS_STEREO_INSTANCING
            #pragma multi_compile_local_fragment _ QS_PREPASS
            // Small versions of this pass. A Quest GPU pays for code it doesn't even run (a big shader needs more registers than it has and
            // spills them to memory: 2.0.1 ran at 10-15 fps with everything switched off), so what isn't in use is left out of the program.
            // none = everything, QS_LITE = colours only, QS_LITE_SHADOW = + crisp shadows, QS_LITE_CLOUD = + clouds, QS_LITE_SOFTC = + clouds, with soft
            // shadow edges, QS_LITE_SOFT = the same without clouds. All of them can show the glow: since 2.4.0 that is one look at a small picture per pixel, no longer worth versions of its own.
            #pragma multi_compile_local_fragment _ QS_LITE QS_LITE_SHADOW QS_LITE_CLOUD QS_LITE_SOFTC QS_LITE_SOFT
            // The headset's picture while nothing bends it or breaks it up (QSStack). QS_PLAIN is the ultra-slim everyday path (no lift/vivid/hurt/grain/SV_Position); QS_PLAIN_FX adds those 4 when active.
            #pragma multi_compile_local_fragment _ QS_PLAIN QS_PLAIN_FX
            #include "QSFinalBlit.hlsl"
            ENDHLSL
        }

        // The headset only, see HeadPass.cs. 1 and 2: colours (2: and clouds) for where no shadow can be. 3: finds out where that is. 4: colours and the light
        // of a lamp that has nothing in its way.
        Pass
        {
            Name "Light"
            ZTest Always
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex QSVert
            #pragma fragment Fragment
            #pragma multi_compile_fragment _ _LINEAR_TO_SRGB_CONVERSION
            #pragma multi_compile_fragment _ _RECONSTRUCT_VRS_TILES
            #pragma multi_compile_fragment _ _VRS_MASK_MODE
            #pragma target 4.5
            #pragma multi_compile_local _ QS_STEREO_MULTIVIEW QS_STEREO_INSTANCING
            #pragma multi_compile_local_fragment _ QS_PLAIN QS_PLAIN_FX
            #define QS_PROCEDURAL 1
            #define _USE_DRAW_PROCEDURAL 1
            #define QS_LIGHT 1
            #define QS_NO_RAY 1
            #include "QSFinalBlit.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "LightSky"
            ZTest Always
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex QSVert
            #pragma fragment Fragment
            #pragma multi_compile_fragment _ _LINEAR_TO_SRGB_CONVERSION
            #pragma multi_compile_fragment _ _RECONSTRUCT_VRS_TILES
            #pragma multi_compile_fragment _ _VRS_MASK_MODE
            #pragma target 4.5
            #pragma multi_compile_local _ QS_STEREO_MULTIVIEW QS_STEREO_INSTANCING
            #pragma multi_compile_local_fragment _ QS_PLAIN QS_PLAIN_FX
            #define QS_PROCEDURAL 1
            #define _USE_DRAW_PROCEDURAL 1
            #define QS_LIGHT 1
            #define QS_LIGHT_SKY 1
            #include "QSFinalBlit.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "Squares"
            ZTest Always
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex SquaresVert
            #pragma fragment SquaresFrag
            #pragma target 4.5
            #pragma multi_compile_local _ QS_STEREO_MULTIVIEW QS_STEREO_INSTANCING
            #define QS_PROCEDURAL 1
            #define _USE_DRAW_PROCEDURAL 1
            #define QS_LITE_SHADOW 1
            #define QS_SQUARES 1
            #include "QSFinalBlit.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "LightLamp"
            ZTest Always
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex QSVert
            #pragma fragment Fragment
            #pragma multi_compile_fragment _ _LINEAR_TO_SRGB_CONVERSION
            #pragma multi_compile_fragment _ _RECONSTRUCT_VRS_TILES
            #pragma multi_compile_fragment _ _VRS_MASK_MODE
            #pragma target 4.5
            #pragma multi_compile_local _ QS_STEREO_MULTIVIEW QS_STEREO_INSTANCING
            #pragma multi_compile_local_fragment _ QS_PLAIN QS_PLAIN_FX
            #define QS_PROCEDURAL 1
            #define _USE_DRAW_PROCEDURAL 1
            #define QS_LIGHT 1
            #define QS_LAMP 1
            #include "QSFinalBlit.hlsl"
            ENDHLSL
        }
        // The same three again with the headset's motion blur, only while your view really moves (5: colours, 6: and the light of a lamp, 7: and shadows).
        // It used to need the biggest program of all for the whole picture, four times the work.
        Pass
        {
            Name "BlurLight"
            ZTest Always
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex QSVert
            #pragma fragment Fragment
            #pragma multi_compile_fragment _ _LINEAR_TO_SRGB_CONVERSION
            #pragma multi_compile_fragment _ _RECONSTRUCT_VRS_TILES
            #pragma multi_compile_fragment _ _VRS_MASK_MODE
            #pragma target 4.5
            #pragma multi_compile_local _ QS_STEREO_MULTIVIEW QS_STEREO_INSTANCING
            #pragma multi_compile_local_fragment _ QS_PLAIN QS_PLAIN_FX
            #define QS_PROCEDURAL 1
            #define _USE_DRAW_PROCEDURAL 1
            #define QS_MBLUR 1
            #define QS_LIGHT 1
            #include "QSFinalBlit.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "BlurLamp"
            ZTest Always
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex QSVert
            #pragma fragment Fragment
            #pragma multi_compile_fragment _ _LINEAR_TO_SRGB_CONVERSION
            #pragma multi_compile_fragment _ _RECONSTRUCT_VRS_TILES
            #pragma multi_compile_fragment _ _VRS_MASK_MODE
            #pragma target 4.5
            #pragma multi_compile_local _ QS_STEREO_MULTIVIEW QS_STEREO_INSTANCING
            #pragma multi_compile_local_fragment _ QS_PLAIN QS_PLAIN_FX
            #define QS_PROCEDURAL 1
            #define _USE_DRAW_PROCEDURAL 1
            #define QS_MBLUR 1
            #define QS_LIGHT 1
            #define QS_LAMP 1
            #include "QSFinalBlit.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "BlurShadow"
            ZTest Always
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex QSVert
            #pragma fragment Fragment
            #pragma multi_compile_fragment _ _LINEAR_TO_SRGB_CONVERSION
            #pragma multi_compile_fragment _ _RECONSTRUCT_VRS_TILES
            #pragma multi_compile_fragment _ _VRS_MASK_MODE
            #pragma target 4.5
            #pragma multi_compile_local _ QS_STEREO_MULTIVIEW QS_STEREO_INSTANCING
            #pragma multi_compile_local_fragment _ QS_PLAIN QS_PLAIN_FX
            #pragma multi_compile_local_fragment QS_LITE_SHADOW QS_LITE_SOFT
            #define QS_PROCEDURAL 1
            #define _USE_DRAW_PROCEDURAL 1
            #define QS_MBLUR 1
            #include "QSFinalBlit.hlsl"
            ENDHLSL
        }
    }
}
