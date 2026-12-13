#ifndef QS_OVERLAY_INCLUDED
#define QS_OVERLAY_INCLUDED
// The overlays (2.0): things on the glass in front of you. Their detail comes from maps grown by tools/overlay-maps.py.
// Included by QSEffects.hlsl after Hash12, VNoise, Tonemap and QS_FETCH exist.
#ifndef QS_OVMID
#define QS_OVMID float2(0.5, 0.5)
#endif
#define QS_KIND(k) (_QS_Overlay.x > k - 0.5 && _QS_Overlay.x < k + 0.5)

// From the middle of your view. Both eyes get the same picture, so it sits still instead of floating at two depths.
float2 OvC(float2 uv)
{
    float2 q = uv - QS_OVMID;
    float a = _QS_SrcTexel.z / max(_QS_SrcTexel.w, 1);
    if (_QS_Overlay.z > 0.5) return q * 1.08;
    return a > 1 ? q * float2(1, rsqrt(a)) : q * float2(sqrt(a), 1); // half way between stretching and cropping
}
half4 OvTex(float2 q)
{
    float2 p = q * (_QS_Overlay.z > 0.5 ? 0.86 : 1) + 0.5;
    p = 1 - abs(1 - abs(p)); // the headset sees a little further than the picture goes: carry on mirrored instead of smearing its edge
    return SAMPLE_TEXTURE2D_LOD(_QS_OvTex, sampler_QS_OvTex, p, 0);
}
half4 OvTile(float2 p) { return SAMPLE_TEXTURE2D_LOD(_QS_OvTile, sampler_QS_OvTile, p, 0); }
half FrostCover(half grown) { return saturate((_QS_Overlay.y * 0.62 + 0.02 - grown) * 7); }

// Glass, ice, drops and water bend what is behind them.
float2 OvBend(float2 uv)
{
    half s = _QS_Overlay.y; float t = _QS_Time.x; float2 q = OvC(uv); float2 d = 0;
    UNITY_BRANCH if (QS_KIND(4)) { half4 o = OvTex(q); d = (o.xy - 0.5) * (0.05 * s * FrostCover(o.a)); }
    UNITY_BRANCH if (QS_KIND(7)) { half4 o = OvTex(q); d = (o.xy - 0.5) * (0.07 * s * o.a); }
    UNITY_BRANCH if (QS_KIND(5)) d = float2(sin(uv.y * 14 + t * 1.6), cos(uv.x * 11 + t * 1.3)) * (_QS_Overlay.z > 0.5 ? 0.0012 : 0.0035) * s;
    UNITY_BRANCH if (QS_KIND(1)) d = (OvTex(q).b - OvTex(q + float2(0.004, 0.003)).b) * 0.012 * s;
    UNITY_BRANCH if (QS_KIND(6) && _QS_Overlay.z < 0.5) // film never sits quite still in the gate (camera only: it would be awful in VR)
    {
        float fr = floor(t * 16);
        d = (float2(Hash12(float2(fr, 1.7)), Hash12(float2(fr, 9.1))) - 0.5) * float2(0.0012, 0.0028) * s;
    }
    return uv + d;
}

half OvLum(half3 c) { return dot(c, half3(0.2126, 0.7152, 0.0722)); }

// Light from around this spot, smeared wide: what dirt, ice and drops on glass pick up.
half3 OvAround(float2 uv, float rad)
{
    half3 g = 0;
    UNITY_UNROLL for (int i = 0; i < 8; i++)
    {
        float a = i * 2.3999632, r = rad * sqrt((i + 0.5) / 8.0);
        g += min(QS_FETCH(saturate(uv + float2(cos(a), sin(a)) * r)), 1.5);
    }
    return Tonemap(max(g / 8, 0) * _QS_Tone.x);
}

