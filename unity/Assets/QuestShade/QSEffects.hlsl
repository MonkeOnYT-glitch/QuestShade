#ifndef QS_EFFECTS_INCLUDED
#define QS_EFFECTS_INCLUDED

#include "QSEffectsParams.hlsl"
#ifndef QS_FETCH_MAIN_FROM
#define QS_FETCH_MAIN_FROM(c, uv) (c)
#endif

float Hash12(float2 p) { float3 p3 = frac(float3(p.xyx) * 0.1031); p3 += dot(p3, p3.yzx + 33.33); return frac((p3.x + p3.y) * p3.z); }

float VNoise(float2 p)
{
    float2 i = floor(p), f = frac(p); f = f * f * (3 - 2 * f);
    return lerp(lerp(Hash12(i), Hash12(i + float2(1, 0)), f.x), lerp(Hash12(i + float2(0, 1)), Hash12(i + 1), f.x), f.y);
}

half3 Tonemap(half3 c)
{
    half3 r = c;
    UNITY_BRANCH if (_QS_Tone.y > 1.5)
        return saturate((c * (2.51 * c + 0.03)) / (c * (2.43 * c + 0.59) + 0.14));
    UNITY_BRANCH if (_QS_Tone.y > 0.5)
    {
        const half A = 0.2, B = 0.29, C = 0.24, D = 0.272, E = 0.02, F = 0.3, W = 5.3;
        half3 x = c * 1.31;
        half3 m = ((x * (A * x + C * B) + D * E) / (x * (A * x + B) + D * F)) - E / F;
        half w = ((W * (A * W + C * B) + D * E) / (W * (A * W + B) + D * F)) - E / F;
        r = saturate(m / w);
    }
    return r;
}

#ifndef QS_OVERLAYS
#define QS_OVERLAYS 1
#endif
#if QS_OVERLAYS
#include "QSOverlay.hlsl"
#endif

float2 DistortUV(float2 uv)
{
    UNITY_BRANCH if (_QS_Curve.x > 0)
    {
        float2 c = uv * 2 - 1;
        c *= 1 + _QS_Curve.x * dot(c.yx, c.yx) * float2(0.25, 0.35);
        uv = c * 0.5 + 0.5;
    }
    UNITY_BRANCH if (_QS_Distort.x != 0)
    {
        float2 c = (uv - 0.5) * _QS_Distort.y;
        float r2 = dot(c, c);
        uv = 0.5 + c * (1 + _QS_Distort.x * r2 * 1.5);
    }
#if QS_OVERLAYS
    UNITY_BRANCH if (_QS_Overlay.x > 0.5) uv = OvBend(uv);
#endif
#ifdef QS_ZOOM
    uv = QS_ZOOM(uv);
#endif
    return uv;
}

half3 ApplyLut(half3 lin)
{
    half3 s = saturate(LinearToSRGB(lin));
    float3 sc = s * _QS_LutParams.z;
    float slice = floor(sc.b);
    float f = sc.b - slice;
    float2 uv = float2((sc.r + 0.5 + slice * (_QS_LutParams.z + 1)) * _QS_LutParams.x, (sc.g + 0.5) * _QS_LutParams.y);
    half3 a = SAMPLE_TEXTURE2D_LOD(_QS_Lut, sampler_QS_Lut, uv, 0).rgb;
    half3 b = SAMPLE_TEXTURE2D_LOD(_QS_Lut, sampler_QS_Lut, uv + float2((_QS_LutParams.z + 1) * _QS_LutParams.x, 0), 0).rgb;
    return SRGBToLinear(lerp(a, b, f));
}

