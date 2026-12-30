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
        float4 _QS_Bloom; // x: 1 = there is glow, yz: where the preset's lens flare starts, and how gently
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

        float4 _QS_Rect; // optional sub-rect (u0, v0, u1, v1) for corner HUD/stamp passes; z <= x draws full screen
        struct A { float4 pos : POSITION; float2 uv : TEXCOORD0; };
        struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
        V Vert(A a)
        {
            V o;
            o.pos = mul(unity_MatrixVP, mul(unity_ObjectToWorld, float4(a.pos.xyz, 1)));
            o.uv = a.uv;
            return o;
        }
        V VertRect(A a)
        {
            V o;
            bool sub = _QS_Rect.z > _QS_Rect.x;
            float2 xy = sub ? lerp(_QS_Rect.xy, _QS_Rect.zw, a.pos.xy) : a.pos.xy;
            o.pos = mul(unity_MatrixVP, mul(unity_ObjectToWorld, float4(xy, a.pos.z, 1)));
            o.uv = sub ? lerp(_QS_Rect.xy, _QS_Rect.zw, a.uv) : a.uv;
            return o;
        }

        // The small copies of the shadow maps (14, 15, 17, 18, 22, 23): the whole picture as one triangle, and the dots of the map read one by one, by number.
        // Two things to know about the Quest here. A loop that runs longer for some dots than for others never ended there: the graphics chip hung, and the game
        // was down to 1 fps after that. So: loops only as long as the same for everyone, everything else written out (UNITY_UNROLL).
        // And reading every single dot of a shadow map costs 3 ms. One in five does: 0, 2, 4, 1, 3 to the side from row to row. Every dot is then either read
        // or right next to one that is, so nothing three dots wide, and no line five dots long, is ever missed.
        TEXTURE2D(_QS_TileFrom);
        // (In a small map, up to 8 dots per square, every dot.)
        #define QS_FIFTH(x, y, n) for (int y = 0, x##0 = 0; y < n; y++, x##0 = n < 9 ? 0 : x##0 > 2 ? x##0 - 3 : x##0 + 2) UNITY_LOOP for (int x = x##0; x < n; x += n < 9 ? 1 : 5)
        struct VA { float4 pos : SV_POSITION; };
        VA VertAll(uint id : SV_VertexID) { VA o; o.pos = float4(float2((id << 1) & 2, id & 2) * 2 - 1, UNITY_NEAR_CLIP_VALUE, 1); return o; }

        half3 Safe(half3 c)
        {
            c = (any(isnan(c)) || any(isinf(c))) ? half3(0, 0, 0) : c;
            return min(max(c, 0), 32);
        }

        #define QSG_A(uv) Safe(SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv, 0).rgb)
        #define QSG_B(uv) SAMPLE_TEXTURE2D_LOD(_QS_BloomLow, sampler_QS_BloomLow, uv, 0).rgb
        #include "QSGlowSteps.hlsl"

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
            half4 Frag(V i) : SV_Target { return half4(QSGlowUp(i.uv), 1); } // glow: back up, one size at a time (see QSGlowSteps)
            ENDHLSL
        }

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_local_fragment _ QS_PLAIN QS_PLAIN_FX
            float4 _QS_SS;
            float4 _QS_Grade2; // x: 1 = fuse MatchPreview second grade, y: exposure, z: lift, w: vivid
            TEXTURE2D(_QS_DofTex); SAMPLER(sampler_QS_DofTex); // videos: the blurred picture (pass 16), half as big
            float _QS_DofMix; // how many pixels wide the blur gets at most, 0 = not used
            // Photos and videos: smooths stair-steps along edges and brings fine detail back out. _QS_SS.w = on, _QS_SS.yz = one pixel.
            // Prepass already clamps _MainTex to finite [0, 32], so per-tap NaN/Inf checks are skipped; FastClamp guards bilinear overshoot.
            half3 FastClamp(half3 c) { return min(max(c, 0.0h), 32.0h); }
            half Lum(half3 c) { half l = dot(c, half3(0.3h, 0.6h, 0.1h)); return l > 0.0h ? l * rsqrt(l * (1.0h + l)) : 0.0h; }
            half3 Tap(float2 uv) { return FastClamp(SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv, 0).rgb); }
            half3 Crisp(float2 uv, half3 m)
            {
                float2 px = _QS_SS.yz;
                half3 a = Tap(uv + px * float2(-1, -1)), b = Tap(uv + px * float2(1, -1)),
                      d = Tap(uv + px * float2(-1, 1)), e = Tap(uv + px * float2(1, 1));
                half lm = Lum(m), la = Lum(a), lb = Lum(b), ld = Lum(d), le = Lum(e);
                half lo = min(lm, min(min(la, lb), min(ld, le))), hi = max(lm, max(max(la, lb), max(ld, le)));
                if (hi - lo < max(0.04h, hi * 0.11h))
                {
                    // No edge here: a little sharper, never past what is around it.
                    half3 s = m + (m - (a + b + d + e) * 0.25h) * 0.6h;
                    return clamp(s, min(m, min(min(a, b), min(d, e))), max(m, max(max(a, b), max(d, e))));
                }
                float2 dir = float2(-((la + lb) - (ld + le)), (la + ld) - (lb + le));
                float small = 1.0 / (min(abs(dir.x), abs(dir.y)) + max((la + lb + ld + le) * 0.03125, 0.0078));
                dir = clamp(dir * small, -6.0, 6.0) * px;
                half3 r1 = (Tap(uv - dir * 0.16667) + Tap(uv + dir * 0.16667)) * 0.5h;
                half3 r2 = r1 * 0.5h + (Tap(uv - dir * 0.5) + Tap(uv + dir * 0.5)) * 0.25h;
                half l2 = Lum(r2);
                return l2 < lo || l2 > hi ? r1 : r2;
            }

            half3 Blurred(half3 c, half coc, float2 uv)
            {
                half far = smoothstep(0.6h, 2.4h, saturate(coc) * (half)_QS_DofMix);
                UNITY_BRANCH if (far > 0.0h) c = lerp(c, SAMPLE_TEXTURE2D_LOD(_QS_DofTex, sampler_QS_DofTex, uv, 0).rgb, far);
                return c;
            }
            // The pixels around it, for sharpening: without edge smoothing and glow, or a video did all of that five times for every pixel.
            half3 FetchNear(float2 uv)
            {
                half4 c = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv, 0); c.rgb = FastClamp(c.rgb);
                UNITY_BRANCH if (_QS_DofMix > 0) c.rgb = Blurred(c.rgb, c.a, uv);
                return c.rgb;
            }
            static half qsPostFar;
            // Reads the center pixel (and half-res DoF once, when blurred) for both baseC and mainC, skipping Crisp when fully blurred (far == 1).
            void FetchPair(float2 uv, out half3 baseC, out half3 mainC)
            {
                half4 m4 = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv, 0);
                half3 m = Safe(m4.rgb);
                half far = 0.0h;
                half3 dofC = 0.0h;
                baseC = m;
                UNITY_BRANCH if (_QS_DofMix > 0)
                {
                    far = smoothstep(0.6h, 2.4h, saturate(m4.a) * (half)_QS_DofMix);
                    UNITY_BRANCH if (far > 0.0h)
                    {
                        dofC = SAMPLE_TEXTURE2D_LOD(_QS_DofTex, sampler_QS_DofTex, uv, 0).rgb;
                        baseC = lerp(m, dofC, far);
                    }
                }
                qsPostFar = far;
                half3 c;
                UNITY_BRANCH if (far >= 1.0h) c = dofC;
                else
                {
                    UNITY_BRANCH if (_QS_SS.w > 0) c = Crisp(uv, m);
                    else
                    UNITY_BRANCH if (_QS_SS.x > 0)
                    {
                        c = Safe((SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv + float2(-_QS_SS.y, -_QS_SS.z), 0).rgb +
                                  SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv + float2( _QS_SS.y, -_QS_SS.z), 0).rgb +
                                  SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv + float2(-_QS_SS.y,  _QS_SS.z), 0).rgb +
                                  SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv + float2( _QS_SS.y,  _QS_SS.z), 0).rgb) * 0.25h);
                    }
                    else c = m;
                    UNITY_BRANCH if (far > 0.0h) c = lerp(c, dofC, far);
                }
                UNITY_BRANCH if (_QS_God.x > 0)
                    c += SAMPLE_TEXTURE2D_LOD(_QS_GodTex, sampler_QS_GodTex, uv, 0).rgb * (half)_QS_God.x;
                UNITY_BRANCH if (_QS_Bloom.x > 0) c += saturate(1.0h - c) * SAMPLE_TEXTURE2D_LOD(_QS_BloomTex, sampler_QS_BloomTex, uv, 0).rgb;
                UNITY_BRANCH if (_QS_Flare.x > 0)
                {
                    half3 flare = SAMPLE_TEXTURE2D_LOD(_QS_FlareTex, sampler_QS_FlareTex, uv, 0).rgb * (half)_QS_Flare.x;
                    c += flare;
                    UNITY_BRANCH if (_QS_Dirt.x > 0)
                        // Dirt only lights up when something really bright is in the shot.
                        c += flare * SAMPLE_TEXTURE2D_LOD(_QS_DirtTex, sampler_QS_DirtTex, uv, 0).r * (half)_QS_Dirt.x * 6.0h * smoothstep(0.03h, 0.18h, max(flare.r, max(flare.g, flare.b)));
                }
                mainC = c;
            }
            half3 FetchPost(float2 uv) { half3 b, m; FetchPair(uv, b, m); return m; }
            #define QS_FETCH(uv) FetchNear(uv)
            #define QS_FETCH_WHOLE(uv) FetchPost(uv)
            #define QS_FETCH_PAIR(uv, baseC, mainC) half3 baseC, mainC; FetchPair(uv, baseC, mainC)
            #define QS_SHARPEN_SKIP (qsPostFar >= 1.0h)
            #define QS_GRADE2 1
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
            #pragma vertex VertRect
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
            #pragma vertex VertRect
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
        // 14: a shadow map boiled down: the nearest (r) and furthest (g) thing in every square of it...
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex VertAll
            #pragma fragment Frag
            float4 _QS_TileP; // xy: squares, z: pixels of the map in one (each way), w: 1 = two maps side by side, the left one closer up
            float4 Frag(VA i) : SV_Target
            {
                int n = (int)(_QS_TileP.z + 0.5); int2 b = int2(i.pos.xy) * n; float lo = 1000, hi = -1000;
                UNITY_LOOP QS_FIFTH(x, y, n)
                    {
                        float d = LOAD_TEXTURE2D_LOD(_QS_TileFrom, b + int2(x, y), 0).r;
                        lo = min(lo, d); hi = max(hi, d);
                    }
                return float4(lo, hi, 0, 1);
            }
            ENDHLSL
        }
        // 15: ...and around it, as far as a shadow's edge is ever read from there (two squares in the close-up map, one elsewhere).
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex VertAll
            #pragma fragment Frag
            float4 _QS_TileP;
            float4 Frag(VA i) : SV_Target
            {
                int2 at = int2(i.pos.xy), size = int2(_QS_TileP.xy + 0.5); bool two = _QS_TileP.w > 0.5, left = two && at.x < size.x / 2;
                int x0 = two && !left ? size.x / 2 : 0, x1 = left ? size.x / 2 - 1 : size.x - 1, r = left ? 2 : 1; float lo = 1000, hi = -1000;
                UNITY_UNROLL for (int y = -2; y <= 2; y++)
                    UNITY_UNROLL for (int x = -2; x <= 2; x++)
                    {
                        int2 p = at + clamp(int2(x, y), -r, r);
                        float2 d = LOAD_TEXTURE2D_LOD(_QS_TileFrom, int2(clamp(p.x, x0, x1), clamp(p.y, 0, size.y - 1)), 0).rg;
                        lo = min(lo, d.x); hi = max(hi, d.y);
                    }
                return float4(lo, hi, 0, 1);
            }
            ENDHLSL
        }
        // 16: depth of field for videos and the camera's screen, at half the size: something blurred has no fine detail to lose. Only what is
        // blurred comes from here, the last pass takes everything sharp from the full picture.
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(V i) : SV_Target
            {
                // The four pixels under this one. Next to an edge the blurred ones count, so nothing sharp leaks into the blur.
                // Prepass already guarantees finite [0, 32] in _MainTex, avoiding 26 per-tap isnan/isinf checks; Safe() runs once on output.
                float2 t = _MainTex_TexelSize.xy; half3 acc = 0; half wsum = 0, coc = 0;
                UNITY_UNROLL for (int q = 0; q < 4; q++)
                {
                    half4 s = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, i.uv + (float2(q & 1, q >> 1) - 0.5) * t, 0);
                    half a = saturate(s.a), w = a + 0.004h; acc += min(max(s.rgb, 0.0h), 32.0h) * w; wsum += w; coc = max(coc, a);
                }
                acc /= wsum;
                half dofPx = (half)_QS_DofPx.x;
                half R = coc * dofPx;
                UNITY_BRANCH if (R < 0.5h) return half4(Safe(acc), coc);
                wsum = 1.0h; int nMax = (int)_QS_DofPx.z;
                // Adaptive tap count by blur disc radius: tiny discs (<2.5 px) are covered cleanly in 8 taps, medium (<6 px) in 14, wide keep full N.
                int N = R < 2.5h ? min(nMax, 8) : R < 6.0h ? min(nMax, 14) : nMax;
                float invN = 1.0 / max((float)N, 1.0);
                float2 rStep = t * (float)R;
                half bokeh2 = (half)(_QS_DofPx.y * 2.0);
                float rot = frac(52.9829189 * frac(dot(floor(i.pos.xy), float2(0.06711056, 0.00583715)))) * 6.2831853;
                float2 dir; sincos(rot, dir.y, dir.x);
                UNITY_LOOP for (int k = 0; k < N; k++)
                {
                    float rn = sqrt(((float)k + 0.5) * invN);
                    half4 s = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, i.uv + dir * (rn * rStep), 0);
                    dir = float2(dir.x * -0.73736888 - dir.y * 0.67549029, dir.x * 0.67549029 + dir.y * -0.73736888); // on by the golden angle
                    s.rgb = min(max(s.rgb, 0.0h), 32.0h); s.a = saturate(s.a);
                    half w = saturate(s.a * dofPx - (half)rn * R + 1.0h), hl = max(s.r, max(s.g, s.b));
                    w *= 1.0h + min(bokeh2 * hl * hl * hl, 3.0h) * s.a;
                    acc += s.rgb * w; wsum += w;
                }
                return half4(Safe(acc / wsum), coc);
            }
            ENDHLSL
        }
        // 17: like 14, for the map that is kept packed: b, a = how far this square was moved.
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex VertAll
            #pragma fragment Frag
            float4 _QS_TileP, _QS_TileA; // A: xy: size of the packed map, z: how many areas it has, w: 1 = not packed at all, every square is where it belongs
            // 16 areas: first square and last square + 1 (G), how far it was moved (M). Single values: a list can't be handed over on the headset.
            #define QS_AREAS(F) F(0) F(1) F(2) F(3) F(4) F(5) F(6) F(7) F(8) F(9) F(10) F(11) F(12) F(13) F(14) F(15)
            #define QS_AREA_IS(k) float4 _QS_TileG##k, _QS_TileM##k;
            #define QS_AREA_IN(k) if (k < _QS_TileA.z && at.x >= _QS_TileG##k.x && at.y >= _QS_TileG##k.y && at.x < _QS_TileG##k.z && at.y < _QS_TileG##k.w) { m = _QS_TileM##k.xy; found = true; }
            QS_AREAS(QS_AREA_IS)
            float4 Frag(VA i) : SV_Target
            {
                float2 at = floor(i.pos.xy), m = 0; bool found = _QS_TileA.w > 0.5;
                QS_AREAS(QS_AREA_IN)
                UNITY_BRANCH if (!found) return float4(1000, 1000, 0, 0);
                // Read from the copy that 25 made: up to 8x8 of its pixels are one square, and all of them are asked for at once.
                float n = floor(_QS_TileP.z + 0.5), lo = 1000, hi = -1000; int2 b = int2((at + m) * n);
                UNITY_UNROLL for (int y = 0; y < 8; y++)
                    UNITY_UNROLL for (int x = 0; x < 8; x++)
                    {
                        float2 d = LOAD_TEXTURE2D_LOD(_QS_TileFrom, b + int2(floor((float2(x, y) + 0.5) * n * 0.125)), 0).rg;
                        lo = min(lo, d.x); hi = max(hi, d.y);
                    }
                return float4(lo, hi, m);
            }
            ENDHLSL
        }
        // 18: like 15, and the square's own shift stays.
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex VertAll
            #pragma fragment Frag
            float4 _QS_TileP;
            float4 Frag(VA i) : SV_Target
            {
                int2 at = int2(i.pos.xy), size = int2(_QS_TileP.xy + 0.5); bool left = at.x < size.x / 2;
                int x0 = left ? 0 : size.x / 2, x1 = left ? size.x / 2 - 1 : size.x - 1, r = left ? 2 : 1; float lo = 1000, hi = -1000;
                UNITY_UNROLL for (int y = -2; y <= 2; y++)
                    UNITY_UNROLL for (int x = -2; x <= 2; x++)
                    {
                        int2 p = at + clamp(int2(x, y), -r, r);
                        float2 d = LOAD_TEXTURE2D_LOD(_QS_TileFrom, int2(clamp(p.x, x0, x1), clamp(p.y, 0, size.y - 1)), 0).rg;
                        lo = min(lo, d.x); hi = max(hi, d.y);
                    }
                return float4(lo, hi, LOAD_TEXTURE2D_LOD(_QS_TileFrom, at, 0).ba);
            }
            ENDHLSL
        }
        // 19 to 21: glow, see QSGlowSteps. The picture straight to a quarter of its size, half of that again (as often as needed), and the result.
        // Pass 3 is the way back up in between.
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(V i) : SV_Target { return half4(QSGlowFirst(i.uv), 1); }
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(V i) : SV_Target { return half4(QSGlowDown(i.uv), 1); }
            ENDHLSL
        }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(V i) : SV_Target { return half4(QSGlowLast(i.uv), 1); }
            ENDHLSL
        }
        // 22: the flat surface that fits each square of the wall map best (x: its middle, yz: how it runs, per square), and how far anything there sticks out
        // in front of it (w, below 0). Empty spots don't count.
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex VertAll
            #pragma fragment Frag
            float4 _QS_TileP;
            float4 Frag(VA i) : SV_Target
            {
                int n = (int)(_QS_TileP.z + 0.5); int2 b = int2(i.pos.xy) * n;
                float all = 0, sd = 0, d0 = 0, xx = 0, xy = 0, yy = 0, xd = 0, yd = 0; float2 m = 0;
                UNITY_LOOP QS_FIFTH(x, y, n)
                {
                    float2 p = (float2(x, y) + 0.5) / n - 0.5; float d = LOAD_TEXTURE2D_LOD(_QS_TileFrom, b + int2(x, y), 0).r;
                    float ok = d > 500 ? 0 : 1; d0 = ok > 0 && all < 1 ? d : d0; p *= ok; d = (d - d0) * ok; all += ok; sd += d; m += p; xx += p.x * p.x; xy += p.x * p.y; yy += p.y * p.y; xd += p.x * d; yd += p.y * d;
                }
                if (all < 1) return float4(0, 0, 0, 5000); // nothing at all in here: nothing sticks out
                m /= all; sd /= all; xx = xx / all - m.x * m.x; yy = yy / all - m.y * m.y; xy = xy / all - m.x * m.y; xd = xd / all - m.x * sd; yd = yd / all - m.y * sd;
                float det = xx * yy - xy * xy; float2 g = det > 1e-7 ? float2(xd * yy - yd * xy, yd * xx - xd * xy) / det : 0;
                float c = d0 + sd - dot(g, m), lo = 1000;
                UNITY_LOOP QS_FIFTH(u, v, n)
                {
                    float d = LOAD_TEXTURE2D_LOD(_QS_TileFrom, b + int2(u, v), 0).r;
                    lo = d > 500 ? lo : min(lo, d - c - dot(g, (float2(u, v) + 0.5) / n - 0.5));
                }
                return float4(c, g, lo);
            }
            ENDHLSL
        }
        // 23: the same, looking at the squares around it too: a shadow's soft edge is read from there as well.
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex VertAll
            #pragma fragment Frag
            float4 _QS_TileP;
            float4 Frag(VA i) : SV_Target
            {
                int2 at = int2(i.pos.xy), size = int2(_QS_TileP.xy + 0.5); float4 me = LOAD_TEXTURE2D_LOD(_QS_TileFrom, at, 0); float low = me.w;
                UNITY_UNROLL for (int y = -1; y <= 1; y++)
                    UNITY_UNROLL for (int x = -1; x <= 1; x++)
                    {
                        float2 o = float2(x, y); int2 p = at + int2(x, y), q = clamp(p, 0, size - 1);
                        float4 f = LOAD_TEXTURE2D_LOD(_QS_TileFrom, q, 0);
                        // Two flat surfaces are the furthest apart in a corner.
                        float2 g = f.yz - me.yz; float mid = f.x - me.x - dot(me.yz, o), out_ = mid - 0.5 * (abs(g.x) + abs(g.y)) + f.w;
                        low = any(p != q) || f.w > 1000 ? low : min(low, out_); // (nothing there, or past the rim)
                    }
                return me.w > 1000 ? float4(0, 0, 0, -5000) : float4(me.xyz, low); // -5000: the simple look knows this one
            }
            ENDHLSL
        }
        // 24: like 14, for the small maps: always 4x4 dots, all of them.
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex VertAll
            #pragma fragment Frag
            float4 Frag(VA i) : SV_Target
            {
                int2 b = int2(i.pos.xy) * 4; float lo = 1000, hi = -1000;
                UNITY_UNROLL for (int y = 0; y < 4; y++)
                {
                    float4 d = float4(LOAD_TEXTURE2D_LOD(_QS_TileFrom, b + int2(0, y), 0).r, LOAD_TEXTURE2D_LOD(_QS_TileFrom, b + int2(1, y), 0).r,
                                      LOAD_TEXTURE2D_LOD(_QS_TileFrom, b + int2(2, y), 0).r, LOAD_TEXTURE2D_LOD(_QS_TileFrom, b + int2(3, y), 0).r);
                    lo = min(lo, min(min(d.x, d.y), min(d.z, d.w))); hi = max(hi, max(max(d.x, d.y), max(d.z, d.w)));
                }
                return float4(lo, hi, 0, 1);
            }
            ENDHLSL
        }
        // 25: the start of 17: the nearest and the furthest of 8x8 dots of a big map, one out of every 2x2 (two in every row and every column), all of
        // them read at once. (In one go, with a loop, a map of 2048 took over a millisecond: it waited for each dot before it asked for the next one.)
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex VertAll
            #pragma fragment Frag
            float4 Frag(VA i) : SV_Target
            {
                int2 b = int2(i.pos.xy) * 8; float lo = 1000, hi = -1000;
                UNITY_UNROLL for (int y = 0; y < 4; y++)
                    UNITY_UNROLL for (int x = 0; x < 4; x++)
                    {
                        float d = LOAD_TEXTURE2D_LOD(_QS_TileFrom, b + int2(x * 2 + (y & 1), y * 2 + (x & 1)), 0).r;
                        lo = min(lo, d); hi = max(hi, d);
                    }
                return float4(lo, hi, 0, 1);
            }
            ENDHLSL
        }
        // 26: the same with all 64 of them.
        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex VertAll
            #pragma fragment Frag
            float4 Frag(VA i) : SV_Target
            {
                int2 b = int2(i.pos.xy) * 8; float lo = 1000, hi = -1000;
                UNITY_UNROLL for (int y = 0; y < 8; y++)
                    UNITY_UNROLL for (int x = 0; x < 8; x++)
                    {
                        float d = LOAD_TEXTURE2D_LOD(_QS_TileFrom, b + int2(x, y), 0).r;
                        lo = min(lo, d); hi = max(hi, d);
                    }
                return float4(lo, hi, 0, 1);
            }
            ENDHLSL
        }
        // 27: like 19, for the usual glow power of 2 (4 bilinear corner reads, no pow, no SDR clipping guess).
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(V i) : SV_Target { return half4(QSGlowFirstCam2(i.uv), 1); }
            ENDHLSL
        }
        // 28: fast MatchPreview second-grade pass using the 48^3 3D LUT (replaces full-material GradeAgain when preview screen is in view).
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4 _QS_Grade2; // x: on, y: exposure, z: lift, w: vivid
            float4 _QS_LutParams;
            TEXTURE3D(_QS_Lut3); SAMPLER(sampler_QS_Lut3);
            half4 Frag(V i) : SV_Target
            {
                half3 col = saturate(SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, i.uv, 0).rgb) * (half)_QS_Grade2.y;
                UNITY_BRANCH if (_QS_Grade2.z > 0.001)
                {
                    half3 c = saturate(col); half k = 1.0h - (half)_QS_Grade2.z;
                    col = col + c / (c + k * (1.0h - c) + 1e-5h) - c;
                }
                UNITY_BRANCH if (_QS_LutParams.w > 0)
                    col = SAMPLE_TEXTURE3D_LOD(_QS_Lut3, sampler_QS_Lut3, float3(sqrt(saturate(col))) * (47.0 / 48.0) + 0.5 / 48.0, 0).rgb;
                UNITY_BRANCH if (abs(_QS_Grade2.w) > 0.001)
                {
                    half sl = dot(col, half3(0.299h, 0.587h, 0.114h));
                    col = max(lerp(sl.xxx, col, 1.0h + (half)_QS_Grade2.w), 0.0h);
                }
                return half4(col, 1);
            }
            ENDHLSL
        }
    }
}