half3 OvWar(half3 col, float2 uv, float2 q, half s) // goggles that have seen some things
{
    half4 o = OvTex(q); half lum = OvLum(col);
    half3 g = lerp(lum.xxx, col, 0.52);
    half3 sg = saturate(g); g = lerp(g, sg * sg * (3 - 2 * sg), 0.55);
    g *= lerp(half3(0.86, 0.96, 1.02), half3(1.1, 1.0, 0.82), saturate(lum * 1.8)); // cold shadows, warm light
    half3 near = OvAround(uv, 0.16);
    half dirt = saturate(o.r * (0.7 + 0.5 * s));
    g *= 1 - dirt * 0.82;
    g += half3(0.78, 0.66, 0.5) * near * dirt * 0.42;                  // dust lights up when something bright is behind it
    g += near * o.g * 0.55;                                            // so do scratches
    half e = OvTex(q + float2(0.0011, 0.0011)).b;
    g = lerp(g, g * 0.25, o.b * 0.75) + near * (saturate((o.b - e) * 3) * 1.1 + o.b * 0.12); // a crack has a dark and a bright side
    return lerp(col, g, saturate(s * 1.2));
}

half3 OvConcussed(half3 col, float2 q, half s, float t) // tunnel vision, and the blood vessels in your own eyes
{
    float bt = frac(t * 1.05); half rad = length(q), lum = OvLum(col);
    half beat = exp(-bt * 7) + 0.6 * exp(-abs(bt - 0.27) * 16); // lub-dub
    half rim = smoothstep(0.2, 0.62, rad + beat * 0.025);
    half v = OvTex(q * (1 - beat * 0.006)).a;
    half3 g = lerp(lum * half3(1.0, 0.95, 0.93), col, 0.5);
    g = lerp(g, g * half3(0.5, 0.06, 0.05) + half3(0.035, 0.001, 0.001), saturate(v * rim * (0.35 + 0.75 * beat)));
    g = lerp(g, g * half3(0.6, 0.2, 0.17), rim * (0.3 + 0.3 * beat));
    g *= 1 - smoothstep(0.34, 0.74, rad + beat * 0.02) * 0.96;
    return lerp(col, g, s);
}

half3 OvNight(half3 col, float2 uv, float2 q, half s, bool hmd) // an image tube, not a green filter
{
    half rad = length(q);
    half x = OvLum(col) + OvLum(OvAround(uv, 0.05)) * 0.25;
    half gain = pow(saturate(x / (x + 0.16) * 1.12), 1.35);                                        // the tube turns itself up in the dark
    half halo = smoothstep(0.55, 1.0, OvLum(OvAround(uv, 0.028))) * 0.35;     // lights grow round halos
    float2 gp = q * 2.3; float fr = _QS_Time.y;
    half n = OvTile(gp + float2(Hash12(float2(fr, 1)), Hash12(float2(fr, 2)))).b - 0.5;
    half sp = OvTile(gp * 0.83 + float2(Hash12(float2(fr, 5)), Hash12(float2(fr, 8)))).b;
    half v = gain + halo + n * lerp(0.75, 0.22, saturate(gain)) + smoothstep(0.86, 1, sp) * 0.45 * saturate(1 - gain); // more sparkle in the dark
    float2 h = q * 150; h.x += frac(floor(h.y) * 0.5); float2 hc = abs(frac(h) - 0.5);
    v *= 1 - 0.05 * smoothstep(0.3, 0.5, max(hc.x, hc.y));                    // the fibre plate in front of the screen
    half3 g = lerp(half3(0.02, 0.32, 0.05), half3(0.62, 1.0, 0.55), saturate(v)) * max(v, 0);
    g *= 1 - OvTex(q * 0.7 + 0.04).r * 0.35;
    half edge = hmd ? 0.43 : 0.47;
    g *= (1 - smoothstep(edge - 0.035, edge, rad)) * (1 - 0.35 * smoothstep(0.1, edge, rad));
    g += half3(0.02, 0.1, 0.03) * exp(-abs(rad - edge) * 90) * saturate(gain); // light leaking round the rim
    return lerp(col, g, saturate(s * 1.5));
}