// rel: what shadows, puddles and clouds did to this pixel. The ones around it are read without them.
half3 QSSharpen(float2 suv, half3 baseC, half3 col, half3 rel)
{
    float2 px = _QS_SrcTexel.xy;
    #if defined(QS_FETCH_WHOLE)
    // Videos: half a pixel to the side, so every read is two pixels mixed. The middle has smooth edges, stair-steps around it would bring them back.
    half3 n = QS_FETCH(suv + px * float2(0.5, 1)) * rel, s = QS_FETCH(suv - px * float2(0.5, 1)) * rel;
    half3 e = QS_FETCH(suv + px * float2(1, -0.5)) * rel, w = QS_FETCH(suv - px * float2(1, -0.5)) * rel;
    #else
    half3 n = QS_FETCH(suv + float2(0, px.y)), s = QS_FETCH(suv - float2(0, px.y));
    half3 e = QS_FETCH(suv + float2(px.x, 0)), w = QS_FETCH(suv - float2(px.x, 0));
    // The outer parts of the headset's view come in blocks of equal pixels (foveation). Only the rim of a block has other neighbours, so
    // sharpening drew thin lines around every block. One side the same as here (but for rounding): leave that direction alone.
    half4 k = half4(dot(abs(n - baseC), 1), dot(abs(s - baseC), 1), dot(abs(e - baseC), 1), dot(abs(w - baseC), 1));
    if (min(k.x, k.y) * 300 <= max(k.x, k.y)) n = s = baseC;
    if (min(k.z, k.w) * 300 <= max(k.z, k.w)) e = w = baseC;
    n *= rel; s *= rel; e *= rel; w *= rel;
    #endif
    half3 mn = min(col, min(min(n, s), min(e, w)));
    half3 mx = max(col, max(max(n, s), max(e, w)));
    half3 amp = saturate(min(mn, 2.0 - mx) / max(mx, 1e-4));
    amp = sqrt(amp);
    half peak = -1.0 / lerp(8.0, 5.0, _QS_Sharpen.x);
    half3 wgt = amp * peak;
    col = saturate((col + (n + s + e + w) * wgt) / (1.0 + 4.0 * wgt));
    return col;
}
// Brings up the darks of a very dark map without touching white.
half3 QSLift(half3 col)
{
    half3 c = saturate(col);
    half k = 1.0 - _QS_Tone.z;
    return col + c / (c + k * (1.0 - c) + 1e-5) - c;
}
// _QS_Tone.w: extra saturation on top of the preset (slow-mo effects): -1 = black and white, +1 = twice as vivid.
half3 QSVivid(half3 col)
{
    half sl = dot(col, half3(0.299, 0.587, 0.114));
    return max(lerp(sl.xxx, col, 1.0 + _QS_Tone.w), 0.0);
}
half3 QSVignette(half3 col, float2 uv)
{
    UNITY_BRANCH if (_QS_Vignette.w > 0.5)
    {
        float2 dd = (uv - _QS_VignetteCenter.xy) * float2(_QS_Vignette.z, _QS_Vignette.y) * _QS_Vignette.x;
        col *= 1.0 + pow(max(dot(dd, dd), 1e-6), _QS_VignetteCenter.w * 0.5) * _QS_VignetteCenter.z;
    }
    else
    {
        float2 d = abs(uv - _QS_VignetteCenter.xy) * _QS_Vignette.x;
        d.x *= _QS_Vignette.z;
        half v = pow(saturate(1.0 - dot(d, d)), _QS_Vignette.y);
        col *= lerp(_QS_VignetteColor.rgb, (1.0).xxx, v);
    }
    return col;
}
half3 QSHurtColor(half3 col, float2 uv)
{
    UNITY_BRANCH if (_QS_Hurt.x > 0.001)
    {
        float2 hd = (uv - 0.5) * float2(1.25, 1.0);
        half edge = saturate(dot(hd, hd) * 3.2 - 0.1);
        half beat = 0.8 + 0.2 * sin(_QS_Time.x * 5.5);
        half k = saturate(_QS_Hurt.x * (0.3 + edge * 1.3) * beat);
        half3 red = col * half3(1.0, 0.22, 0.18) + half3(0.22, 0.0, 0.0) * edge;
        col = lerp(col, red, k);
    }

    // Death (PCVR style): colour drains out and the edges close in.
    UNITY_BRANCH if (_QS_Hurt.y > 0.001)
    {
        float2 dd = (uv - 0.5) * float2(1.25, 1.0);
        half de = saturate(dot(dd, dd) * 2.6);
        half lum = dot(col, half3(0.299, 0.587, 0.114));
        col = lerp(col, lum.xxx * half3(0.92, 0.84, 0.84), _QS_Hurt.y * 0.92);
        col *= 1.0 - _QS_Hurt.y * (0.2 + de * 0.65);
    }
    return col;
}

