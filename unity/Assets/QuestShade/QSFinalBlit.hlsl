// The last step of the picture, see QSFinalBlit.shader for its versions.
#if defined(QS_LITE_CLOUD) || defined(QS_LITE_SOFTC) || defined(QS_LIGHT_SKY)
    #define QS_SKY 1
#else
    #define QS_SKY 0
#endif
#if defined(QS_LITE) || defined(QS_LIGHT)
    #define QS_SHADOWS 0
    #define QS_FULL 0
#elif defined(QS_LITE_SHADOW) || defined(QS_LITE_CLOUD) || defined(QS_LITE_SOFTC) || defined(QS_LITE_SOFT)
    #define QS_SHADOWS 1
    #define QS_FULL 0
#else
    #define QS_SHADOWS 1
    #define QS_FULL 1
#endif
// Only the headset gets its glow here (the camera's is in QSPost), so on a Quest the versions for one eye don't even look for it.
#if defined(QS_STEREO_MULTIVIEW) || defined(QS_STEREO_INSTANCING) || !defined(SHADER_API_MOBILE)
    #define QS_GLOW 1
#else
    #define QS_GLOW 0
#endif
#define QS_OVERLAYS QS_FULL
#if defined(QS_STEREO_MULTIVIEW)
    #define STEREO_MULTIVIEW_ON
#elif defined(QS_STEREO_INSTANCING)
    #define STEREO_INSTANCING_ON
#endif

#include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/Fullscreen.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

TEXTURE2D_X(_SourceTex);
SAMPLER(sampler_SourceTex);
float4 _TileRadii;
float4 _SourceTex_TexelSize;
#if defined(_RECONSTRUCT_VRS_TILES) && defined(_VRS_MASK_MODE)
#define QS_VRS 1
float4 _EyeCenterCoords;

static const uint4x4 lutX00 = uint4x4(0,0,1,0, 1,0,0,-1, 1,0,0,0, 0,-1,1,0);
static const int4x4  lutY00 = uint4x4(0,1,0,0, 0,0,0,0, 0,0,0,1, 0,0,0,0);
static const int4x4  lutX10 = uint4x4(0,1,1,1, 1,1,0,1, 1,1,0,1, 0,1,1,1);
static const int4x4  lutY10 = uint4x4(0,1,0,0, 0,0,0,-1, 0,0,0,1, 0,-1,0,0);
static const int4x4  lutX11 = uint4x4(1,1,0,1, 1,1,0,2, 0,1,1,1, 0,2,1,1);
static const int4x4  lutY11 = uint4x4(1,1,1,0, 1,1,1,1, 1,0,1,1, 1,1,1,1);
static const int4x4  lutX01 = uint4x4(1,0,0,1, 1,0,0,0, 0,0,1,0, 0,0,1,0);
static const int4x4  lutY01 = uint4x4(1,1,1,0, 1,1,1,2, 1,0,1,1, 1,2,1,1);

half4 SampleVRS(float2 uv)
{
    float2 screenUV = _SourceTex_TexelSize.zw * uv;
    float2 gridUnit2 = 4 * floor(screenUV * 0.25);
    float2 center = unity_StereoEyeIndex == 0 ? _EyeCenterCoords.xy : _EyeCenterCoords.zw;
    center *= _SourceTex_TexelSize.zw;
    float4 radii;
    radii.x = length(gridUnit2 + float2(0.0, 0.0) - center) * _SourceTex_TexelSize.y;
    radii.y = length(gridUnit2 + float2(4.0, 0.0) - center) * _SourceTex_TexelSize.y;
    radii.z = length(gridUnit2 + float2(4.0, 4.0) - center) * _SourceTex_TexelSize.y;
    radii.w = length(gridUnit2 + float2(0.0, 4.0) - center) * _SourceTex_TexelSize.y;
    bool inner = all(radii < _TileRadii.x);
    bool middle = any(radii <= _TileRadii.y);
    bool outer = any(radii > _TileRadii.y);
    uint2 gridCoord = (uint2(screenUV - 0.5));
    bool isCovered = inner && !middle;
    uint2 uv00; uint2 uv10; uint2 uv11; uint2 uv01;
    if (isCovered || outer)
    {
        uv00 = gridCoord; uv10 = gridCoord + uint2(1, 0); uv11 = gridCoord + uint2(1, 1); uv01 = gridCoord + int2(0, 1);
        if (outer)
        {
            uint4 uvCorners = uint4(uv00.x, uv11.x, uv00.y, uv11.y);
            uint4 uvGrid0 = ((uvCorners >> 1) + 1) & 1;
            uint4 uvGrid = (uvCorners + 1) >> 1;
            uint4 uvGrid2 = (uvCorners + 3) >> 1;
            int2 offset = ((uvGrid.xz & 1) & uvGrid0.xz) - ((uvGrid2.xz & 1) & uvGrid0.xz); uv00 += offset;
            offset = ((uvGrid.yz & 1) & uvGrid0.yz) - ((uvGrid2.yz & 1) & uvGrid0.yz); uv10 += offset;
            offset = ((uvGrid.yw & 1) & uvGrid0.yw) - ((uvGrid2.yw & 1) & uvGrid0.yw); uv11 += offset;
            offset = ((uvGrid.xw & 1) & uvGrid0.xw) - ((uvGrid2.xw & 1) & uvGrid0.xw); uv01 += offset;
        }
    }
    else
    {
        uint2 uvMod = (gridCoord + 1) & 3u;
        uv00 = gridCoord + uint2(lutX00[uvMod.y][uvMod.x], lutY00[uvMod.y][uvMod.x]);
        uv10 = gridCoord + uint2(lutX10[uvMod.y][uvMod.x], lutY10[uvMod.y][uvMod.x]);
        uv11 = gridCoord + uint2(lutX11[uvMod.y][uvMod.x], lutY11[uvMod.y][uvMod.x]);
        uv01 = gridCoord + uint2(lutX01[uvMod.y][uvMod.x], lutY10[uvMod.y][uvMod.x]);
    }
    half4 col00 = LOAD_TEXTURE2D_X(_SourceTex, uv00);
    half4 col10 = LOAD_TEXTURE2D_X(_SourceTex, uv10);
    half4 col11 = LOAD_TEXTURE2D_X(_SourceTex, uv11);
    half4 colB1 = lerp(col00, col10, frac(screenUV.x - 0.5));
    half4 colB2 = lerp(col10, col11, frac(screenUV.x - 0.5));
    return lerp(colB1, colB2, frac(screenUV.y - 0.5));
}
#endif
half3 FetchSrc(float2 uv)
{
#if QS_VRS
    return SampleVRS(uv).rgb;
#else
    return SAMPLE_TEXTURE2D_X(_SourceTex, sampler_SourceTex, uv).rgb;
#endif
}

#include "QSEffectsParams.hlsl"
float _QS_Under; // underwater overlay: how strong

half3 FetchRaw(float2 uv) { return SAMPLE_TEXTURE2D_X_LOD(_SourceTex, sampler_SourceTex, uv, 0).rgb; }

// The last step in two goes (HeadPass.cs): first everything without the shadow program, then only the squares of the picture where there may be a
// shadow, with it. Which ones those are was worked out in a tiny picture just before (the pass "Squares").
#if defined(QS_PROCEDURAL) && (defined(QS_STEREO_MULTIVIEW) || defined(QS_STEREO_INSTANCING))
    #define QS_GRID 1
    TEXTURE2D_X(_QS_SquareTex);
