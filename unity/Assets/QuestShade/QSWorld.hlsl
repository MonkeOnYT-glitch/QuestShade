#ifndef QS_WORLD_INCLUDED
#define QS_WORLD_INCLUDED
// World effects for the final pass (2.0): headset motion blur, wet floors with reflections, drifting clouds.
// Everything is worked out from scene depth, so nothing has to be added to the level. All off = one uniform branch.
TEXTURE2D(_QS_NoiseTex); SAMPLER(sampler_QS_NoiseTex);
#if !defined(QS_MBLUR)
float4x4 _QS_VP0, _QS_VP1, _QS_PVP0, _QS_PVP1; // world -> clip per eye, this frame and the one before
float4 _QS_MB;     // x: headset motion blur strength (0 = off)
#endif
float4 _QS_MBC;    // straight ahead in each eye: xy left, zw right
float4 _QS_Wet;    // x: wetness 0..1, y: time, z: nothing above this height gets wet (hands, tables), w: 1 = headset
float4 _QS_Cloud;  // x: amount 0..1, yz: wind offset
float4 _QS_CloudTint;
TEXTURECUBE(_QS_RefTex); SAMPLER(sampler_QS_RefTex); // the level's own reflection probe nearest to you
float4 _QS_RefHDR;   // how to decode it
float4 _QS_RefPos;   // xyz: where it was taken, w: 1 = room-shaped (box)
float4 _QS_RefMin, _QS_RefMax;
float _QS_NoWorld; // material: 1 = this pass regrades a finished picture, no scene behind it

float QSNoise(float2 p) { return SAMPLE_TEXTURE2D_LOD(_QS_NoiseTex, sampler_QS_NoiseTex, p, 0).r; }
// The further away, the blurrier the copy: sampling full detail far away sparkles in VR.
float QSNoiseL(float2 p, float lod) { return SAMPLE_TEXTURE2D_LOD(_QS_NoiseTex, sampler_QS_NoiseTex, p, lod).r; }
float QSDepth0(float2 uv) { return SAMPLE_TEXTURE2D_X_LOD(_CameraDepthTexture, sampler_CameraDepthTexture, uv, 0).r; }
float4 QSClip(float3 w) { return unity_StereoEyeIndex == 0 ? mul(_QS_VP0, float4(w, 1)) : mul(_QS_VP1, float4(w, 1)); }
float4 QSPrevClip(float3 w) { return unity_StereoEyeIndex == 0 ? mul(_QS_PVP0, float4(w, 1)) : mul(_QS_PVP1, float4(w, 1)); }
static float qsFlipY = 0;
float2 QSClipUV(float4 c)
{
    float2 n = c.xy / c.w;
#if UNITY_UV_STARTS_AT_TOP
    n.y = -n.y;
#endif
    n = n * 0.5 + 0.5;
    if (qsFlipY > 0.5) n.y = 1 - n.y;
    return n;
}

half3 QSProbe(float3 w, float3 r, float blur)
{
    if (_QS_RefPos.w > 0.5)
    {
        // Room-shaped probe: find where the ray leaves the room, so reflections sit where the walls are.
        float3 a = (_QS_RefMax.xyz - w) / r, b = (_QS_RefMin.xyz - w) / r;
        float3 m = max(a, b);
        float t = min(m.x, min(m.y, m.z));
        if (t > 0) r = w + r * t - _QS_RefPos.xyz;
    }
    half4 e = SAMPLE_TEXTURECUBE_LOD(_QS_RefTex, sampler_QS_RefTex, r, blur);
    half a = max(_QS_RefHDR.w * (e.a - 1) + 1, 0);
    return min(_QS_RefHDR.x * pow(a, _QS_RefHDR.y) * e.rgb, 4);
}