half3 QSGrain(half3 col, float2 pixelPos)
{
    float2 p = floor(pixelPos / max(_QS_Grain.z, 1.0));
    float fr = _QS_Time.y;
    half n = Hash12(p + fr * 13.37) - 0.5;
    half3 nc = _QS_Grain.w > 0 ? half3(n, Hash12(p + fr * 7.1) - 0.5, Hash12(p + fr * 3.3) - 0.5) : n.xxx;
    half lum = dot(col, half3(0.2126, 0.7152, 0.0722));
    half resp = lerp(1.0, saturate(1.0 - lum), _QS_Grain.y);
    return max(col + nc * (_QS_Grain.x * 0.12 * resp + _QS_Noise.x * 0.2), 0);
}
#if defined(QS_PLAIN)
// The same picture, for as long as nothing bends it, splits its colours or breaks it up (Effects.cs makes sure of that). Glow, sharpening, colours
// and dark edges are all there is to do then, and every pixel of the headset is spared all the questions about the rest. The colour table is a
// block here, not a strip: the graphics chip blends between its entries on its own, so it takes one look instead of two, and it is already in the
// kind of light the picture is made of. (Its entries are spaced by the square root: fine steps in the dark, where the eye wants them.)
TEXTURE3D(_QS_Lut3); SAMPLER(sampler_QS_Lut3);
half3 QSStack(float2 uv, float2 pixelPos)
{
    half3 baseC = QS_FETCH(uv), col = QS_FETCH_MAIN_FROM(baseC, uv);
    UNITY_BRANCH if (_QS_Sharpen.x > 0) col = QSSharpen(uv, baseC, col, min((col + 0.004) / (baseC + 0.004), 4));
    col *= _QS_Tone.x;
#ifdef QS_MENU
    UNITY_BRANCH if (_QS_Panels.w > 1.0) col /= 1.0 + saturate(col / _QS_Panels.w) * ((_QS_Panels.w - 1.0) * QS_MENU(uv));
#endif
    UNITY_BRANCH if (_QS_Tone.z > 0.001) col = QSLift(col);
    UNITY_BRANCH if (_QS_LutParams.w > 0) col = SAMPLE_TEXTURE3D_LOD(_QS_Lut3, sampler_QS_Lut3, float3(sqrt(saturate(col))) * (47.0 / 48.0) + 0.5 / 48.0, 0).rgb;
    UNITY_BRANCH if (abs(_QS_Tone.w) > 0.001) col = QSVivid(col);
    UNITY_BRANCH if (_QS_Vignette.x > 0) col = QSVignette(col, uv);
    UNITY_BRANCH if (_QS_Hurt.x > 0.001 || _QS_Hurt.y > 0.001) col = QSHurtColor(col, uv);
    UNITY_BRANCH if (_QS_Grain.x > 0) col = QSGrain(col, pixelPos);
    return col;
}
#else
half3 QSStack(float2 uv, float2 pixelPos)
{
    float t = _QS_Time.x;

    UNITY_BRANCH if (_QS_Glitch.x > 0)
    {
        float row = floor(uv.y * _QS_Glitch.y);
        float tt = floor(t * _QS_Glitch.z);
        float h = Hash12(float2(row, tt));
        float on = step(1 - _QS_Glitch.x * 0.35, h);
        uv.x += on * (Hash12(float2(tt, row + 7)) - 0.5) * 0.08 * _QS_Glitch.x;
    }
    float2 suv = DistortUV(uv);

    // Called once, outside the branch: written out in both halves of it, the whole effect stack ended up in the program twice.
    half3 baseC = QS_FETCH(suv), mainC = QS_FETCH_MAIN_FROM(baseC, suv), col = mainC;
    UNITY_BRANCH if (_QS_CA.x > 0)
    {
        float2 d = (suv - 0.5) * _QS_CA.x * 0.02;
    #if defined(QS_FETCH_WHOLE)
        col = half3(QS_FETCH_WHOLE(suv - d).r, mainC.g, QS_FETCH_WHOLE(suv + d).b);
    #else
        col = max(half3(QS_FETCH(suv - d).r, baseC.g, QS_FETCH(suv + d).b) + (mainC - baseC), 0);
    #endif
    }
    // Shadows, puddles and clouds are in mainC but not in the raw picture. Neighbouring pixels read below are raw, so bring them in
    // line first: without this, sharpening took every shadow for an edge and crushed it to black.
    half3 rel = min((mainC + 0.004) / (baseC + 0.004), 4);

#if QS_OVERLAYS
    UNITY_BRANCH if (_QS_Overlay.x > 1.5 && _QS_Overlay.x < 2.5) // concussed: double vision
    {
        float2 o = float2(sin(t * 0.9), cos(t * 0.7) * 0.5) * (_QS_Overlay.z > 0.5 ? 0.006 : 0.011) * _QS_Overlay.y * smoothstep(0.02, 0.3, length(OvC(uv)));
        col = lerp(col, (QS_FETCH(suv + o) + QS_FETCH(suv - o)) * 0.5 * rel, 0.55 * _QS_Overlay.y);
    }
#endif

    // _QS_Hurt: x = hurt amount, y = death fade, z = 1 skips the hurt blur (headset: blur in VR makes people sick).
    UNITY_BRANCH if (_QS_Hurt.x > 0.001 && _QS_Hurt.z < 0.5)
    {
        float r = _QS_Hurt.x * 0.006 * (0.85 + 0.15 * sin(_QS_Time.x * 3.1));
        half3 acc = col;
        [unroll] for (int hi = 0; hi < 8; hi++)
        {
            float a = hi * 0.785398;
            acc += QS_FETCH(suv + float2(cos(a), sin(a) * 1.7) * r) * rel;
        }
        col = acc / 9.0;
    }

    UNITY_BRANCH if (_QS_Sharpen.x > 0) col = QSSharpen(suv, baseC, col, rel);

    col *= _QS_Tone.x;
#ifdef QS_MENU
    // Eyes adjusted to the dark make the picture up to four times brighter. On a menu the dark parts get the same, so it fits in with the
    // world around it, but white stays white instead of burning out.
    UNITY_BRANCH if (_QS_Panels.w > 1.0) col /= 1.0 + saturate(col / _QS_Panels.w) * ((_QS_Panels.w - 1.0) * QS_MENU(suv));
#endif
    col = Tonemap(col);
    UNITY_BRANCH if (_QS_Tone.z > 0.001) col = QSLift(col);
    UNITY_BRANCH if (_QS_LutParams.w > 0) col = ApplyLut(col);
    UNITY_BRANCH if (abs(_QS_Tone.w) > 0.001) col = QSVivid(col);

    UNITY_BRANCH if (_QS_Vignette.x > 0) col = QSVignette(col, uv);

    UNITY_BRANCH if (_QS_Hurt.x > 0.001 || _QS_Hurt.y > 0.001) col = QSHurtColor(col, uv);

#if QS_OVERLAYS
    UNITY_BRANCH if (_QS_Overlay.x > 0.5) col = QSOverlay(col, uv);
#endif

    UNITY_BRANCH if (_QS_Scan.x > 0)
    {
        float y = uv.y * _QS_Scan.y + t * _QS_Scan.z;
        half scanWave = 0.5 + 0.5 * sin(y * 6.2831853);
        col *= 1.0 - _QS_Scan.x * (1.0 - scanWave);
        UNITY_BRANCH if (_QS_Scan.w > 0)
        {
            half bar = smoothstep(0.0, 0.08, frac(uv.y * 0.6 - t * 0.12)) * smoothstep(0.16, 0.08, frac(uv.y * 0.6 - t * 0.12));
            col *= 1.0 + bar * _QS_Scan.w * 0.25;
        }
    }
    UNITY_BRANCH if (_QS_Grain.x > 0 || _QS_Noise.x > 0)
        col = QSGrain(col, pixelPos);
    UNITY_BRANCH if (_QS_Posterize.x > 1)
    {
        half3 s = LinearToSRGB(saturate(col));
        s = floor(s * _QS_Posterize.x + 0.5) / _QS_Posterize.x;
        col = SRGBToLinear(s);
    }
    UNITY_BRANCH if (_QS_Curve.x > 0)
    {
        col *= step(0.0, suv.x) * step(suv.x, 1.0) * step(0.0, suv.y) * step(suv.y, 1.0);
    }
    return col;
}
#endif

#endif
