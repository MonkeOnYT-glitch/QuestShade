// The glow (bloom), for the headset (QSHeadGlow) and the in-game camera (QSPost). Made to look like the one in BONELAB's PC version: there is no
// brightness at which it starts. The darker something is, the less of it counts, the picture is made smaller and smaller, every size is softened, and
// a little of all of them together lies over the level. The code is QuestShade's own.
// Up to 2.3.1 the headset looked at 16 spots around every pixel instead, and which 16 changed from pixel to pixel: a fine grid around every lamp.
//
// Whoever includes this says how the two pictures a step reads are looked up:
//   QSG_A(uv)  the picture that is made smaller, or the one with the same size as what is drawn
//   QSG_B(uv)  the next smaller one, already finished (on the way back up)

float4 _QS_GlowA; // x: how fast dark parts stop counting (2 = like on PC), y: 1 = this picture stops at white (the headset's does), z: the brightest that counts, w: how much each smaller size adds (1 = like on PC)
float4 _QS_GlowB; // rgb: how much of it there is, with the preset's colour, w: how much the largest size counts (0 = only the lens flare is wanted)
float4 _QS_GlowT; // xy: one pixel of picture A, zw: how far picture B is softened, about one of its pixels

half3 QSCut(half3 x) { x = saturate((x - 0.86) * 7.143); return x * x; }

// What a pixel gives to the glow.
half3 QSGlowPart(half3 c)
{
#if !defined(QSG_HEADSET)
    UNITY_BRANCH if (_QS_GlowA.y > 0)
#endif
    {
        // The headset's picture stops at white, each colour on its own: an orange window twice as bright as white arrives as yellow, and its glow
        // came out green. What was cut off can be guessed. Lamps are white, warm or cold but hardly ever green, so green belongs between the other two,
        // and the purer a colour, the more of it is missing. Set by comparing 15 views of real levels with their full brightness: 2 of 255 apart.
        half top = max(c.r, max(c.g, c.b));
        half k = QSCut(min(c.g, max(c.r, c.b)).xxx).x;
        c.g = lerp(c.g, min(c.g, (c.r + c.b) * 0.5), k);
        half pure = 1 - min(c.r, min(c.g, c.b)) / max(top, 0.001);
        c *= 1 + (0.4 + pure) * QSCut(c);
    }
    c = min(c, _QS_GlowA.z) * 0.885;
    return min(c, pow(max(c, 0.0001), _QS_GlowA.x));
}

// 13 looks that overlap, instead of 4 side by side: small lights don't flicker when you move.
#define QSG_13(F, uv, t) ( \
    (F(uv + (t) * float2(-1, -1)) + F(uv + (t) * float2(1, -1)) + F(uv + (t) * float2(-1, 1)) + F(uv + (t) * float2(1, 1))) * 0.125 \
  + (F(uv + (t) * float2(-2, -2)) + F(uv + (t) * float2(2, -2)) + F(uv + (t) * float2(-2, 2)) + F(uv + (t) * float2(2, 2))) * 0.03125 \
  + (F(uv + (t) * float2(0, -2)) + F(uv + (t) * float2(-2, 0)) + F(uv + (t) * float2(2, 0)) + F(uv + (t) * float2(0, 2))) * 0.0625 \
  + F(uv) * 0.125)

// The same with the usual x = 2, without the slow part (13 powers of three colours for every pixel).
half3 QSGlowPart2(half3 c)
{
    half top = max(c.r, max(c.g, c.b));
    if (top <= 0.86h) return c * c * 0.783225h;
    half k = QSCut(min(c.g, max(c.r, c.b)).xxx).x;
    c.g = lerp(c.g, min(c.g, (c.r + c.b) * 0.5h), k);
    half pure = 1.0h - min(c.r, min(c.g, c.b)) / max(top, 0.001h);
    c *= 1.0h + (0.4h + pure) * QSCut(c);
    c = min(c, (half)_QS_GlowA.z) * 0.885h;
    return min(c, c * c);
}

// Camera HDR version (_QS_GlowA.y == 0) with the usual x = 2: no clipping guess and no pow().
half3 QSGlowPartCam2(half3 c)
{
    c = min(c, (half)_QS_GlowA.z) * 0.885h;
    return min(c, c * c);
}

half3 QSGlowRead(float2 uv) { return QSG_A(uv); }
half3 QSGlowLight(float2 uv) { return QSGlowPart(QSG_A(uv)); }

half3 QSGlowLight2(float2 uv) { return QSGlowPart2(QSG_A(uv)); }
half3 QSGlowLightCam2(float2 uv) { return QSGlowPartCam2(QSG_A(uv)); }

// 4 bilinear corner taps for the first 4x4 downsample step: each tap at +-1 texel lands on a 2x2 texel center, covering all 16 source pixels with 100% coverage and half the bandwidth.
half3 QSGlowFirst2(float2 uv)
{
    float2 t = _QS_GlowT.xy;
    return (QSGlowLight2(uv - t) + QSGlowLight2(uv + t) + QSGlowLight2(uv + float2(t.x, -t.y)) + QSGlowLight2(uv + float2(-t.x, t.y))) * 0.25h;
}
half3 QSGlowFirstCam2(float2 uv)
{
    float2 t = _QS_GlowT.xy;
    return (QSGlowLightCam2(uv - t) + QSGlowLightCam2(uv + t) + QSGlowLightCam2(uv + float2(t.x, -t.y)) + QSGlowLightCam2(uv + float2(-t.x, t.y))) * 0.25h;
}
half3 QSGlowFirst(float2 uv) { return QSG_13(QSGlowLight, uv, _QS_GlowT.xy); }      // the whole picture, straight to a quarter of its size
half3 QSGlowDown(float2 uv) { return QSG_13(QSGlowRead, uv, _QS_GlowT.xy * 0.5); }  // half the size again

half3 QSGlowSoft(float2 uv)
{
    float2 d = _QS_GlowT.zw;
    half3 s = QSG_B(uv) * 4;
    s += (QSG_B(uv + float2(d.x, 0)) + QSG_B(uv - float2(d.x, 0)) + QSG_B(uv + float2(0, d.y)) + QSG_B(uv - float2(0, d.y))) * 2;
    s += QSG_B(uv + d) + QSG_B(uv - d) + QSG_B(uv + float2(d.x, -d.y)) + QSG_B(uv + float2(-d.x, d.y));
    return s * 0.0625;
}
half3 QSGlowUp(float2 uv) { return QSG_A(uv) + QSGlowSoft(uv) * _QS_GlowA.w; }

// The finished glow, 0 to 1: how far it lifts what is behind it towards white. A lot of light gets close to 1 but never cuts off, so there are no flat
// white patches. The largest size counts twice, for the one in front of it (half the picture) that is left out: same look, a fraction of the work.
half3 QSGlowLast(float2 uv) { return 1 - exp(-(QSG_A(uv) * _QS_GlowB.w + QSGlowSoft(uv) * _QS_GlowA.w) * _QS_GlowB.rgb); }
