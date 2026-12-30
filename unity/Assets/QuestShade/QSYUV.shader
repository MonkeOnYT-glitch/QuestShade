Shader "Hidden/QuestShade/YUV"
{
    Properties { _MainTex ("Source", 2D) = "black" {} }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZTest Always ZWrite Off Cull Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

        float4x4 unity_ObjectToWorld;
        float4x4 unity_MatrixVP;
        TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
        float4 _QS_YUVSize;
        float4 _QS_YUVLayout;

        struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; };
        struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };

        V Vert(A a)
        {
            V o;
            o.pos = mul(unity_MatrixVP, mul(unity_ObjectToWorld, float4(a.pos.xyz, 1)));
            o.uv = a.uv;
            return o;
        }

        half3 Src(float2 uvTopDown)
        {
            // _QS_YUVLayout.z = 1: vertical stream. The picture is rendered sideways (like vertical recordings, which an
            // MP4 flags as "rotate 270 clockwise"); RTMP has no such flag, so turn it 90 degrees counter-clockwise here
            // into a real portrait frame.
            if (_QS_YUVLayout.z > 0.5) uvTopDown = float2(1 - uvTopDown.y, uvTopDown.x);
            float2 uv = float2(uvTopDown.x, _QS_YUVSize.w > 0.5 ? 1 - uvTopDown.y : uvTopDown.y);
            return LinearToSRGB(saturate(SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv, 0).rgb));
        }

        float Luma(half3 c) { return (16.0 + 65.481 * c.r + 128.553 * c.g + 24.966 * c.b) / 255.0; }
        float2 Chroma(half3 c)
        {
            return float2((128.0 - 37.797 * c.r - 74.203 * c.g + 112.0 * c.b) / 255.0,
                          (128.0 + 112.0 * c.r - 93.786 * c.g - 18.214 * c.b) / 255.0);
        }
        ENDHLSL

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            float Frag(V i) : SV_Target
            {
                float W = _QS_YUVSize.x, H = _QS_YUVSize.y;
                float S = max(_QS_YUVLayout.x, H);
                float stride = max(_QS_YUVLayout.y, W);
                float row = floor(i.uv.y * _QS_YUVSize.z);
                float col = floor(i.uv.x * stride);
                if (col >= W) return row < S ? 16.0 / 255.0 : 128.0 / 255.0;
                if (row < S)
                {
                    if (row >= H) return 16.0 / 255.0;
                    return Luma(Src(float2((col + 0.5) / W, (row + 0.5) / H)));
                }
                float k = row - S;
                if (k >= H * 0.5) return 128.0 / 255.0;
                float pairX = floor(col * 0.5);
                float2 uv = Chroma(Src(float2((pairX * 2 + 1) / W, (k * 2 + 1) / H)));
                return fmod(col, 2) > 0.5 ? uv.y : uv.x;
            }
            ENDHLSL
        }

        // Pass 1: 4 consecutive NV12 bytes packed into RGBA32 (stride/4 x slice*3/2) - 4x fewer fragments, 2x fewer chroma reads, bit-identical bytes.
        Pass
        {
            Name "PackRGBA"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FragPack

            float4 FragPack(V i) : SV_Target
            {
                float W = _QS_YUVSize.x, H = _QS_YUVSize.y;
                float S = max(_QS_YUVLayout.x, H);
                float stride = max(_QS_YUVLayout.y, W);
                float row = floor(i.uv.y * _QS_YUVSize.z);
                float col0 = floor(i.uv.x * (stride * 0.25)) * 4.0;
                if (row < S)
                {
                    if (row >= H || col0 >= W) return float4(16.0 / 255.0, 16.0 / 255.0, 16.0 / 255.0, 16.0 / 255.0);
                    float v = (row + 0.5) / H;
                    float invW = 1.0 / W;
                    float y0 = Luma(Src(float2((col0 + 0.5) * invW, v)));
                    float y1 = (col0 + 1.0 < W) ? Luma(Src(float2((col0 + 1.5) * invW, v))) : 16.0 / 255.0;
                    float y2 = (col0 + 2.0 < W) ? Luma(Src(float2((col0 + 2.5) * invW, v))) : 16.0 / 255.0;
                    float y3 = (col0 + 3.0 < W) ? Luma(Src(float2((col0 + 3.5) * invW, v))) : 16.0 / 255.0;
                    return float4(y0, y1, y2, y3);
                }
                float k = row - S;
                if (k >= H * 0.5 || col0 >= W) return float4(128.0 / 255.0, 128.0 / 255.0, 128.0 / 255.0, 128.0 / 255.0);
                float v = (k * 2.0 + 1.0) / H;
                float invW = 1.0 / W;
                float2 uv0 = Chroma(Src(float2((col0 + 1.0) * invW, v)));
                float2 uv1 = (col0 + 2.0 < W) ? Chroma(Src(float2((col0 + 3.0) * invW, v))) : float2(128.0 / 255.0, 128.0 / 255.0);
                return float4(uv0.x, uv0.y, uv1.x, uv1.y);
            }
            ENDHLSL
        }
    }
}
