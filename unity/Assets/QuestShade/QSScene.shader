Shader "Hidden/QuestShade/Scene"
{
    // For DLSS 5: how far away everything is, as a small picture with two bytes per dot (first half: high bytes, second half: low bytes).
    // Written as 1 / distance: flat floors and walls are a plain slope in that, so it packs very small.
    // Drawn by the engine's own "copy the depth" step (see SceneData.cs), which draws one big rectangle from -1 to 1.
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZTest Always ZWrite Off Cull Off
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"

            TEXTURE2D_FLOAT(_CameraDepthTexture); SAMPLER(sampler_CameraDepthTexture);
            float4 _QS_Z;       // 1/near - 1/far, 1/far, steps per 1/metre
            float4 _QS_ZSize;   // width, height of the small picture (one half)

            float4 Vert(float3 pos : POSITION) : SV_POSITION { return float4(pos.xy, 0.5, 1); }

            float4 Frag(float4 at : SV_POSITION) : SV_Target
            {
                float row = floor(at.y), col = floor(at.x);
                bool low = row >= _QS_ZSize.y; if (low) row -= _QS_ZSize.y;
                // the first row is the top of the picture, like in the video
                float d = SAMPLE_TEXTURE2D_LOD(_CameraDepthTexture, sampler_CameraDepthTexture, float2((col + 0.5) / _QS_ZSize.x, 1 - (row + 0.5) / _QS_ZSize.y), 0).r;
                #if !UNITY_REVERSED_Z
                d = 1 - d;
                #endif
                float v = min(4095, floor((d * _QS_Z.x + _QS_Z.y) * _QS_Z.z + 0.5)), hi = floor(v / 256);
                return ((low ? v - hi * 256 : hi) / 255.0).xxxx;
            }
            ENDHLSL
        }
    }
}