#endif
float4 _QS_Squares; // xy: how many squares, zw: draw the ones marked between z and w (0 = nothing there, 0.5 = only the light of a lamp, 1 = shadows). w = 0: the whole picture at once

#if defined(QS_NO_RAY)
struct QSVary
{
    float4 positionCS : SV_POSITION;
    float2 uv : TEXCOORD0;
    UNITY_VERTEX_OUTPUT_STEREO
};
QSVary QSVert(Attributes input)
{
#if QS_GRID
    uint id = input.vertexID; if (_QS_Squares.w > 0) input.vertexID = 0;
#endif
    Varyings v = FullscreenVert(input);
#if QS_GRID
    if (_QS_Squares.w > 0)
    {
        UNITY_SETUP_INSTANCE_ID(input);
        uint nx = (uint)_QS_Squares.x, sq = id / 6, k = id - sq * 6, row = sq / nx; uint2 at = uint2(sq - row * nx, row);
        float2 c = float2(k == 1 || k == 2 || k == 4 ? 1 : 0, k == 2 || k == 4 || k == 5 ? 1 : 0), p = (at + c) / _QS_Squares.xy;
        float2 t = p, mid = (at + 0.5) / _QS_Squares.xy;
    #if UNITY_UV_STARTS_AT_TOP
        t.y = 1 - t.y; mid.y = 1 - mid.y;
    #endif
        v.uv = t * _ScaleBias.xy + _ScaleBias.zw; mid = mid * _ScaleBias.xy + _ScaleBias.zw;
        float mark = LOAD_TEXTURE2D_X_LOD(_QS_SquareTex, int2(mid * _QS_Squares.xy), 0).r;
        UNITY_BRANCH if (mark < _QS_Squares.z || mark >= _QS_Squares.w)
        {
            QSVary none = (QSVary)0;
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(none);
            none.positionCS = float4(2, 2, UNITY_NEAR_CLIP_VALUE, 1);
            return none;
        }
        v.positionCS = float4(p * 2 - 1, UNITY_NEAR_CLIP_VALUE, 1);
    }
#endif
    QSVary o = (QSVary)0;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
    o.positionCS = v.positionCS; o.uv = v.uv;
    return o;
}
#else
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
float4 _QS_Dof;
float4 _QS_DofAF;
float SceneDist(float2 uv) { return LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams); }

// ---- QuestShade shadow map (world-space map rendered from the sun, applied per pixel from scene depth) ----
TEXTURE2D(_QS_SMTex); SAMPLER(sampler_QS_SMTex);
float4x4 _QS_SM;            // world -> shadow map uv (xy)
float4 _QS_SMOrigin;        // xyz: light-side origin, w: on (darkness 0..1, 0 = off)
float4 _QS_SMDir;           // xyz: light direction, w: 1 / map texel size in uv (for PCF)
float4 _QS_SMOpts;          // x: 1 = use CPU eye matrices, y: 1 = flip screen y, z: depth bias (m), w: fade range (m)
float4x4 _QS_InvVP0, _QS_InvVP1;

float3 QSWorldFromDepth(float2 uv, float raw)
{
#if !UNITY_REVERSED_Z
    raw = lerp(UNITY_NEAR_CLIP_VALUE, 1, raw);
#endif
    if (_QS_SMOpts.y > 0.5) uv.y = 1 - uv.y;
    UNITY_BRANCH if (_QS_SMOpts.x > 0.5)
    {
        float4x4 inv = unity_StereoEyeIndex == 0 ? _QS_InvVP0 : _QS_InvVP1;
        return ComputeWorldSpacePosition(uv, raw, inv);
    }
    return ComputeWorldSpacePosition(uv, raw, UNITY_MATRIX_I_VP);
}

// Which way a surface faces. NEVER from ddx/ddy of a world position: Quest headsets round those to 16 bits, which is steps of
// a centimetre a few metres away from the middle of a level. Half the pixels then had no direction at all, and shadows
// turned into rings and rows of dots. So: only how the depth changes from one pixel to the next, and directions from the eye.
// s: 1 / distance here, g: how that changes across the whole picture (x, y).
float3 QSFacing(float2 uv, float3 wn, float s, float2 g)
{
#if UNITY_REVERSED_Z
    const float far = 0;
#else
    const float far = 1;
#endif
    float3 f = QSWorldFromDepth(uv, far), r = f - wn, x = QSWorldFromDepth(uv + float2(0.25, 0), far) - f, y = QSWorldFromDepth(uv + float2(0, 0.25), far) - f;
    float k = 1 / max(length(r), 1e-4);
    r *= k; x *= 4 * k; y *= 4 * k;
    float3 n = s * cross(x, y) + g.x * cross(y, r) + g.y * cross(r, x);
    n /= max(length(n), 1e-9);
    return dot(n, r) > 0 ? -n : n; // face the viewer
}
float QSNear1(float raw) { return _ZBufferParams.z * raw + _ZBufferParams.w; }
float QSDepthAt(float2 uv) { return SAMPLE_TEXTURE2D_X_LOD(_CameraDepthTexture, sampler_CameraDepthTexture, UnityStereoTransformScreenSpaceTex(uv), 0).r; }