half3 OvFrost(half3 col, float2 uv, float2 q, half s) // grown ice feathers
{
    half4 o = OvTex(q); half cover = FrostCover(o.a), lum = OvLum(col);
    half3 cold = lerp(col, lerp(lum.xxx, col, 0.75) * half3(0.86, 0.96, 1.1), s);
    half2 n = o.xy * 2 - 1;
    half3 near = OvAround(uv + n * 0.02, 0.1); half nl = OvLum(near);
    half side = dot(n, half2(0.55, 0.83));
    half3 ice = lerp(near, nl.xxx, 0.45) * half3(0.84, 0.95, 1.06) * (0.62 + 0.75 * o.b + side * 0.75) + nl * half3(0.05, 0.07, 0.09);
    ice += nl * pow(saturate(side * 1.25), 6) * 1.6;                          // facets that happen to face the light
    half a = cover * saturate(0.16 + o.b * 1.35);
    a = saturate(a + cover * smoothstep(0.3, 0.62, length(q)) * 0.35);        // thicker towards the rim
    return lerp(cold, max(ice, 0), a * 0.94);
}

half3 OvWater(half3 col, float2 q, half s, float t) // fog and light on the ground are done in the world (QSWorld), this is the water in front of you
{
    half3 g = lerp(col, col * half3(0.5, 0.92, 1.0), s * 0.6);
    half sh = SAMPLE_TEXTURE2D_LOD(_QS_OvTile, sampler_QS_OvTile, float2((q.x - q.y * 0.32) * 0.7 + t * 0.009, 0.31 + t * 0.004), 3).r
            * SAMPLE_TEXTURE2D_LOD(_QS_OvTile, sampler_QS_OvTile, float2((q.x - q.y * 0.25) * 1.3 - t * 0.012, 0.77), 2).r;
    half lum = OvLum(g);
    g += half3(0.35, 0.85, 0.9) * sh * smoothstep(-0.35, 0.55, q.y) * (0.25 + lum) * 1.5 * s; // shafts from above
    float2 p = q * 1.5;
    half sp = OvTile(p + float2(t * 0.011, t * 0.017)).a * 0.6 + OvTile(p * 1.9 + float2(-t * 0.017, t * 0.012) + 0.37).a * 0.35;
    g += half3(0.6, 0.9, 0.9) * sp * (0.04 + lum * 0.5) * s;
    return g * (1 - smoothstep(0.3, 0.75, length(q)) * 0.55 * s);
}