half3 QSWetFloor(half3 c, float2 uv, float3 w, float3 dir, float3 nrm, float dist, float edgeJump)
{
    half up = smoothstep(0.86, 0.97, nrm.y) * saturate((_QS_Wet.z - w.y) * 4) * saturate((22 - dist) * 0.1) * step(edgeJump, 0.06);
    if (up <= 0) return c;
    float lod = max(0, log2(dist * 0.35));
    // Puddles first, everything soaked as the slider goes up.
    half n0 = QSNoiseL(w.xz * 0.09, 1) * 0.75 + QSNoiseL(w.zx * 0.31, 1 + lod) * 0.25;
    half puddle = smoothstep(0.44, 0.56, n0);
    half wet = saturate(_QS_Wet.x * 1.4) * lerp(puddle, 1, _QS_Wet.x * _QS_Wet.x * 0.6) * up;
    if (wet <= 0.01) return c;
    // In the headset: only the level's own reflection picture, softly. Mirroring what is on screen looks right on a flat picture, but in VR
    // each eye finds something else to mirror, it ends in a line that moves with your head, and it swims when you turn. Cheaper too.
    UNITY_BRANCH if (_QS_Wet.w > 0.5)
    {
        half2 wob = half2(QSNoiseL(w.xz * 0.4, lod + 2), QSNoiseL(w.zx * 0.4, lod + 2)) - 0.5; // still water: nothing crawls
        float3 hn = normalize(float3(wob.x * 0.03, 1, wob.y * 0.03)), hr = reflect(dir, hn);
        hr.y = max(hr.y, 0.02);
        half3 soft = min(QSProbe(w, normalize(hr), 2.5), 1.5);
        half hf = 0.09 + 0.5 * pow(1 - saturate(dot(-dir, hn)), 4);
        return lerp(c * lerp(1, 0.7, wet), soft, hf * wet);
    }
    float2 rip = float2(QSNoiseL(w.xz * 0.55 + _QS_Wet.y * 0.012, lod + 1), QSNoiseL(w.zx * 0.55 - _QS_Wet.y * 0.01, lod + 1)) - 0.5;
    float3 n = normalize(float3(rip.x * 0.02, 1, rip.y * 0.02));
    float3 r = reflect(dir, n);
    r.y = max(r.y, 0.02); r = normalize(r);
    half3 refl = QSProbe(w, r, 1.5);

    // Things on screen reflect for real: walk along the ray until it goes behind something, then narrow that down.
    float3 o = w + float3(0, 0.02, 0);
    float total = min(14, 1.5 + dist * 1.5), t0 = 0, t1 = 0; bool hit = false;
    UNITY_LOOP for (int i = 1; i <= 12; i++)
    {
        float k = i / 12.0; t1 = total * k * k * 0.6 + total * k * 0.4;
        float4 p = QSClip(o + r * t1);
        float2 s = QSClipUV(p);
        if (p.w <= 0.05 || any(s != saturate(s))) break;
        float behind = p.w - LinearEyeDepth(QSDepth0(s), _ZBufferParams);
        if (behind > 0) { hit = behind < (t1 - t0) * 1.5 + 0.1; if (hit) break; }
        t0 = t1;
    }
    UNITY_BRANCH if (hit)
    {
        float gap = 1;
        float2 s = uv;
        UNITY_UNROLL for (int q = 0; q < 5; q++)
        {
            float tm = (t0 + t1) * 0.5;
            float4 p = QSClip(o + r * tm);
            s = QSClipUV(p);
            gap = p.w - LinearEyeDepth(QSDepth0(s), _ZBufferParams);
            if (gap > 0) t1 = tm; else t0 = tm;
        }
        // Only trust a clean hit, and fade out towards the screen's edges: the probe takes over there.
        float2 e = min(s, 1 - s);
        half ok = saturate(min(e.x, e.y) * 7) * saturate(1 - abs(gap) * 4) * saturate((total - t1) * 0.6);
        refl = lerp(refl, FetchRaw(s), ok);
    }
    half fres = 0.03 + 0.97 * pow(1 - saturate(dot(-dir, n)), 5);
    c *= lerp(1, 0.62, wet); // wet ground is darker
    return lerp(c, refl, saturate(fres + 0.09) * wet);
}