#if defined(QS_MBLUR)
float4x4 _QS_VP0, _QS_VP1, _QS_PVP0, _QS_PVP1; float4 _QS_MB; // see QSWorld.hlsl
#endif
// Where a pixel is in the world: eye + ray * distance. Computed once from the inverse VP columns (1 matrix select, 6 column adds instead of 9 4x4 multiplies).
struct QSVary
{
    float4 positionCS : SV_POSITION;
    float2 uv : TEXCOORD0;
    float3 ray : TEXCOORD1;
    nointerpolation float4 eye : TEXCOORD2;  // w: which way round a surface faces you
    nointerpolation float3 rayX : TEXCOORD3; // how the ray changes across the whole picture
    nointerpolation float3 rayY : TEXCOORD4;
#if defined(QS_MBLUR)
    nointerpolation float4 eyeWas : TEXCOORD5; // the eye and the ray on the picture of a frame ago
    float4 was : TEXCOORD6;
#endif
    UNITY_VERTEX_OUTPUT_STEREO
};
void QSRayBasis(float2 uv, out float3 ray, out float4 eye, out float3 rayX, out float3 rayY)
{
#if UNITY_REVERSED_Z
    const float near = 1.0, far = 0.0;
    const float nearD = 1.0, farD = 0.0;
#else
    const float near = 0.0, far = 1.0;
    const float nearD = UNITY_NEAR_CLIP_VALUE, farD = 1.0;
#endif
    float4x4 inv = _QS_SMOpts.x > 0.5 ? (unity_StereoEyeIndex == 0 ? _QS_InvVP0 : _QS_InvVP1) : UNITY_MATRIX_I_VP;
    float4 c0 = float4(inv[0][0], inv[1][0], inv[2][0], inv[3][0]);
    float4 c1 = float4(inv[0][1], inv[1][1], inv[2][1], inv[3][1]);
    float4 c2 = float4(inv[0][2], inv[1][2], inv[2][2], inv[3][2]);
    float4 c3 = float4(inv[0][3], inv[1][3], inv[2][3], inv[3][3]);
#if UNITY_UV_STARTS_AT_TOP
    float sy = _QS_SMOpts.y > 0.5 ? 1.0 : -1.0;
#else
    float sy = _QS_SMOpts.y > 0.5 ? -1.0 : 1.0;
#endif
    float en = 1.0 / QSNear1(near), k = 1.0 / (1.0 / QSNear1(far) - en);
    float4 hn = c2 * nearD + c3, hf = c2 * farD + c3;
    float3 pNear0 = hn.xyz / hn.w, pFar0 = hf.xyz / hf.w;
    float3 mid = (pFar0 - pNear0) * k;
    float4 hnX = hn + c0, hfX = hf + c0;
    rayX = ((hfX.xyz / hfX.w - hnX.xyz / hnX.w) * k - mid) * 2.0;
    float4 hnY = hn + c1 * sy, hfY = hf + c1 * sy;
    rayY = ((hfY.xyz / hfY.w - hnY.xyz / hnY.w) * k - mid) * 2.0;
    ray = mid + rayX * (uv.x - 0.5) + rayY * (uv.y - 0.5);
    eye.xyz = pNear0 - mid * en;
    eye.w = dot(cross(rayX, rayY), mid) > 0.0 ? -1.0 : 1.0;
}
QSVary QSVert(Attributes input)
{
#if QS_GRID
    uint id = input.vertexID; if (_QS_Squares.w > 0) input.vertexID = 0;
#endif
    Varyings v = FullscreenVert(input);
#if QS_GRID
    if (_QS_Squares.w > 0)
    {
        UNITY_SETUP_INSTANCE_ID(input);
        // (No %: the Quest's shader compiler turns "a % b" next to "a / b" into "a = a % b, a / b", and then every square is in row 0.)
        uint nx = (uint)_QS_Squares.x, sq = id / 6, k = id - sq * 6, row = sq / nx; uint2 at = uint2(sq - row * nx, row);
        float2 c = float2(k == 1 || k == 2 || k == 4 ? 1 : 0, k == 2 || k == 4 || k == 5 ? 1 : 0), p = (at + c) / _QS_Squares.xy;
        float2 t = p, mid = (at + 0.5) / _QS_Squares.xy;
    #if UNITY_UV_STARTS_AT_TOP
        t.y = 1 - t.y; mid.y = 1 - mid.y; // like GetQuadTexCoord
    #endif
        v.uv = t * _ScaleBias.xy + _ScaleBias.zw; mid = mid * _ScaleBias.xy + _ScaleBias.zw;
        float mark = LOAD_TEXTURE2D_X_LOD(_QS_SquareTex, int2(mid * _QS_Squares.xy), 0).r;
        UNITY_BRANCH if (mark < _QS_Squares.z || mark >= _QS_Squares.w)
        {
            QSVary none = (QSVary)0; // another program draws this one
            UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(none);
            none.positionCS = float4(2, 2, UNITY_NEAR_CLIP_VALUE, 1);
            return none;
        }
        v.positionCS = float4(p * 2 - 1, UNITY_NEAR_CLIP_VALUE, 1);
    }
#endif
    QSVary o = (QSVary)0;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
    o.positionCS = v.positionCS; o.uv = v.uv;
    QSRayBasis(v.uv, o.ray, o.eye, o.rayX, o.rayY);
#if defined(QS_MBLUR)
    float4x4 now = unity_StereoEyeIndex == 0 ? _QS_VP0 : _QS_VP1, old = unity_StereoEyeIndex == 0 ? _QS_PVP0 : _QS_PVP1;
    o.eyeWas = mul(old, float4(o.eye.xyz, 1)); o.was = mul(old, float4(o.ray, 0));
    // Which way up this pass is depends on the camera: send a known point there, and turn it over if it comes out mirrored.
    float4 known = mul(now, float4(QSWorldFromDepth(float2(0.5, 0.95), 0.2), 1)); float up = known.y / known.w < 0 ? -1 : 1;
    o.eyeWas.y *= up; o.was.y *= up;
#endif
    return o;
}
// This pixel, for whatever needs it. Filled in once, at the top of the pass.
static QSVary qsV; static float qsRaw;
// A headset draws the outer parts of its picture in blocks of 2 or 4 pixels, and since 2.2.0 the whole level is drawn like that (HeadPass.cs).
// Everything in a block has the same depth: the pixel next door said "no slope at all", or at the end of a block four times too much. Out there
// shadows went missing or drew thin lines in squares. So both sides are asked, and when one of them is the same block, the pixels exactly four
// further: with blocks of 1, 2 or 4 that is always the right distance. (0.75: surely the next pixel, or surely still the same block.)
float QSSide(float2 uv, float s, float2 px)
{
    float a = QSDepthAt(uv + px * 0.75), b = QSDepthAt(uv - px * 0.75), k = 1;
    UNITY_BRANCH if (a == qsRaw || b == qsRaw) { px *= 4; k = 0.25; a = QSDepthAt(uv + px); b = QSDepthAt(uv - px); }
    a = QSNear1(a) - s; b = s - QSNear1(b);
    // The side that belongs to the same surface. At the rim of the picture there is only one.
    return (any(uv < px) || (all(uv + px < 1) && abs(a) < abs(b)) ? a : b) * k;
}
// Which way the surface here faces: only from how the depth changes to the next pixel (never ddx/ddy, see above).
float3 QSNormal(float2 uv, float s)
{
    float2 px = _QS_SrcTexel.x > 0 ? _QS_SrcTexel.xy : 1.0 / 1600;
    float2 g = float2(QSSide(uv, s, float2(px.x, 0)), QSSide(uv, s, float2(0, px.y))) / px;
    float3 n = s * cross(qsV.rayX, qsV.rayY) + g.x * cross(qsV.rayY, qsV.ray) + g.y * cross(qsV.ray, qsV.rayX);
    return n * (qsV.eye.w / max(length(n), 1e-9));
}

// Small copies of the shadow maps, one pixel per 16 or so: the nearest and the furthest thing in and around that square. Most of what
// you see has nothing between it and the light, and one look in here says so: no edges to filter, no surface direction needed.
TEXTURE2D(_QS_SMTile); TEXTURE2D(_QS_SWTile); TEXTURE2D(_QS_FLTile);
float4 _QS_SMTiles, _QS_SWTiles, _QS_FLTiles; // xy: how many squares, z: 1 = there is one
#define QS_LIT 0
#define QS_LOOK 1
#define QS_DARK 2
int QSQuick(TEXTURE2D(tex), float4 size, float2 uv, float d)
{
    if (size.z < 0.5) return QS_LOOK;
    float2 t = LOAD_TEXTURE2D_LOD(tex, int2(clamp(uv * size.xy, 0, size.xy - 1)), 0).rg;
    return t.x >= d ? QS_LIT : t.y < d - 0.6 ? QS_DARK : QS_LOOK;
}

#include "QSWorld.hlsl"

// 1 = lit, 0 = shadowed, with bilinear blending between the 4 nearest shadow-map texels.
// Read one by one, never with GATHER: on the headset that gave only rows of dots instead of a shadow (fine on PC).
half QSPcf(TEXTURE2D_PARAM(tex, smp), float2 uv, float d, float2 t)
{
    float2 p = uv / t - 0.5, f = frac(p);
    float2 b = (floor(p) + 0.5) * t;
    half a0 = SAMPLE_TEXTURE2D_LOD(tex, smp, b, 0).r >= d ? 1 : 0;
    half a1 = SAMPLE_TEXTURE2D_LOD(tex, smp, b + float2(t.x, 0), 0).r >= d ? 1 : 0;
    half a2 = SAMPLE_TEXTURE2D_LOD(tex, smp, b + float2(0, t.y), 0).r >= d ? 1 : 0;
    half a3 = SAMPLE_TEXTURE2D_LOD(tex, smp, b + t, 0).r >= d ? 1 : 0;
    return lerp(lerp(a0, a1, f.x), lerp(a2, a3, f.x), f.y);
}