half3 OvFilm(half3 col, float2 uv, float2 q, half s, float t, bool hmd)
{
    float fr = floor(t * 16); half calm = hmd ? 0.35 : 1;
    half v = dot(col, half3(0.12, 0.55, 0.33)) + OvLum(OvAround(uv, 0.045)) * 0.16; // old stock barely saw red, and light bled in it
    v = saturate(v / (v + 0.62) * 1.62 - 0.02); v = lerp(v, v * v * (3 - 2 * v), 0.6);
    v *= 1 + (Hash12(float2(fr, 3)) - 0.5) * 0.14 * calm;
    half gr = OvTile(q * 2.1 + float2(Hash12(float2(fr, 21)), Hash12(float2(fr, 22)))).b - 0.5;
    v += gr * 0.42 * (0.35 + v * (1 - v) * 2.2);
    half3 g = lerp(half3(0.02, 0.014, 0.01), half3(1.0, 0.86, 0.62), saturate(v));
    float2 dp = float2(Hash12(float2(fr, 11)), Hash12(float2(fr, 12)));
    // Only a few patches of the dirt map per frame: real dirt comes in ones and twos.
    half d1 = OvTile(q * 0.8 + dp).g * smoothstep(0.62, 0.68, VNoise(q * 4 + dp * 60)), d2 = OvTile(q.yx * 0.95 + dp.yx + 0.4).g * smoothstep(0.64, 0.7, VNoise(q * 5 + dp.yx * 90));
    g = lerp(g, half3(0.012, 0.008, 0.006), saturate(d1 * 0.9));              // hairs on the print: dark
    g = lerp(g, half3(1.0, 0.9, 0.7), saturate(d2 * 0.75));                   // dirt on the negative: white
    UNITY_UNROLL for (int k = 0; k < 3; k++)                                  // long scratches that wander and drop out
    {
        float life = floor(t * (0.35 + k * 0.17)) + k * 31;
        float x = (Hash12(float2(life, 4)) - 0.5) * 0.9 + (VNoise(float2(q.y * 2.5 + fr * 0.7, life)) - 0.5) * 0.006 + (Hash12(float2(fr, k + 40)) - 0.5) * 0.0015 * calm;
        half ln = (1 - smoothstep(0.0003, 0.0013, abs(q.x - x))) * smoothstep(0.35, 0.6, VNoise(float2(q.y * 7 + fr * 3.1, life + 5))) * step(0.4, Hash12(float2(life, 6)));
        g = lerp(g, k == 1 ? half3(0.02, 0.015, 0.01) : half3(1, 0.92, 0.74), ln * 0.6);
    }
    float a = max(_QS_SrcTexel.z / max(_QS_SrcTexel.w, 1), 1);
    float2 b = abs(q) - (hmd ? float2(0.40, 0.40) : float2(0.485, 0.47 * rsqrt(a))) + 0.05; // the rounded film gate
    half box = length(max(b, 0)) + min(max(b.x, b.y), 0) - 0.05;
    g *= (1 - smoothstep(-0.012, 0.004, box)) * (1 - 0.5 * smoothstep(0.18, 0.62, length(q)));
    return lerp(col, g, saturate(s * 1.5));
}

half3 OvBlood(half3 col, float2 uv, float2 q, half s)
{
    half4 o = OvTex(q);
    half m = saturate(o.a * saturate(s * 1.6));
    UNITY_BRANCH if (m <= 0.003) return col;
    half2 n = o.xy * 2 - 1; half th = o.b;
    half3 near = OvAround(uv + n * 0.05, 0.14); half nl = OvLum(near);
    half3 see = col * exp(-th * half3(1.6, 13, 15) - half3(0.12, 0.9, 1.0));  // thin: you look through it, thick: you don't
    half3 body = half3(0.42, 0.008, 0.01) * nl * (1.15 - 0.85 * th) + half3(0.012, 0, 0);
    half3 g = see + body * saturate(th * 1.5);
    half side = dot(n, half2(-0.45, 0.89));
    g += (near * 0.5 + nl * 0.5) * (pow(saturate(side * 1.2), 4) * 1.5 + saturate(side - 0.08) * 0.16); // wet shine on the upper edges
    g *= 1 - saturate(-side) * 0.35;
    return lerp(col, g, m);
}

half3 QSOverlay(half3 col, float2 uv)
{
    half s = _QS_Overlay.y; float t = _QS_Time.x; bool hmd = _QS_Overlay.z > 0.5; float2 q = OvC(uv);
    UNITY_BRANCH if (QS_KIND(1)) return OvWar(col, uv, q, s);
    UNITY_BRANCH if (QS_KIND(2)) return OvConcussed(col, q, s, t);
    UNITY_BRANCH if (QS_KIND(3)) return OvNight(col, uv, q, s, hmd);
    UNITY_BRANCH if (QS_KIND(4)) return OvFrost(col, uv, q, s);
    UNITY_BRANCH if (QS_KIND(5)) return OvWater(col, q, s, t);
    UNITY_BRANCH if (QS_KIND(6)) return OvFilm(col, uv, q, s, t, hmd);
    return OvBlood(col, uv, q, s);
}
#endif
