Shader "Hidden/QuestShade/Post"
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
        TEXTURE2D(_MainTex);       SAMPLER(sampler_MainTex);       float4 _MainTex_TexelSize;
        TEXTURE2D(_QS_BloomLow);   SAMPLER(sampler_QS_BloomLow);   float4 _QS_BloomLow_TexelSize;
        TEXTURE2D(_QS_BloomTex);   SAMPLER(sampler_QS_BloomTex);
        float4 _QS_Bloom;
        float4 _QS_BloomTint;
        TEXTURE2D(_QS_FlareTex);   SAMPLER(sampler_QS_FlareTex);
        TEXTURE2D(_QS_DirtTex);    SAMPLER(sampler_QS_DirtTex);
        float4 _QS_Flare;
        float4 _QS_Dirt;
        TEXTURE2D(_QS_GodTex);     SAMPLER(sampler_QS_GodTex);
        float4 _QS_God;
        float4 _QS_Sun;
        float4 _QS_DofPx;
        TEXTURE2D(_QS_PrevTex);    SAMPLER(sampler_QS_PrevTex);
        float _QS_MotionBlur;

        struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; };
        struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
        V Vert(A a)
        {
            V o;
            o.pos = mul(unity_MatrixVP, mul(unity_ObjectToWorld, float4(a.pos.xyz, 1)));
            o.uv = a.uv;
            return o;
        }

        half3 Safe(half3 c)
        {
            c = (any(isnan(c)) || any(isinf(c))) ? half3(0, 0, 0) : c;
            return min(max(c, 0), 32);
        }

        half3 Box4(float2 uv, float2 texel)
        {
            float4 d = texel.xyxy * float4(-1, -1, 1, 1);
            return Safe((SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv + d.xy, 0).rgb +
                    SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv + d.zy, 0).rgb +
                    SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv + d.xw, 0).rgb +
                    SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv + d.zw, 0).rgb) * 0.25);
        }
        ENDHLSL

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(V i) : SV_Target
            {
                half4 c = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, i.uv, 0);
                c.rgb = Safe(c.rgb); c.a = saturate(c.a);
                float R = c.a * _QS_DofPx.x;
                UNITY_BRANCH if (R < 0.5) return c;
                half3 acc = c.rgb; half wsum = 1;
                int N = _QS_DofPx.z > 0 ? (int)_QS_DofPx.z : 48;
                float2 px = i.uv * _MainTex_TexelSize.zw;
                float rot = frac(52.9829189 * frac(dot(px, float2(0.06711056, 0.00583715)))) * 6.2831853;
                UNITY_LOOP for (int k = 0; k < N; k++)
                {
                    float r = sqrt((k + 0.5) / N) * R;
                    float th = k * 2.39996323 + rot;
                    float2 o = float2(cos(th), sin(th)) * r * _MainTex_TexelSize.xy;
                    half4 s = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, i.uv + o, 0);
                    s.rgb = Safe(s.rgb);
                    half w = saturate(saturate(s.a) * _QS_DofPx.x - r + 1.0);
                    half hl = max(s.r, max(s.g, s.b));
                    w *= 1.0 + min(_QS_DofPx.y * 2.0 * hl * hl * hl, 3.0) * s.a;
                    acc += s.rgb * w; wsum += w;
                }
                return half4(acc / wsum, c.a);
            }
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(V i) : SV_Target
            {
                half3 c = Box4(i.uv, _MainTex_TexelSize.xy);
                half br = max(c.r, max(c.g, c.b));
                half knee = max(_QS_Bloom.z, 1e-4);
                half soft = clamp(br - _QS_Bloom.y + knee, 0, 2 * knee);
                soft = soft * soft / (4 * knee + 1e-4);
                half contrib = max(soft, br - _QS_Bloom.y) / max(br, 1e-4);
                return half4(c * contrib, 1);
            }
            ENDHLSL
        }

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(V i) : SV_Target { return half4(Box4(i.uv, _MainTex_TexelSize.xy), 1); }
            ENDHLSL
        }

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(V i) : SV_Target
            {
                float4 d = _QS_BloomLow_TexelSize.xyxy * float4(1, 1, -1, 0);
                half3 s;
                s  = SAMPLE_TEXTURE2D_LOD(_QS_BloomLow, sampler_QS_BloomLow, i.uv - d.xy, 0).rgb;
                s += SAMPLE_TEXTURE2D_LOD(_QS_BloomLow, sampler_QS_BloomLow, i.uv - d.wy, 0).rgb * 2;
                s += SAMPLE_TEXTURE2D_LOD(_QS_BloomLow, sampler_QS_BloomLow, i.uv - d.zy, 0).rgb;
                s += SAMPLE_TEXTURE2D_LOD(_QS_BloomLow, sampler_QS_BloomLow, i.uv + d.zw, 0).rgb * 2;
                s += SAMPLE_TEXTURE2D_LOD(_QS_BloomLow, sampler_QS_BloomLow, i.uv, 0).rgb * 4;
                s += SAMPLE_TEXTURE2D_LOD(_QS_BloomLow, sampler_QS_BloomLow, i.uv + d.xw, 0).rgb * 2;
                s += SAMPLE_TEXTURE2D_LOD(_QS_BloomLow, sampler_QS_BloomLow, i.uv + d.zy, 0).rgb;
                s += SAMPLE_TEXTURE2D_LOD(_QS_BloomLow, sampler_QS_BloomLow, i.uv + d.wy, 0).rgb * 2;
                s += SAMPLE_TEXTURE2D_LOD(_QS_BloomLow, sampler_QS_BloomLow, i.uv + d.xy, 0).rgb;
                s *= 1.0 / 16;
                half3 high = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, i.uv, 0).rgb;
                return half4(high + s * _QS_Bloom.w, 1);
            }
            ENDHLSL
        }

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4 _QS_SS;
            // Photos and videos: smooths stair-steps along edges and brings fine detail back out. _QS_SS.w = on, _QS_SS.yz = one pixel.
            half Lum(half3 c) { half l = dot(Safe(c), half3(0.3, 0.6, 0.1)); return sqrt(l / (1 + l)); }
            half3 Tap(float2 uv) { return SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv, 0).rgb; }
            half3 Crisp(float2 uv)
            {
                float2 px = _QS_SS.yz;
                half3 m = Safe(Tap(uv)), a = Safe(Tap(uv + px * float2(-1, -1))), b = Safe(Tap(uv + px * float2(1, -1))),
                      d = Safe(Tap(uv + px * float2(-1, 1))), e = Safe(Tap(uv + px * float2(1, 1)));
                half lm = Lum(m), la = Lum(a), lb = Lum(b), ld = Lum(d), le = Lum(e);
                half lo = min(lm, min(min(la, lb), min(ld, le))), hi = max(lm, max(max(la, lb), max(ld, le)));
                if (hi - lo < max(0.04, hi * 0.11))
                {
                    // No edge here: a little sharper, never past what is around it.
                    half3 s = m + (m - (a + b + d + e) * 0.25) * 0.6;
                    return clamp(s, min(m, min(min(a, b), min(d, e))), max(m, max(max(a, b), max(d, e))));
                }
                float2 dir = float2(-((la + lb) - (ld + le)), (la + ld) - (lb + le));
                float small = 1 / (min(abs(dir.x), abs(dir.y)) + max((la + lb + ld + le) * 0.03125, 0.0078));
                dir = clamp(dir * small, -6, 6) * px;
                half3 r1 = (Safe(Tap(uv - dir * 0.16667)) + Safe(Tap(uv + dir * 0.16667))) * 0.5;
                half3 r2 = r1 * 0.5 + (Safe(Tap(uv - dir * 0.5)) + Safe(Tap(uv + dir * 0.5))) * 0.25;
                half l2 = Lum(r2);
                return l2 < lo || l2 > hi ? r1 : r2;
            }

            half3 FetchPost(float2 uv)
            {
                half3 c;
                UNITY_BRANCH if (_QS_SS.w > 0) c = Crisp(uv);
                else
                UNITY_BRANCH if (_QS_SS.x > 0)
                {
                    c = (SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv + float2(-_QS_SS.y, -_QS_SS.z), 0).rgb +
                         SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv + float2( _QS_SS.y, -_QS_SS.z), 0).rgb +
                         SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv + float2(-_QS_SS.y,  _QS_SS.z), 0).rgb +
                         SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv + float2( _QS_SS.y,  _QS_SS.z), 0).rgb) * 0.25;
                }
                else c = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv, 0).rgb;
                c = Safe(c);
                UNITY_BRANCH if (_QS_God.x > 0)
                    c += SAMPLE_TEXTURE2D_LOD(_QS_GodTex, sampler_QS_GodTex, uv, 0).rgb * _QS_God.x;
                UNITY_BRANCH if (_QS_Bloom.x > 0 || _QS_Flare.x > 0)
                {
                    half3 glow = SAMPLE_TEXTURE2D_LOD(_QS_BloomTex, sampler_QS_BloomTex, uv, 0).rgb;
                    half3 add = glow * _QS_Bloom.x * _QS_BloomTint.rgb;
                    UNITY_BRANCH if (_QS_Flare.x > 0)
                    {
                        half3 flare = SAMPLE_TEXTURE2D_LOD(_QS_FlareTex, sampler_QS_FlareTex, uv, 0).rgb * _QS_Flare.x;
                        add += flare;
                        UNITY_BRANCH if (_QS_Dirt.x > 0)
                            // Dirt only lights up when something really bright is in the shot.
                            add += flare * SAMPLE_TEXTURE2D_LOD(_QS_DirtTex, sampler_QS_DirtTex, uv, 0).r * _QS_Dirt.x * 6 * smoothstep(0.03, 0.18, max(flare.r, max(flare.g, flare.b)) );
                    }
                    c += add;
                }
                return c;
            }
            #define QS_FETCH(uv) FetchPost(uv)
            #include "QSEffects.hlsl"
            half4 Frag(V i) : SV_Target { return half4(QSStack(i.uv, i.pos.xy), 1); }
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(V i) : SV_Target
            {
                half4 c = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, i.uv, 0);
                float R = c.a * _QS_DofPx.x;
                UNITY_BRANCH if (R < 1.5) return c;
                float2 t = _MainTex_TexelSize.xy * clamp(R * 0.18, 0.75, 2.5);
                half3 s = c.rgb * 4;
                s += (SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, i.uv + float2(t.x, 0), 0).rgb +
                      SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, i.uv - float2(t.x, 0), 0).rgb +
                      SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, i.uv + float2(0, t.y), 0).rgb +
                      SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, i.uv - float2(0, t.y), 0).rgb) * 2;
                s += SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, i.uv + t, 0).rgb +
                     SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, i.uv - t, 0).rgb +
                     SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, i.uv + float2(t.x, -t.y), 0).rgb +
                     SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, i.uv + float2(-t.x, t.y), 0).rgb;
                return half4(lerp(c.rgb, s / 16, saturate((R - 1.5) / 3)), c.a);
            }
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half3 Hot(half3 c) { half b = dot(c, half3(0.333, 0.333, 0.333)); return c * saturate(b * 2.5 - 0.25); }
            half3 Fringe(float2 uv, float2 dir)
            {
                float2 o = dir * _QS_Flare.w * 0.012;
                return Hot(half3(SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv + o, 0).r,
                                 SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv, 0).g,
                                 SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv - o, 0).b));
            }
            half4 Frag(V i) : SV_Target
            {
                float2 uv = 1 - i.uv;
                float2 toC = (0.5 - uv) * _QS_Flare.y;
                float2 dir = normalize(0.5 - uv + 1e-5);
                half3 acc = 0;
                const half3 tints[5] = { half3(1.0, 0.75, 0.45), half3(0.55, 0.8, 1.0), half3(0.85, 0.55, 1.0), half3(0.6, 1.0, 0.7), half3(1.0, 0.9, 0.7) };
                [unroll] for (int k = 0; k < 5; k++)
                {
                    float2 o = frac(uv + toC * (k + 1) * 0.9);
                    half w = pow(saturate(1 - length(0.5 - o) / 0.707), 6);
                    acc += Fringe(o, dir) * w * tints[k];
                }
                float2 hv = dir * 0.42;
                float2 ho = frac(uv + hv);
                half hw = pow(saturate(1 - length(0.5 - ho) / 0.6), 8);
                acc += Fringe(ho, dir) * hw * _QS_Flare.z * 0.3 * half3(1.0, 0.85, 0.7);
                return half4(Safe(acc), 1);
            }
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(V i) : SV_Target
            {
                float2 d = (_QS_Sun.xy - i.uv) * (_QS_God.y / 24.0);
                float2 p = i.uv;
                half3 acc = 0; half w = 1;
                [unroll] for (int k = 0; k < 24; k++)
                {
                    half3 s = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, p, 0).rgb;
                    acc += s * w;
                    w *= 0.93; p += d;
                }
                return half4(Safe(acc * (_QS_Sun.z / 24.0) * 2.5), 1);
            }
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(V i) : SV_Target
            {
                half3 c = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, i.uv, 0).rgb;
                half3 p = SAMPLE_TEXTURE2D_LOD(_QS_PrevTex, sampler_QS_PrevTex, i.uv, 0).rgb;
                return half4(Safe(lerp(c, p, _QS_MotionBlur)), 1);
            }
            ENDHLSL
        }
        // Timestamp: drawn onto the finished picture, after every blur and effect, so it is always sharp.
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ColorMask RGB
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4 _QS_StSize;   // xy: picture size in pixels, z: 1 = the picture lies on its side (vertical video), w: letter height in pixels
            float4x4 _QS_StA, _QS_StB, _QS_StC; // 2 lines of 24 letters (numbers into the letter sheet, 0 = empty)
            half4 Frag(V i) : SV_Target
            {
                float2 size = _QS_StSize.z > 0.5 ? _QS_StSize.yx : _QS_StSize.xy;
                float2 px = _QS_StSize.z > 0.5 ? float2((1 - i.uv.y) * size.x, i.uv.x * size.y) : i.uv * size;
                float h = _QS_StSize.w, w = h * 0.58;
                float2 f = (size - h * 0.9 - px) / float2(w, h); // letters counted from the top right corner
                int2 c = (int2)floor(f);
                if (any(f < 0) || c.x >= 24 || c.y >= 2) return 0;
                int at = c.y * 24 + 23 - c.x, e = at & 15;
                float4x4 m = at < 16 ? _QS_StA : at < 32 ? _QS_StB : _QS_StC;
                int g = (int)(m[e >> 2][e & 3] + 0.5);
                if (g <= 0) return 0;
                float2 in1 = 1 - frac(f);
                float2 uv = (float2(g & 7, 2 - (g >> 3)) + in1) / float2(8, 3);
                half2 a = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv, max(0, log2(64 / h))).rg;
                return half4(a.rrr / max(max(a.r, a.g * 0.75), 1e-3), max(a.r, a.g * 0.75));
            }
            ENDHLSL
        }
        // Camera overlays with writing on them (bodycam, GoPro). First the fixed picture...
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(V i) : SV_Target { half4 c = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, i.uv, 0); return half4(c.rgb * c.a, c.a); }
            ENDHLSL
        }
        // ...then the name, date and clock on it, once a second...
        Pass
        {
            Blend One OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4x4 _QS_HdA, _QS_HdB, _QS_HdC; // 24 letters (number in the sheet), then the middle of each one
            float4 _QS_HdLine;  // xy: size of the overlay, z: middle of the line, w: letter size / 64
            float4 _QS_HdFont, _QS_HdCol; // which channel of the sheet, colour; _QS_HdCol.w: pixels per unit
            half4 Frag(V i) : SV_Target
            {
                float2 p = float2(i.uv.x, 1 - i.uv.y) * _QS_HdLine.xy; float s = _QS_HdLine.w;
                float ly = (p.y - _QS_HdLine.z) / (80 * s) + 0.5;
                if (ly <= 0 || ly >= 1) return 0;
                float lod = max(0, log2(1 / (s * _QS_HdCol.w))); half cov = 0;
                UNITY_LOOP for (int k = 0; k < 24; k++)
                {
                    int at = 24 + k; float4x4 xs = at < 32 ? _QS_HdB : _QS_HdC;
                    int g = (int)((k < 16 ? _QS_HdA : _QS_HdB)[(k & 15) >> 2][k & 3] + 0.5);
                    float lx = (p.x - xs[(at & 15) >> 2][at & 3]) / (64 * s) + 0.5;
                    if (g <= 0 || lx <= 0 || lx >= 1) continue;
                    float2 uv = float2(((g & 15) + lx) / 16, 1 - ((g >> 4) + ly) / 6);
                    cov = max(cov, dot(SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv, lod).rgb, _QS_HdFont.xyz));
                }
                return half4(_QS_HdCol.rgb * cov, cov);
            }
            ENDHLSL
        }
        // ...and the whole thing onto every finished picture of the camera.
        Pass
        {
            Blend One OneMinusSrcAlpha
            ColorMask RGB
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4 _QS_StSize;   // as above
            float4 _QS_HdPlace;  // xy: size of the overlay, z: picture pixels per unit, w: 1 = top right, 0 = top left
            float4 _QS_HdDot;    // the blinking light. xy: middle, z: radius (0 = none), w: how bright now
            float4 _QS_HdEdge;   // xy: gap to the edges, z: overlay pixels per unit
            half4 Frag(V i) : SV_Target
            {
                float2 size = _QS_StSize.z > 0.5 ? _QS_StSize.yx : _QS_StSize.xy;
                float2 px = _QS_StSize.z > 0.5 ? float2((1 - i.uv.y) * size.x, i.uv.x * size.y) : i.uv * size;
                float2 p = float2(_QS_HdPlace.w > 0.5 ? px.x - (size.x - _QS_HdEdge.x - _QS_HdPlace.x * _QS_HdPlace.z) : px.x - _QS_HdEdge.x, size.y - _QS_HdEdge.y - px.y) / _QS_HdPlace.z;
                if (any(p < 0) || any(p > _QS_HdPlace.xy)) return 0;
                half4 c = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, float2(p.x, _QS_HdPlace.y - p.y) / _QS_HdPlace.xy, max(0, log2(_QS_HdEdge.z / _QS_HdPlace.z)));
                UNITY_BRANCH if (_QS_HdDot.z > 0)
                {
                    float d = length(p - _QS_HdDot.xy) - _QS_HdDot.z;
                    half a = max(saturate(0.5 - d * _QS_HdPlace.z), 0.55 * exp(-max(d, 0) * 0.45) * step(d, 8)) * _QS_HdDot.w;
                    c = half4(half3(1, 0.176, 0.176) * a, a) + c * (1 - a);
                }
                return half4(SRGBToLinear(saturate(c.rgb / max(c.a, 1e-3))) * c.a, c.a);
            }
            ENDHLSL
        }
        // 13: the clouds, as one picture of the whole sky. Only drawn again when they moved, so a pixel of sky costs one texture read, not twelve.
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            TEXTURE2D(_QS_NoiseTex); SAMPLER(sampler_QS_NoiseTex);
            float4 _QS_Cloud; // x: amount 0..1, yz: wind offset
            float N(float2 p, float lod) { return SAMPLE_TEXTURE2D_LOD(_QS_NoiseTex, sampler_QS_NoiseTex, p, lod).r; }
            half4 Frag(V i) : SV_Target
            {
                float2 q = i.uv * 2 - 1; float r = min(dot(q, q), 1);
                float3 dir = float3(q.x * 2, 1 - r, q.y * 2) / (1 + r);
                half acc = 0, left = 1;
                float lod = max(0, -log2(dir.y + 0.12) * 1.2);
                half cut = lerp(0.68, 0.36, _QS_Cloud.x);
                // Six thin slices stacked up the sky, each shifted a little by perspective: reads as thick clouds.
                UNITY_LOOP for (int k = 0; k < 6; k++)
                {
                    float h = (k + 0.5) / 6.0;
                    float2 p = dir.xz / (dir.y + 0.12) * (0.16 + h * 0.028);
                    half d = N(p + _QS_Cloud.yz, lod) * 0.68 + N(p * 3.1 + _QS_Cloud.yz * 1.7, lod + 1.5) * 0.32;
                    half a = saturate((d - cut - abs(h - 0.4) * 0.12) * 5) * 0.5;
                    acc += lerp(0.6, 1.05, h) * (a * left);
                    left *= 1 - a;
                }
                return half4(acc / 1.05, left, 0, 1);
            }
            ENDHLSL
        }
    }
}