// Soft edges: 16 plain reads (never GATHER, see above) on a grid k texels wide (at least three), blended with a smooth bump, so the edge fades
// over about 7 cm with no steps or rings. slope: how the surface's own depth changes across the map, so it doesn't shade itself.
float _QS_Soft;
static float2 qsMove = 0; // the map read now is packed: this far from where it would be. The grid stays where it was, or edges would crawl.
half QSSoft(TEXTURE2D_PARAM(tex, smp), float2 uv, float d, float2 t, float2 slope, float k)
{
    float2 g = t * k; float off = fmod(k, 2) > 0.5 ? 0.5 : 0.5 + 0.5 / k; // always the middle of a texel
    float2 p = (uv - qsMove) / g - 0.5, b = floor(p);
    half2 f = (half2)(p - b), i = 1.0h - f;
    half4 wx = half4(i.x * i.x * i.x, 4.0h + f.x * f.x * (3.0h * f.x - 6.0h), 4.0h + i.x * i.x * (3.0h * i.x - 6.0h), f.x * f.x * f.x);
    half4 wy = half4(i.y * i.y * i.y, 4.0h + f.y * f.y * (3.0h * f.y - 6.0h), 4.0h + i.y * i.y * (3.0h * i.y - 6.0h), f.y * f.y * f.y);
    // A row of four at a time. to: how far away something may be at each of them without being in the way.
    float2 c = (b - off) * g + qsMove, s = slope * g; float4 to = d + dot(slope, c - uv) + s.x * float4(0, 1, 2, 3); half lit = 0;
    UNITY_UNROLL for (int y = 0; y < 4; y++)
    {
        float4 r;
        r.x = SAMPLE_TEXTURE2D_LOD(tex, smp, c + g * float2(0, y), 0).r; r.y = SAMPLE_TEXTURE2D_LOD(tex, smp, c + g * float2(1, y), 0).r;
        r.z = SAMPLE_TEXTURE2D_LOD(tex, smp, c + g * float2(2, y), 0).r; r.w = SAMPLE_TEXTURE2D_LOD(tex, smp, c + g * float2(3, y), 0).r;
        lit += dot((half4)step(to + s.y * y, r), wx) * wy[y];
    }
    return lit * (1.0h / 36.0h);
}
#if defined(QS_LITE_SOFTC) || defined(QS_LITE_SOFT)
    #define QS_SOFTK 1
    #define QS_SOFTK_CAN 1
    #define QS_EDGE(tex, uv, d, t, slope, k) QSSoft(TEXTURE2D_ARGS(tex, sampler##tex), uv, d, t, slope, k)
#elif QS_FULL
    #define QS_SOFTK _QS_Soft
    #define QS_SOFTK_CAN 1
    #define QS_EDGE(tex, uv, d, t, slope, k) QSEither(TEXTURE2D_ARGS(tex, sampler##tex), uv, d, t, slope, k)
    half QSEither(TEXTURE2D_PARAM(tex, smp), float2 uv, float d, float2 t, float2 slope, float k)
    {
        UNITY_BRANCH if (_QS_Soft > 0.5) return QSSoft(TEXTURE2D_ARGS(tex, smp), uv, d, t, slope, k);
        return QSPcf(TEXTURE2D_ARGS(tex, smp), uv, d, t);
    }
#else
    #define QS_SOFTK 0
    #define QS_SOFTK_CAN 0
    #define QS_EDGE(tex, uv, d, t, slope, k) QSPcf(TEXTURE2D_ARGS(tex, sampler##tex), uv, d, t)
#endif
float2 QSTilt(float4x4 m, float3 nrm, float ndl)
{
    float3 r0 = m[0].xyz, r1 = m[1].xyz;
    return float2(dot(nrm, r0) / dot(r0, r0), dot(nrm, r1) / dot(r1, r1)) / max(ndl, 0.2);
}

// A surface the light only grazes gets further away a lot within one map texel: allow for that, or it draws lines on itself.
float QSSlope(float ndl) { return min(sqrt(saturate(1 - ndl * ndl)) / max(ndl, 0.05), 4) * 1.5; }

float4 _QS_SMParams; // x: world size of one shadow-map texel (m), far half
float4 _QS_SMNear;   // the close-up half, around you: xy: its middle in the far one, z: how much closer, w: world size of one texel (m)

// Sun: world-space map along the light direction. Two halves side by side: a close-up one around you, where your own shadow
// always falls, and one for everything else.
// It is kept packed: only the squares with something in them exist. The small copy says how far each one was moved.
float4 _QS_SMPack;   // xy: whole map -> packed one, zw: one square of it
// Soft edges only ever look at points 2.3 cm apart, always the same ones. So with them the map has just those points: one small picture of everything
// around you instead of 8 million points, of which nearly 8 million were never read. x: 1 = that one is in use, y: one of its points.
float4 _QS_SMFew;
#if defined(QS_SQUARES) || QS_FULL
    #define QS_FEW (_QS_SMFew.x > 0.5)
#else
    #define QS_FEW (QS_SOFTK > 0)
