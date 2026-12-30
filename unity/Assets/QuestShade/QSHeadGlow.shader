// Glow and lens flare in the headset: everything that happens in small pictures before the last step (see HeadGlow.cs, which draws these in order).
Shader "Hidden/QuestShade/HeadGlow"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZTest Always ZWrite Off Cull Off

        HLSLINCLUDE
        #pragma target 4.5
        #pragma multi_compile_local _ QS_STEREO_MULTIVIEW QS_STEREO_INSTANCING
        #if defined(QS_STEREO_MULTIVIEW)
            #define STEREO_MULTIVIEW_ON
        #elif defined(QS_STEREO_INSTANCING)
            #define STEREO_INSTANCING_ON
        #endif
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D_X(_QS_GlowIn);  SAMPLER(sampler_QS_GlowIn);
        TEXTURE2D_X(_QS_GlowLow); SAMPLER(sampler_QS_GlowLow);
        #define QSG_A(uv) SAMPLE_TEXTURE2D_X_LOD(_QS_GlowIn, sampler_QS_GlowIn, uv, 0).rgb
        #define QSG_B(uv) SAMPLE_TEXTURE2D_X_LOD(_QS_GlowLow, sampler_QS_GlowLow, uv, 0).rgb
        #define QSG_HEADSET 1
        #include "QSGlowSteps.hlsl"

        float4 _QS_GlowF; // lens flare, x: how strong (the last step multiplies it by the amount of glow, so that is divided out here), y: width / height
        float4 _QS_OvMid; // straight ahead in each eye: xy left, zw right

        struct QSIn { uint id : SV_VertexID; UNITY_VERTEX_INPUT_INSTANCE_ID };
        struct QSOut { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
        QSOut Vert(QSIn i)
        {
            QSOut o;
            UNITY_SETUP_INSTANCE_ID(i);
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
            o.pos = GetQuadVertexPosition(i.id);
            o.pos.xy = o.pos.xy * float2(2, -2) + float2(-1, 1);
            o.uv = GetQuadTexCoord(i.id); // the same place in the picture that is read, nothing gets turned over
            return o;
        }
        #define QSG_EYE(i) UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i)
        ENDHLSL

        Pass // 0
        {
            Name "First"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(QSOut i) : SV_Target { QSG_EYE(i); return half4(QSGlowFirst(i.uv), 1); }
            ENDHLSL
        }
        Pass // 1
        {
            Name "Down"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(QSOut i) : SV_Target { QSG_EYE(i); return half4(QSGlowDown(i.uv), 1); }
            ENDHLSL
        }
        Pass // 2
        {
            Name "Up"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(QSOut i) : SV_Target { QSG_EYE(i); return half4(QSGlowUp(i.uv), 1); }
            ENDHLSL
        }
        Pass // 3
        {
            Name "Last"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(QSOut i) : SV_Target { QSG_EYE(i); return half4(QSGlowLast(i.uv), 1); }
            ENDHLSL
        }

        // ---- Lens flare: light that bounces around inside a lens comes out again on the other side of the middle, as soft discs out of focus.
        // The one before 1.7.35 threw sharp copies of the lamps over the glow, all on the same side, and not where each eye looks.
        Pass // 4: only the lamps. One is a lot brighter than everything around it; a sky, a white wall or a big window isn't.
        {
            Name "Lamps"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(QSOut i) : SV_Target
            {
                QSG_EYE(i);
                half3 around = QSG_B(i.uv + float2(-0.03, -0.03)) + QSG_B(i.uv + float2(0.03, -0.03)) + QSG_B(i.uv + float2(-0.03, 0.03)) + QSG_B(i.uv + float2(0.03, 0.03));
                return half4(min(max(QSG_A(i.uv) - around * 0.5, 0), 4), 1);
            }
            ENDHLSL
        }
        Pass // 5: out of focus, every lamp becomes a disc
        {
            Name "Disc"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(QSOut i) : SV_Target
            {
                QSG_EYE(i);
                float2 r = float2(0.048 / _QS_GlowF.y, 0.048);
                half3 s = 0;
                UNITY_UNROLL for (int k = 0; k < 16; k++)
                {
                    float a = k * 2.3999632;
                    s += QSG_A(i.uv + float2(cos(a), sin(a)) * sqrt((k + 0.5) / 16.0) * r);
                }
                return half4(s * 0.0625, 1);
            }
            ENDHLSL
        }
        Pass // 6: fills the gaps between those 16 spots
        {
            Name "Fill"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(QSOut i) : SV_Target { QSG_EYE(i); return half4(QSGlowSoft(i.uv), 1); }
            ENDHLSL
        }
        Pass // 7: the discs land around the middle of each eye's view, on top of the glow of that size (QSG_A), so everything after it softens them further (no hardware blend needed, letting 32-bit HDR work on Quest)
        {
            Name "Flare"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            // far: how far on the other side of the middle (minus: on the lamp's own side)
            half3 Disc(float2 v, float2 mid, float2 reach, float far, half3 tint)
            {
                v /= far;
                // A lamp near the nose side of one eye is already gone in the other, so its flare fades before that: never in one eye only.
                float2 e = saturate((1 - abs(v) / reach) * 3);
                return half3(QSG_B(mid + v * 0.97).r, QSG_B(mid + v).g, QSG_B(mid + v * 1.03).b) * tint * (half)(e.x * e.y);
            }
            half4 Frag(QSOut i) : SV_Target
            {
                QSG_EYE(i);
                float2 mid = unity_StereoEyeIndex == 0 ? _QS_OvMid.xy : _QS_OvMid.zw;
                float2 reach = min(mid, 1 - mid), v = mid - i.uv;
                half3 s = Disc(v, mid, reach, -0.45, half3(0.50, 0.37, 0.24))
                        + Disc(v, mid, reach, 0.70, half3(0.24, 0.31, 0.42))
                        + Disc(v, mid, reach, 1.50, half3(0.30, 0.20, 0.24));
                // And a faint ring, for a lamp you look almost straight at.
                float2 asp = float2(_QS_GlowF.y, 1), w = v * asp; float len = max(length(w), 0.0001); float2 n = w / len;
                float3 at = len - float3(0.30, 0.32, 0.34); half3 near = saturate(1 - abs(at) / 0.35);
                s += half3(QSG_B(mid + n * at.x / asp).r, QSG_B(mid + n * at.y / asp).g, QSG_B(mid + n * at.z / asp).b) * near * 0.16;
                return half4(QSG_A(i.uv) + s * _QS_GlowF.x, 1);
            }
            ENDHLSL
        }
        Pass // 8: like 0, for the usual brightness curve
        {
            Name "First2"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(QSOut i) : SV_Target { QSG_EYE(i); return half4(QSGlowFirst2(i.uv), 1); }
            ENDHLSL
        }
        Pass // 9: what the lens never shows, right in front of the eye, before the level is drawn. LEqual, not Always: that would switch off the chip's early depth check.
        {
            Name "LensMask"
            ZTest LEqual ZWrite On Cull Off ColorMask 0
            HLSLPROGRAM
            #pragma vertex MaskVert
            #pragma fragment MaskFrag
            struct MaskIn { float3 v : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct MaskOut { float4 pos : SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };
            MaskOut MaskVert(MaskIn i)
            {
                MaskOut o;
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                // Both eyes' shapes are in one mesh, z says which eye. The other eye's triangles shrink to nothing.
                bool mine = abs(i.v.z - unity_StereoEyeIndex) < 0.5;
                o.pos = mine ? float4(i.v.xy * float2(2, -2) + float2(-1, 1), UNITY_NEAR_CLIP_VALUE, 1) : float4(-2, -2, UNITY_NEAR_CLIP_VALUE, 1);
                return o;
            }
            half4 MaskFrag(MaskOut i) : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