TEXTURE2D(_QS_CloudMap); SAMPLER(sampler_QS_CloudMap); // the whole sky seen from below, drawn by QSPost's last pass. r: brightness, g: how much sky is left
half3 QSClouds(half3 c, float2 uv, float3 dir)
{
    half hor = saturate((dir.y - 0.04) * 6);
    if (hor <= 0) return c;
    half3 tint = saturate(max(c.r, max(c.g, c.b)) * 1.7 + 0.03) * _QS_CloudTint.rgb; // as bright as the sky behind: dark at night
    half2 m = SAMPLE_TEXTURE2D_LOD(_QS_CloudMap, sampler_QS_CloudMap, dir.xz / (1 + dir.y) * 0.5 + 0.5, 0).rg;
    return lerp(c, c * m.g + tint * (m.r * 1.05), hor * saturate(_QS_Cloud.x * 4));
}

// Light rippling over everything, and water that swallows red first and everything else after.
half3 QSUnderwater(half3 c, float3 w, float3 nrm, float3 dir, float dist, bool sky)
{
    float t = _QS_Time.x;
    if (sky) dist = 45;
    else
    {
        float2 p = w.xz + w.y * float2(0.31, 0.43); float lod = max(0, log2(dist * 0.55));
        half a = SAMPLE_TEXTURE2D_LOD(_QS_OvTile, sampler_QS_OvTile, p * 0.23 + float2(t * 0.021, t * 0.013), lod).r;
        half b = SAMPLE_TEXTURE2D_LOD(_QS_OvTile, sampler_QS_OvTile, float2(p.y, -p.x) * 0.19 + float2(-t * 0.017, t * 0.019), lod).r;
        half ca = min(a, b) * 2.6 + a * b * 1.5;
        c *= 1 + (ca * 1.7 - 0.22) * saturate(nrm.y * 0.8 + 0.35) * exp(-dist * 0.09) * _QS_Under;
    }
    half3 through = exp(-dist * half3(0.21, 0.062, 0.045) * _QS_Under);
    half3 water = lerp(half3(0.002, 0.035, 0.06), half3(0.03, 0.26, 0.31), saturate(dir.y * 0.7 + 0.45));
    return c * through + water * (1 - through);
}

// ---- What is at this pixel. Worked out once and shared by shadows, wet floors, clouds and headset blur.
struct QSGeo
{
    float3 w, wn, dir, nrm; // world position, the same pixel on the near plane, view ray, surface direction
    float dist, edge;       // metres away; how broken the surface is here (big = the rim of something)
    half panel;             // 1 = a menu or the camera's screen is in front: hands off
    bool sky;
};
// Menus and the in-game camera's screen don't write scene depth, so effects meant for whatever is behind them were drawn over them.
// The mod sends their rectangles (world -> -1..1 on the panel, z along its normal). Headset only.
float4x4 _QS_Panel0, _QS_Panel1, _QS_Panel2;
float4 _QS_Panels; // xyz: each one on?  w: how much eye adaptation brightens the picture while a menu (always panel 0) is open, else 0
half QSPanelHit(float4x4 m, float on, float3 o, float3 dir, float dist)
{
    if (on < 0.5) return 0;
    float3 a = mul(m, float4(o, 1)).xyz, b = mul((float3x3)m, dir);
    if (abs(b.z) < 1e-5) return 0;
    float t = -a.z / b.z;
    if (t <= 0 || t > dist + 0.03) return 0; // behind you, or something stands in front of it
    float2 p = abs(a.xy + b.xy * t);
    return saturate((1.02 - max(p.x, p.y)) * 40);
}

// Needs screen derivatives: call before any per-pixel branch.
// How much a menu or screen covers this pixel (o: at your eye, w: the surface behind).
half QSPanels(float3 o, float3 w)
{
    float3 dir = w - o; float dist = max(length(dir), 1e-4); dir /= dist;
    return max(QSPanelHit(_QS_Panel0, _QS_Panels.x, o, dir, dist), max(QSPanelHit(_QS_Panel1, _QS_Panels.y, o, dir, dist), QSPanelHit(_QS_Panel2, _QS_Panels.z, o, dir, dist)));
}