#endif
struct QSSunAt { float2 suv, move; bool nearby; int quick; float d; };
QSSunAt QSSunLook(float3 w)
{
    QSSunAt o;
    float2 suv = mul(_QS_SM, float4(w, 1)).xy, nuv = (suv - _QS_SMNear.xy) * _QS_SMNear.z;
    o.nearby = max(abs(nuv.x), abs(nuv.y)) < 0.48;
    o.suv = o.nearby && !QS_FEW ? nuv + 0.5 : suv;
    o.d = dot(w - _QS_SMOrigin.xyz, _QS_SMDir.xyz);
    float2 at = QS_FEW ? suv : float2(saturate(o.suv.x) * 0.4999 + (o.nearby ? 0 : 0.5), o.suv.y);
    float4 q = _QS_SMTiles.z < 0.5 ? float4(-1000, 1000, 0, 0) : LOAD_TEXTURE2D_LOD(_QS_SMTile, int2(clamp(at * _QS_SMTiles.xy, 0, _QS_SMTiles.xy - 1)), 0);
    o.move = q.zw;
    o.quick = any(abs(o.suv - 0.5) > 0.52) || q.x >= o.d ? QS_LIT : q.y < o.d - 0.6 ? QS_DARK : QS_LOOK;
    return o;
}
half QSSunShadow(QSSunAt o, float3 nrm, float vd)
{
    // Only surfaces that face the light get a cast shadow; it fades out on sides lit at a glancing angle, so a
    // hand over the edge of a crate doesn't smear a long shadow down its side.
    float ndl = dot(nrm, -_QS_SMDir.xyz);
    half face = saturate((ndl - 0.08) * 4);
    if (face <= 0) return 1;
    // Push the lookup off the surface along its normal: stops the surface shadowing itself (light/dark stripes on guns).
    // Close to your eyes (your own body, held items) a shadow-map texel covers many screen pixels and the body copy
    // shadows the body: push further off the surface and blur wider there, so it looks smooth instead of pixely.
    float close = lerp(3.0, 1.0, saturate((vd - 0.4) / 1.6));
    float zoom = o.nearby && !QS_FEW ? _QS_SMNear.z : 1, texel = o.nearby ? _QS_SMNear.w : _QS_SMParams.x; // (texel: always as if it were the big map)
    float push = max(texel * 1.5, 0.006 + 0.006 * QS_SOFTK) * close;
    float2 suv = o.suv + float2(dot(_QS_SM[0].xyz, nrm), dot(_QS_SM[1].xyz, nrm)) * (push * zoom);
    float2 edge = min(suv, 1 - suv);
    if (edge.x <= 0 || edge.y <= 0) return 1;
    float d = o.d + push * dot(nrm, _QS_SMDir.xyz) - _QS_SMOpts.z * close - texel * QSSlope(ndl);
    half lit = 0;
#if QS_SOFTK_CAN
    UNITY_BRANCH if (o.quick != QS_DARK && QS_FEW) lit = QSSoft(TEXTURE2D_ARGS(_QS_SMTex, sampler_QS_SMTex), suv, d, _QS_SMFew.y, QSTilt(_QS_SM, nrm, ndl), 1);
#endif
#if !defined(QS_LITE_SOFTC) && !defined(QS_LITE_SOFT)
    // One bilinear-filtered comparison (4 texels): a crisp edge one shadow-map texel wide. The old "4 quick samples,
    // then blur near edges" left a sharp edge with a second, lighter ring around it; this is sharper and 4x cheaper.
    UNITY_BRANCH if (o.quick != QS_DARK && !QS_FEW)
    {
        suv.x = suv.x * 0.5 + (o.nearby ? 0 : 0.5);
        qsMove = o.move * _QS_SMPack.zw;
        lit = QSPcf(TEXTURE2D_ARGS(_QS_SMTex, sampler_QS_SMTex), suv * _QS_SMPack.xy + qsMove, d, _QS_SMPack.zw * (_QS_SMDir.w * 64));
        qsMove = 0;
    }
#endif
    half shade = (1 - lit) * face * (o.nearby ? 1 : saturate(min(edge.x, edge.y) * 10)); // fade out near the edge of the map
    return 1 - shade * _QS_SMOrigin.w;
}

// Walls, floors and fixed objects: their own, larger map that is only redrawn now and then.
TEXTURE2D(_QS_SWTex); SAMPLER(sampler_QS_SWTex);
float4x4 _QS_SW;      // world -> wall map uv (xy)
float4 _QS_SWOrigin;  // xyz: light-side origin, w: darkness (0 = off)
float4 _QS_SWDir;     // xyz: light direction, w: 1 / map size
float4 _QS_SWParams;  // x: world size of one texel (m) in a map with all its dots, y: how many dots of this one lie between two points of a soft edge
// A sunny floor or wall is in its own map too, and lies at a slant in there: the nearest thing in the square is always nearer than most of it, so
// the look above never said "lit" and nearly every pixel of a level went the long way for nothing. This copy knows how the surface in each square
// runs (x: how far away in the middle, yz: how that changes per square, w: the most anything there and around it sticks out towards the light).
// Not further away than that (the real look below lets at least 6 cm pass): nothing is in between.
TEXTURE2D(_QS_SWPlane);
int QSWallLook(float3 w)
{
    float2 uv = mul(_QS_SW, float4(w, 1)).xy; float d = dot(w - _QS_SWOrigin.xyz, _QS_SWDir.xyz);
    if (any(abs(uv - 0.5) > 0.51)) return QS_LIT;
    int q = QSQuick(_QS_SWTile, _QS_SWTiles, uv, d);
    UNITY_BRANCH if (q == QS_LOOK && _QS_SWTiles.w > 0.5)
    {
        float2 p = clamp(uv * _QS_SWTiles.xy, 0, _QS_SWTiles.xy - 0.001), c = floor(p);
        float4 f = LOAD_TEXTURE2D_LOD(_QS_SWPlane, int2(c), 0);
        if (d - 0.05 <= f.x + dot(f.yz, p - c - 0.5) + f.w) q = QS_LIT;
    }
    return q;
}
half QSWallShadow(float3 w, float3 nrm, half3 c, int quick)
{
    float ndl = dot(nrm, -_QS_SWDir.xyz);
    half face = saturate((ndl - 0.08) * 4);
    if (face <= 0) return 1;
    w += nrm * (_QS_SWParams.x * 2 + 0.01);
    float2 uv = mul(_QS_SW, float4(w, 1)).xy;
    float2 edge = min(uv, 1 - uv);
    if (edge.x <= 0 || edge.y <= 0) return 1;
    float d = dot(w - _QS_SWOrigin.xyz, _QS_SWDir.xyz) - 0.03 - _QS_SWParams.x * QSSlope(ndl), t = _QS_SWDir.w;
    half lit = 0;
    UNITY_BRANCH if (quick != QS_DARK) lit = QS_EDGE(_QS_SWTex, uv, d, t, QSTilt(_QS_SW, nrm, ndl), _QS_SWParams.y);
    // Levels already have many of these shadows painted into their light: don't darken what is dark already.
    half room = smoothstep(0.004, 0.05, dot(c, half3(0.3, 0.6, 0.1))); // (a wide range turned dark, rough floors into static)
    return 1 - (1 - lit) * face * room * smoothstep(0, 0.35, min(edge.x, edge.y)) * _QS_SWOrigin.w;
}

// Flashlight: a perspective map from the held flashlight, storing distance from the light.
TEXTURE2D(_QS_FLTex); SAMPLER(sampler_QS_FLTex);
float4x4 _QS_FLM;     // world -> flashlight clip
float4 _QS_FLPos;     // xyz: flashlight position, w: strength (0 = off)
float4 _QS_FLDir;     // xyz: beam direction, w: cos(outer half-angle)
float4 _QS_FLParams;  // x: range, y: 1/res, z: cos(inner half-angle), w: bias (m)
float4 _QS_FLParams2; // x: extra flashlight light on every surface (0 = off), y: reaches further, z: like _QS_SWParams.y, w: 1 = this is a lamp, with its walls in a map of their own
float4 _QS_FLCol;     // rgb: colour of that light, w: one dot of the map with its walls
TEXTURE2D(_QS_LSTex); SAMPLER(sampler_QS_LSTex);

