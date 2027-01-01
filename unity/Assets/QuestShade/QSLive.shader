// Live DLSS 5 in the headset, PC only (src/Live.cs). DLSS 5 gets a small copy of both eyes next to each other. What it changed there, as "this much brighter
// or darker", is put over the full picture, so that one stays as sharp as it was.
Shader "Hidden/QuestShade/Live"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZTest Always ZWrite Off Cull Off

        HLSLINCLUDE
        #pragma target 4.5
        #pragma only_renderers d3d11
        #pragma multi_compile_local _ QS_STEREO_INSTANCING
        #if defined(QS_STEREO_INSTANCING)
            #define STEREO_INSTANCING_ON
        #endif
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        Texture2DArray _QS_LiveEye, _CameraDepthTexture;
        Texture2D _QS_LiveNow, _QS_LiveIn, _QS_LiveOut;
        SamplerState sampler_LinearClamp, sampler_PointClamp;
        float4x4 _QS_LiveInvL, _QS_LiveInvR, _QS_LivePrevL, _QS_LivePrevR, _QS_LiveThenL, _QS_LiveThenR;
        float4 _QS_LiveSize; // one eye's part of the small picture: width, height, and 1 / those
        float4 _QS_LiveHow;  // x how much, y how much of the colours stays the game's own

        // All places here are counted like Direct3D does, from the top left. The scene's depth is upside down compared to that.
        float4 Place(float2 uv, uint eye, float far)
        {
            float w, h, n; _CameraDepthTexture.GetDimensions(w, h, n);
            float2 at = float2(uv.x, 1 - uv.y); float d = _CameraDepthTexture.SampleLevel(sampler_PointClamp, float3(at, eye), 0).r;
            if (far > 0) // the nearest thing around here: an edge moves with what is in front
            {
                float2 s = _QS_LiveSize.zw * far;
                d = max(d, _CameraDepthTexture.SampleLevel(sampler_PointClamp, float3(at + float2(s.x, 0), eye), 0).r); d = max(d, _CameraDepthTexture.SampleLevel(sampler_PointClamp, float3(at - float2(s.x, 0), eye), 0).r);
                d = max(d, _CameraDepthTexture.SampleLevel(sampler_PointClamp, float3(at + float2(0, s.y), eye), 0).r); d = max(d, _CameraDepthTexture.SampleLevel(sampler_PointClamp, float3(at - float2(0, s.y), eye), 0).r);
            }
            return mul(eye ? _QS_LiveInvR : _QS_LiveInvL, float4(uv.x * 2 - 1, 1 - uv.y * 2, d, 1)); // (not divided: something endlessly far away works too)
        }
        float2 Seen(float4x4 m, float4 p) { float4 c = mul(m, p); return float2(c.x / c.w * 0.5 + 0.5, 0.5 - c.y / c.w * 0.5); }
        ENDHLSL

        Pass // 0: both eyes, small, next to each other
        {
            Name "Small"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            struct O { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            O Vert(uint id : SV_VertexID) { O o; float2 q = float2((id << 1) & 2, id & 2); o.uv = q; o.pos = float4(q.x * 2 - 1, 1 - q.y * 2, 0.5, 1); return o; }
            half4 Frag(O i) : SV_Target
            {
                uint eye = i.uv.x >= 0.5; float2 uv = float2(i.uv.x * 2 - eye, i.uv.y); float3 c = 0;
                [unroll] for (int y = 0; y < 3; y++) [unroll] for (int x = 0; x < 3; x++)
                    c += saturate(_QS_LiveEye.SampleLevel(sampler_LinearClamp, float3(uv + (float2(x, y) - 1) / 3 * _QS_LiveSize.zw, eye), 0).rgb);
                return half4(c / 9, 1);
            }
            ENDHLSL
        }
        Pass // 1: where everything in it was in the one before, in its own dots
        {
            Name "Moved"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            struct O { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
            O Vert(uint id : SV_VertexID) { O o; float2 q = float2((id << 1) & 2, id & 2); o.uv = q; o.pos = float4(q.x * 2 - 1, 1 - q.y * 2, 0.5, 1); return o; }
            float2 Frag(O i) : SV_Target
            {
                uint eye = i.uv.x >= 0.5; float2 uv = float2(i.uv.x * 2 - eye, i.uv.y);
                float2 was = Seen(eye ? _QS_LivePrevR : _QS_LivePrevL, Place(uv, eye, 1));
                return clamp((was - uv) * _QS_LiveSize.xy, -500, 500);
            }
            ENDHLSL
        }
        Pass // 2: what DLSS 5 changed, over the headset's picture (up to twice as bright)
        {
            Name "Over"
            Blend DstColor SrcColor, Zero One
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            struct A { uint id : SV_VertexID; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct O { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            O Vert(A v)
            {
                O o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float2 q = float2((v.id << 1) & 2, v.id & 2); o.uv = q; o.pos = float4(q.x * 2 - 1, 1 - q.y * 2, 0.5, 1); return o;
            }
            float2 Half(float2 uv, uint eye) { float2 e = _QS_LiveSize.zw * 0.5; uv = clamp(uv, e, 1 - e); return float2((uv.x + eye) * 0.5, uv.y); }
            half4 Frag(O i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i); uint eye = unity_StereoEyeIndex;
                // DLSS 5 is a frame or two behind: look up where this spot was back then. Something that moved by itself (a hand) looks different there, and
                // is left like the game drew it instead of getting somebody else's light.
                float2 at = Seen(eye ? _QS_LiveThenR : _QS_LiveThenL, Place(i.uv, eye, 0)); float2 o = Half(at, eye);
                float3 was = _QS_LiveIn.SampleLevel(sampler_LinearClamp, o, 0).rgb, made = _QS_LiveOut.SampleLevel(sampler_LinearClamp, o, 0).rgb, now = _QS_LiveNow.SampleLevel(sampler_LinearClamp, Half(i.uv, eye), 0).rgb;
                float3 by = (made + 0.008) / (was + 0.008); float light = (dot(made, float3(0.2126, 0.7152, 0.0722)) + 0.008) / (dot(was, float3(0.2126, 0.7152, 0.0722)) + 0.008);
                by = clamp(lerp(by, light, _QS_LiveHow.y), 0.4, 2);
                float off = dot(abs(now - was), 1) / (dot(now + was, 1) + 0.03);
                float2 out1 = abs(at - 0.5); float ok = (1 - smoothstep(0.12, 0.4, off)) * (1 - smoothstep(0.49, 0.5, max(out1.x, out1.y))) * _QS_LiveHow.x;
                return half4(lerp(1, by, ok) * 0.5, 1);
            }
            ENDHLSL
        }
    }
}