float4 QSAround(float2 uv, float2 d) // the depth left, right, below and above
{
    return float4(SampleSceneDepth(uv - float2(d.x, 0)), SampleSceneDepth(uv + float2(d.x, 0)), SampleSceneDepth(uv - float2(0, d.y)), SampleSceneDepth(uv + float2(0, d.y)));
}

QSGeo QSGetGeo(float2 uv)
{
    QSGeo g;
    float2 px = max(float2(abs(ddx(uv.x)) + abs(ddy(uv.x)), abs(ddx(uv.y)) + abs(ddy(uv.y))), _QS_SrcTexel.xy);
    float raw = SampleSceneDepth(uv);
    g.w = QSWorldFromDepth(uv, raw);
#if UNITY_REVERSED_Z
    g.wn = QSWorldFromDepth(uv, 1);
#else
    g.wn = QSWorldFromDepth(uv, 0);
#endif
    float3 v = g.w - g.wn;
    g.dist = max(length(v), 1e-4);
    g.dir = v / g.dist;
    g.sky = Linear01Depth(raw, _ZBufferParams) > 0.995;
    // Surface direction from the neighbours that belong to the same surface. (Plain screen derivatives mix both sides of every
    // outline and come in 2x2 blocks: that was the jagged, dirty rim on shadows.)
#if !QS_FULL
    // Small version: two neighbours.
    float s0 = QSNear1(raw);
    g.nrm = QSFacing(uv, g.wn, s0, float2(QSNear1(QSDepthAt(uv + float2(px.x, 0))) - s0, QSNear1(QSDepthAt(uv + float2(0, px.y))) - s0) / px);
    g.edge = 0;
#else
    // The headset draws in blocks further out, with one depth for all of a block. See QSSide: four pixels further is right for all of them.
    px = _QS_SrcTexel.x > 0 ? _QS_SrcTexel.xy : px; float k = 1;
    float4 n4 = QSAround(uv, px * 0.75);
    UNITY_BRANCH if (any(n4 == raw)) { n4 = QSAround(uv, px * 4); k = 0.25; }
    float d0 = LinearEyeDepth(raw, _ZBufferParams);
    float4 dd = abs(1 / (_ZBufferParams.z * n4 + _ZBufferParams.w) - d0) * k; // (LinearEyeDepth takes one number: it only ever looked at the first of the four)
    dd += float4(uv < px / k, uv + px / k > 1).xzyw * 1e6; // nothing out there: at the rim of the picture only one side counts
    g.nrm = QSFacing(uv, g.wn, QSNear1(raw), float2(dd.y < dd.x ? n4.y - raw : raw - n4.x, dd.w < dd.z ? n4.w - raw : raw - n4.z) * (_ZBufferParams.z * k) / px);
    g.edge = max(min(dd.x, dd.y), min(dd.z, dd.w)) / max(d0, 1e-3);
#endif
    g.nrm = dot(g.nrm, g.dir) > 0 ? -g.nrm : g.nrm; // towards you
    g.panel = 0;
    UNITY_BRANCH if (_QS_Panels.x > 0) g.panel = QSPanels(g.wn, g.w);
    return g;
}

#if defined(QS_MBLUR)
// The headset's motion blur and nothing else, looks the same as in QSWorldFx. Where a pixel was a frame ago is a straight line in 1 / distance, so the
// corners work out both ends of it and this is one multiply-add instead of three matrices.
half3 QSStreak(half3 c, float2 uv)
{
    float s = max(QSNear1(qsRaw), 1e-6); float4 was = qsV.was + qsV.eyeWas * s; // (both times s: it cancels out below)
    float dist = length(qsV.ray) * max(1 / s - _ProjectionParams.y, 0);
    float2 mid = unity_StereoEyeIndex == 0 ? _QS_MBC.xy : _QS_MBC.zw;
    half rim = smoothstep(0.16, 0.5, length((uv - mid) * float2(0.95, 1)));
    float2 vel = was.w > 0.01 * s ? (uv - (was.xy / was.w * 0.5 + 0.5)) * (_QS_MB.x * rim * saturate((dist - 0.7) * 2)) : 0;
    float l = length(vel);
    if (l > 0.025) vel *= 0.025 / l;
    UNITY_BRANCH if (l > 0.0012)
    {
        half3 acc = c;
        UNITY_LOOP for (int i = 1; i <= 6; i++) acc += FetchRaw(uv + vel * (i / 6.0 - 0.58));
        acc /= 7;
        UNITY_BRANCH if (_QS_Panels.x > 0) acc = lerp(acc, c, QSPanels(qsV.eye.xyz, qsV.eye.xyz + qsV.ray / s));
        c = acc;
    }
    return c;
}
#endif