bool QSFlashReaches(float3 w)
{
    float3 v = w - _QS_FLPos.xyz; float d2 = dot(v, v);
    return _QS_FLPos.w > 0 && d2 > 0.09 && d2 < _QS_FLParams.x * _QS_FLParams.x && dot(v, _QS_FLDir.xyz) > _QS_FLDir.w * sqrt(d2);
}
// Is there something in its way, or may there be?
bool QSFlashBlocked(float3 w)
{
    float4 c = mul(_QS_FLM, float4(w, 1));
    return c.w > 0 && QSQuick(_QS_FLTile, _QS_FLTiles, c.xy / c.w * 0.5 + 0.5, length(w - _QS_FLPos.xyz)) != QS_LIT;
}
// x: flashlight shadow (1 = not blocked), y: how strongly the flashlight lights this spot (0..1)
half2 QSFlash(float3 w, float3 nrm)
{
    UNITY_BRANCH if (_QS_FLPos.w <= 0) return half2(1, 0);
    float3 v = w - _QS_FLPos.xyz;
    float dist = length(v);
    if (dist < 0.3 || dist > _QS_FLParams.x) return half2(1, 0);
    float3 l = v / dist;
    float cosA = dot(l, _QS_FLDir.xyz);
    if (cosA <= _QS_FLDir.w) return half2(1, 0); // outside the beam
    // Gentle angle term: screen-space normals are noisy along edges, a hard cut made the light blotchy.
    half face = saturate(dot(nrm, -l) * 1.2 + 0.15);
    if (face <= 0) return half2(1, 0);
    float3 wo = w + nrm * (0.008 * dist + 0.02); // off the surface (more further away, texels grow with distance): no self-shadow stripes on hands
    float4 c = mul(_QS_FLM, float4(wo, 1));
    if (c.w <= 0) return half2(1, 0);
    float2 fuv = c.xy / c.w * 0.5 + 0.5;
    float2 edge = min(fuv, 1 - fuv);
    if (edge.x <= 0 || edge.y <= 0) return half2(1, 0);
    float d = length(wo - _QS_FLPos.xyz) - _QS_FLParams.w;
    float t = _QS_FLParams.y;
    // One bilinear-filtered comparison: crisp edges, no ring, cheap.
    half lit = 1;
#if !defined(QS_LAMP) // (there nothing is in the way, see SquaresFrag)
    int quick = QSQuick(_QS_FLTile, _QS_FLTiles, fuv, dist);
    UNITY_BRANCH if (quick != QS_LIT) lit = quick == QS_DARK ? 0 : QS_EDGE(_QS_FLTex, fuv, d - 0.008 * dist * QS_SOFTK, t, 0, _QS_FLParams2.z);
#endif
    // Smooth falloffs: soft beam edge and a light-like fade with distance (bright close, long gentle tail),
    // instead of straight lines that left bright bands and dark patches.
    half cone = smoothstep(_QS_FLDir.w, _QS_FLParams.z, cosA);
    float k = dist / (_QS_FLParams.x * (0.3 + _QS_FLParams2.y));
    half near = saturate(1 / (1 + k * k) - 0.05 * dist / _QS_FLParams.x);
    half beam = face * cone * near;
    // Where a wall already stops the lamp there is no light to add, and no shadow either (the level has that painted in).
    UNITY_BRANCH if (_QS_FLParams2.w > 0.5) beam *= QSPcf(TEXTURE2D_ARGS(_QS_LSTex, sampler_QS_LSTex), fuv, d - 0.04, _QS_FLCol.w);
    return half2(1 - (1 - lit) * beam * _QS_FLPos.w, lit * beam);
}

bool QSShadowOn() { return _QS_NoWorld < 0.5 && (_QS_SMOrigin.w > 0 || _QS_FLPos.w > 0); }
half3 QSShadow(float2 uv, half3 c)
{
    UNITY_BRANCH if (!QSShadowOn()) return 1;
    float raw = qsRaw;
    if (_ZBufferParams.x * raw + _ZBufferParams.y < (1.0 / 0.995)) return 1; // sky / nothing there (Linear01Depth > 0.995 without divide)
    float s0 = QSNear1(raw);
    float3 v = qsV.ray / s0, w = qsV.eye.xyz + v;
    // One look at each light first. Nothing in the way of any of them (most of the picture): done.
    QSSunAt sun = (QSSunAt)0; int wall = QS_LIT;
    UNITY_BRANCH if (_QS_SMOrigin.w > 0) sun = QSSunLook(w);
    UNITY_BRANCH if (_QS_SWOrigin.w > 0) wall = QSWallLook(w);
    bool flash = QSFlashReaches(w);
    if (sun.quick == QS_LIT && wall == QS_LIT && !flash) return 1;
    float3 nrm = QSNormal(uv, s0);
    half3 s = 1;
    UNITY_BRANCH if (sun.quick != QS_LIT) s = QSSunShadow(sun, nrm, length(v));
    // The darker of the two, never both on top of each other.
    UNITY_BRANCH if (wall != QS_LIT) s = min(s, QSWallShadow(w, nrm, c, wall));
    half2 f = half2(1, 0);
    UNITY_BRANCH if (flash) f = QSFlash(w, nrm);
    // Where the flashlight reaches, it lights up the sun shadow (a flashlight pointed into a shadow brightens it);
    // things blocking the beam still throw their own flashlight shadow.
    s = lerp(s, 1, saturate(f.y * 1.5));
    // QuestShade's own flashlight light on top: BONELAB's flashlight only lights materials that take extra lights, so whole
    // walls and floors stayed dark. This brightens every surface the beam actually reaches (not through blockers).
    // A lamp lights up dark things the most, and doesn't burn out what is bright already.
    half lift = lerp(1, 1.8 / (1 + 5 * dot(c, half3(0.3, 0.6, 0.1))), _QS_FLParams2.w);
    s *= f.x * (1 + f.y * _QS_FLParams2.x * lift * _QS_FLCol.rgb);
    // Menus and screens have no depth of their own: keep the shadow of what is behind them off them.
    UNITY_BRANCH if (_QS_Panels.x > 0) s = lerp(s, 1, QSPanels(qsV.eye.xyz, w));
    return s;
}
#if defined(QS_LAMP)
// QSShadow for where only a lamp or the flashlight reaches, with nothing in its way: what is left of all that is the light it adds.
half3 QSLampLight(float2 uv, half3 c)
{
    UNITY_BRANCH if (!QSShadowOn()) return 1;
    if (_ZBufferParams.x * qsRaw + _ZBufferParams.y < (1.0 / 0.995)) return 1;
    float s0 = QSNear1(qsRaw);
    float3 w = qsV.eye.xyz + qsV.ray / s0;
    if (!QSFlashReaches(w)) return 1;
    half2 f = QSFlash(w, QSNormal(uv, s0));
    half lift = lerp(1, 1.8 / (1 + 5 * dot(c, half3(0.3, 0.6, 0.1))), _QS_FLParams2.w);
    half3 s = f.x * (1 + f.y * _QS_FLParams2.x * lift * _QS_FLCol.rgb);
    UNITY_BRANCH if (_QS_Panels.x > 0) s = lerp(s, 1, QSPanels(qsV.eye.xyz, w));
    return s;
}
#endif
float FocusDist()
{
    float f = _QS_Dof.y;
    UNITY_BRANCH if (f <= 0)
    {
        float r = _QS_DofAF.z * 0.25;
        f = min(min(SceneDist(_QS_DofAF.xy), min(SceneDist(_QS_DofAF.xy + float2(r, 0)), SceneDist(_QS_DofAF.xy - float2(r, 0)))),
                min(SceneDist(_QS_DofAF.xy + float2(0, r)), SceneDist(_QS_DofAF.xy - float2(0, r))));
    }
    return clamp(f, 0.05, 60.0);
}
half CoC(float d, float f)
{
    return d >= f ? pow(saturate((d - f) / d * _QS_Dof.x), max(_QS_Dof.z, 0.1))
                  : pow(saturate((f - d) / f), max(_QS_Dof.w, 0.1)) * _QS_DofAF.w;
}
#endif // !defined(QS_NO_RAY)

float4 _QS_Live; // x: glow or lens flare on, y: far things blurred, z: how wide, w: how much bright spots stand out in it
#if QS_GLOW
TEXTURE2D_X(_QS_GlowTex); SAMPLER(sampler_QS_GlowTex); half _QS_GlowOn; // 0 until there is one
#endif
float4 _QS_God;
float4 _QS_SunL;
float4 _QS_SunR;
float4 _QS_LiveDirt;  // headset lens dirt, x: strength
float4 _QS_Zoom;      // x: 1 / zoom (0 = off)
float4 _QS_ZoomC;     // straight ahead in each eye: xy left, zw right
float2 QSZoom(float2 uv)
{
    UNITY_BRANCH if (_QS_Zoom.x > 0)
    {
        float2 c = unity_StereoEyeIndex == 0 ? _QS_ZoomC.xy : _QS_ZoomC.zw;
        uv = c + (uv - c) * _QS_Zoom.x;
    }
    return uv;
}
#define QS_ZOOM(uv) QSZoom(uv)

float4 _QS_OvMid; // straight ahead in each eye: xy left, zw right
#define QS_OVMID (unity_StereoEyeIndex == 0 ? _QS_OvMid.xy : _QS_OvMid.zw)

// ---- Dust on the glass in front of your eyes: out-of-focus specks that light up when something bright is near them.
// Placed from the middle of each eye's view, so both eyes see every speck in the same spot and it doesn't go double.
// Each speck is lit as a whole (the light is measured around its centre), so lamps don't leave ghost copies on it.
float4 QSHash4(float2 p)
{
    float4 q = frac(float4(p.xyxy) * float4(0.1031, 0.1030, 0.0973, 0.1099));
    q += dot(q, q.wzxy + 33.33);
    return frac((q.xxyz + q.yzzw) * q.zywx);
}
half3 QSDust(half3 c, float2 uv, float cells, float seed, half amount, half share)
{
    float2 asp = float2(_QS_SrcTexel.z / max(_QS_SrcTexel.w, 1), 1);
    float2 mid = QS_OVMID;
    float2 p = (uv - mid) * asp * cells + seed * 7.31;
    float2 id = floor(p);
    float4 h = QSHash4(id + seed * 19.7);
    if (h.x > share) return c;
    float4 k = QSHash4(id.yx + seed * 3.1 + 41.0);
    float2 at = id + 0.5 + (h.yz - 0.5) * 0.4;
    float2 o = p - at;
    float r = lerp(0.07, 0.27, h.w * h.w);
    float an = atan2(o.y, o.x);
    float d = length(o * float2(1, lerp(0.75, 1.2, k.x))) / (r * (1 + 0.10 * sin(an * 2 + k.y * 40) + 0.06 * sin(an * 5 + k.z * 40)));
    if (d >= 1) return c;
    // Bright rim, duller middle, soft edge: how a speck looks when it is far too close to focus on.
    half m = smoothstep(1, 0.72, d) * lerp(0.6, 1, smoothstep(0.35, 0.85, d)) * lerp(0.35, 1, k.w);
    float2 cuv = mid + (at - seed * 7.31) / (cells * asp);
    half3 g = 0;
    UNITY_LOOP for (int q = 0; q < 9; q++)
    {
        float qa = q * 2.3999632 + k.x * 6.28, qr = sqrt((q + 0.5) / 9.0) * 0.17;
        half3 s = min(FetchRaw(saturate(cuv + float2(cos(qa), sin(qa)) * qr / asp)), 4);
        g += s * smoothstep(0.8, 1.0, max(s.r, max(s.g, s.b)));
    }
    // Nothing bright near it: the speck can't be seen at all.
    return c + g * (m * amount * 0.07);
}

#if QS_FULL
// Headset depth of field: only what is further away than what you look at goes soft. Near things stay sharp (blurred hands are
// what made it hard to look at), and it comes in gently.
float QSFarBlur(float d, float f) { return smoothstep(0, 1, (d / max(f, 0.3) - 1.4) / 3.0) * saturate(_QS_Dof.x); }
#endif

half3 FetchMainFrom(half3 c, float2 uv)
{
#if QS_SKY
    c = QSSkyOnly(c, uv);
#endif
#if defined(QS_MBLUR)
    c = QSStreak(c, uv);
#endif
#if QS_FULL
    bool dof = _QS_Live.y > 0 && _QS_Dof.x > 0;
    QSGeo g = (QSGeo)0;
    UNITY_BRANCH if (dof || QSWorldOn())
    {
        g = QSGetGeo(uv);
        half3 raw0 = c;
        c = QSWorldFx(c, uv, g);
        UNITY_BRANCH if (dof)
        {
            float f = FocusDist();
            float R = QSFarBlur(SceneDist(uv), f) * _QS_Live.z * (1 - g.panel);
            UNITY_BRANCH if (R >= 0.6)
            {
                half3 acc = raw0; half wsum = 1;
                UNITY_LOOP for (int k = 0; k < 18; k++)
                {
                    float r = sqrt((k + 0.5) / 18.0) * R;
                    float th = k * 2.39996323;
                    float2 o = uv + float2(cos(th), sin(th)) * r * _QS_SrcTexel.xy;
                    half3 s = min(FetchRaw(o), 8);
                    // Something sharp in front must not smear into the blur behind it.
                    half w = saturate(QSFarBlur(SceneDist(o), f) * _QS_Live.z - r + 1.0);
                    w *= 1 + min(_QS_Live.w * max(s.r, max(s.g, s.b)), 1);
                    acc += s * w; wsum += w;
                }
                // Only the difference is added: clouds and puddles stay where they are.
                c = max(c + (acc / wsum - raw0) * saturate(R - 0.6), 0);
            }
        }
    }
    UNITY_BRANCH if (_QS_LiveDirt.x > 0 && g.panel < 0.5)
    {
        c = QSDust(c, uv, 7, 1, _QS_LiveDirt.x, 0.5);
        c = QSDust(c, uv, 13, 2, _QS_LiveDirt.x * 0.8, 0.45);
        c = QSDust(c, uv, 24, 3, _QS_LiveDirt.x * 0.7, 0.35);
    }
#endif
#if QS_GLOW
    // Glow and lens flare are worked out beforehand, in small pictures (HeadGlow.cs). All that's left here is one look per pixel.
    UNITY_BRANCH if (_QS_Live.x > 0) c += saturate(1 - c) * SAMPLE_TEXTURE2D_X_LOD(_QS_GlowTex, sampler_QS_GlowTex, uv, 0).rgb * _QS_GlowOn;
#endif
#if QS_FULL
    UNITY_BRANCH if (_QS_God.x > 0)
    {
        float4 sun = unity_StereoEyeIndex == 0 ? _QS_SunL : _QS_SunR;
        UNITY_BRANCH if (sun.z > 0.001)
        {
            float2 d = (sun.xy - uv) * (_QS_God.y / 10.0);
            float j = frac(sin(dot(uv * 431.7, float2(12.9898, 78.233))) * 43758.5453);
            float2 p = uv + d * j;
            half3 acc = 0; half w = 1;
            UNITY_UNROLL for (int g = 0; g < 10; g++)
            {
                half3 s = FetchRaw(p);
                half br = max(s.r, max(s.g, s.b));
                acc += s * saturate((br - _QS_God.z) * 4) * w;
                w *= 0.88; p += d;
            }
            c += acc * (_QS_God.x * sun.z / 10.0);
        }
    }
#endif
    return c;
}