// Clouds and nothing else: the only world effect most people have on, so it doesn't need the whole heavy pass.
half3 QSSkyOnly(half3 c, float2 uv)
{
    UNITY_BRANCH if (_QS_Cloud.x > 0 && _QS_NoWorld < 0.5)
    {
        float raw = qsRaw; float2 off = uv - qsV.uv;
        UNITY_BRANCH if (any(abs(off) > 1e-5)) raw = SampleSceneDepth(uv); // zoomed in or bent
        UNITY_BRANCH if (Linear01Depth(raw, _ZBufferParams) > 0.995)
        {
            float3 ray = qsV.ray + qsV.rayX * off.x + qsV.rayY * off.y, o = qsV.eye.xyz, w = o + ray / max(QSNear1(raw), 1e-6);
            half3 was = c;
            c = QSClouds(c, uv, normalize(ray));
            UNITY_BRANCH if (_QS_Panels.x > 0) c = lerp(c, was, QSPanels(o, w));
        }
    }
    return c;
}

bool QSWorldOn() { return _QS_NoWorld < 0.5 && (_QS_MB.x > 0 || _QS_Wet.x > 0 || _QS_Cloud.x > 0 || _QS_Under > 0); }

half3 QSWorldFx(half3 c, float2 uv, QSGeo g)
{
    UNITY_BRANCH if (!QSWorldOn()) return c;
    if (g.panel > 0.99) return c;
    half3 was = c;
    float3 w = g.w, nrm = g.nrm, dir = g.dir; float dist = g.dist, edgeJump = g.edge; bool sky = g.sky;
    // Which way up this pass is depends on the camera: send a known point there and back, and flip if it comes out mirrored.
    qsFlipY = QSClipUV(QSClip(QSWorldFromDepth(float2(0.5, 0.95), 0.2))).y < 0.5 ? 1 : 0;

    UNITY_BRANCH if (_QS_MB.x > 0)
    {
        float4 c0 = QSClip(w), c1 = QSPrevClip(w);
        if (c0.w > 0.01 && c1.w > 0.01)
        {
            // Comfort: what you look at stays sharp, only the edges of your view streak. Your hands stay sharp too.
            float2 mid = unity_StereoEyeIndex == 0 ? _QS_MBC.xy : _QS_MBC.zw;
            half rim = smoothstep(0.16, 0.5, length((uv - mid) * float2(0.95, 1)));
            float2 vel = (QSClipUV(c0) - QSClipUV(c1)) * _QS_MB.x * rim * saturate((dist - 0.7) * 2);
            float l = length(vel);
            if (l > 0.025) vel *= 0.025 / l;
            UNITY_BRANCH if (l > 0.0012)
            {
                half3 acc = c;
                UNITY_LOOP for (int i = 1; i <= 6; i++) acc += FetchRaw(uv + vel * (i / 6.0 - 0.58));
                c = acc / 7;
            }
        }
    }
    UNITY_BRANCH if (_QS_Wet.x > 0 && !sky) c = QSWetFloor(c, uv, w, dir, nrm, dist, edgeJump);
    UNITY_BRANCH if (_QS_Cloud.x > 0 && sky) c = QSClouds(c, uv, dir);
    UNITY_BRANCH if (_QS_Under > 0) c = QSUnderwater(c, w, nrm, dir, dist, sky);
    return lerp(c, was, g.panel);
}
#endif