#if !defined(QS_NO_RAY)
// How much the open menu covers this pixel.
half QSMenu(float2 uv)
{
    float2 off = uv - qsV.uv;
    float3 dir = qsV.ray + qsV.rayX * off.x + qsV.rayY * off.y; float len = max(length(dir), 1e-6);
    return QSPanelHit(_QS_Panel0, 1, qsV.eye.xyz, dir / len, len / max(QSNear1(qsRaw), 1e-6));
}
#if !defined(QS_LIGHT) // (while a menu needs this, the whole picture is done by the big program, see HeadPass.cs)
#define QS_MENU(uv) QSMenu(uv)
#endif
#endif
#define QS_FETCH(uv) FetchRaw(uv)
#define QS_FETCH_MAIN_FROM(c, uv) FetchMainFrom(c, uv)
#include "QSEffects.hlsl"

#if defined(QS_PREPASS) && !defined(QS_NO_RAY)
half4 Prepass(float2 uv)
{
    half3 c = FetchSrc(uv);
    c = (any(isnan(c)) || any(isinf(c))) ? half3(0, 0, 0) : min(max(c, 0), 32);
#if QS_SHADOWS
    c *= QSShadow(uv, c); // shadows in camera photos/videos (the camera uses this pass when bloom / depth of field are on)
#endif
#if QS_FULL
    UNITY_BRANCH if (QSWorldOn()) c = QSWorldFx(c, uv, QSGetGeo(uv));
#elif QS_SKY
    c = QSSkyOnly(c, uv);
#endif
    half coc = 0;
    UNITY_BRANCH if (_QS_Dof.x > 0)
    {
    #if QS_SHADOWS || QS_SKY
        float dEye = LinearEyeDepth(qsRaw, _ZBufferParams);
    #else
        float dEye = SceneDist(uv);
    #endif
        coc = CoC(dEye, FocusDist());
    }
    coc = isnan(coc) ? 0 : saturate(coc);
    c = min(max(c, 0.0h), 32.0h);
    return half4(c, coc);
}
#endif

half4 Fragment(QSVary input) : SV_Target
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
#if !defined(QS_NO_RAY)
    qsV = input; qsRaw = 0;
#if QS_SHADOWS || QS_SKY || defined(QS_LAMP) || defined(QS_MBLUR)
    qsRaw = SampleSceneDepth(input.uv);
#endif
#endif
#if defined(QS_PREPASS) && !defined(QS_NO_RAY)
    return Prepass(input.uv);
#else
    half4 outc = half4(QSStack(input.uv, input.positionCS.xy), 1);
#if QS_SHADOWS && !defined(QS_NO_RAY)
    outc.rgb *= QSShadow(input.uv, outc.rgb);
#elif defined(QS_LAMP) && !defined(QS_NO_RAY)
    outc.rgb *= QSLampLight(input.uv, outc.rgb);
#endif
    #ifdef _LINEAR_TO_SRGB_CONVERSION
    outc = LinearToSRGB(outc);
    #endif
    return outc;
#endif
}

#if defined(QS_SQUARES)
// One pixel per square of the picture: can there be a shadow in it at all? Sixteen spots, each with the same first look every pixel does.
struct QSSqOut { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 ray : TEXCOORD1; nointerpolation float4 eye : TEXCOORD2; nointerpolation float3 rayX : TEXCOORD3; nointerpolation float3 rayY : TEXCOORD4; UNITY_VERTEX_OUTPUT_STEREO };
struct QSSqIn { uint id : SV_VertexID; UNITY_VERTEX_INPUT_INSTANCE_ID };
QSSqOut SquaresVert(QSSqIn i)
{
    QSSqOut o = (QSSqOut)0;
    UNITY_SETUP_INSTANCE_ID(i);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
    o.positionCS = GetQuadVertexPosition(i.id); o.positionCS.xy = o.positionCS.xy * float2(2, -2) + float2(-1, 1);
    o.uv = GetQuadTexCoord(i.id); // the same place in the picture that is read, nothing gets turned over
    QSRayBasis(o.uv, o.ray, o.eye, o.rayX, o.rayY);
    return o;
}
// All sixteen distances are asked for at once (hiding depth latency in parallel), then sun/wall/lamp tile checks, using invSq and no-divide sky test.
half4 SquaresFrag(QSSqOut i) : SV_Target
{
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
    float2 invSq = 1.0 / _QS_Squares.xy;
    float3 w[16]; half see[16]; half mark = 0, hidden = 1; int k;
    UNITY_UNROLL for (k = 0; k < 16; k++)
    {
        // A little turned, so thin straight things don't fall in between.
        float2 g = float2(k & 3, k >> 2), off = ((g - 1.5) * 0.25 + (float2(g.y, 3 - g.x) - 1.5) * 0.0625) * invSq;
        float raw = QSDepthAt(i.uv + off);
        w[k] = i.eye.xyz + (i.ray + i.rayX * off.x + i.rayY * off.y) / QSNear1(raw);
        see[k] = (_ZBufferParams.x * raw + _ZBufferParams.y) < (1.0 / 0.995) ? 0.0h : 1.0h;
        // What the lens never shows is covered up right at the eye before the level is drawn. Nothing else can be that close.
    #if UNITY_REVERSED_Z
        hidden = raw >= 0.99999 ? hidden : 0;
    #else
        hidden = raw <= 0.00001 ? hidden : 0;
    #endif
    }
    UNITY_BRANCH if (_QS_SMOrigin.w > 0) UNITY_UNROLL for (k = 0; k < 16; k++) mark = max(mark, QSSunLook(w[k]).quick != QS_LIT ? see[k] : 0.0h);
    UNITY_BRANCH if (_QS_SWOrigin.w > 0)
    {
        float2 swMax = _QS_SWTiles.xy - 0.001;
        UNITY_UNROLL for (k = 0; k < 16; k++)
        {
            // (QSWallLook without its way out in the middle.)
            float2 uv = mul(_QS_SW, float4(w[k], 1)).xy, p = clamp(uv * _QS_SWTiles.xy, 0, swMax), c = floor(p);
            float d = dot(w[k] - _QS_SWOrigin.xyz, _QS_SWDir.xyz); float2 t = LOAD_TEXTURE2D_LOD(_QS_SWTile, int2(c), 0).rg; float4 f = LOAD_TEXTURE2D_LOD(_QS_SWPlane, int2(c), 0);
            bool can = _QS_SWTiles.z > 0.5, dark = can && t.y < d - 0.6;
            bool lit = any(abs(uv - 0.5) > 0.51) || (can && t.x >= d) || (_QS_SWTiles.w > 0.5 && !dark && d - 0.05 <= f.x + dot(f.yz, p - c - 0.5) + f.w);
            mark = max(mark, lit ? 0.0h : see[k]);
        }
    }
    UNITY_BRANCH if (_QS_FLPos.w > 0)
    {
        float2 flMax = _QS_FLTiles.xy - 1.0;
        UNITY_UNROLL for (k = 0; k < 16; k++)
        {
            float4 c = mul(_QS_FLM, float4(w[k], 1)); float2 t = LOAD_TEXTURE2D_LOD(_QS_FLTile, int2(clamp((c.xy / max(c.w, 1e-5) * 0.5 + 0.5) * _QS_FLTiles.xy, 0, flMax)), 0).rg;
            bool blocked = c.w > 0 && (_QS_FLTiles.z < 0.5 || t.x < length(w[k] - _QS_FLPos.xyz));
            mark = max(mark, QSFlashReaches(w[k]) ? see[k] * (blocked ? 1.0h : 0.5h) : 0.0h);
        }
    }
    return half4(hidden > 0.5 ? 0.12 : mark, 0, 0, 1); // 0.12: nobody can see this square, no program draws it
}
#endif
