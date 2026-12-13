Shader "Hidden/QuestShade/FinalBlit"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline"}
        LOD 100

        Pass
        {
            Name "QuestShadeBlit"
            ZTest Always
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex FullscreenVert
            #pragma fragment Fragment
            #pragma multi_compile_fragment _ _LINEAR_TO_SRGB_CONVERSION
            #pragma target 4.5
            #pragma multi_compile_local _ QS_PROCEDURAL
            #if defined(QS_PROCEDURAL)
                #define _USE_DRAW_PROCEDURAL 1
            #endif
            #pragma multi_compile_fragment _ _RECONSTRUCT_VRS_TILES
            #pragma multi_compile_fragment _ _VRS_MASK_MODE
            #pragma multi_compile_local _ QS_STEREO_MULTIVIEW QS_STEREO_INSTANCING
            #pragma multi_compile_local_fragment _ QS_PREPASS
            // Small versions of this pass. A Quest GPU pays for code it doesn't even run (a big shader needs more registers than it has and
            // spills them to memory: 2.0.1 ran at 10-15 fps with everything switched off), so what isn't in use is left out of the program.
            // none = everything, QS_LITE = colours only, QS_LITE_SHADOW = + crisp shadows, QS_LITE_BLOOM = + headset bloom.
            #pragma multi_compile_local_fragment _ QS_LITE QS_LITE_SHADOW QS_LITE_BLOOM
            #if defined(QS_LITE)
                #define QS_SHADOWS 0
                #define QS_BLOOM 0
                #define QS_FULL 0
            #elif defined(QS_LITE_SHADOW)
                #define QS_SHADOWS 1
                #define QS_BLOOM 0
                #define QS_FULL 0
            #elif defined(QS_LITE_BLOOM)
                #define QS_SHADOWS 1
                #define QS_BLOOM 1
                #define QS_FULL 0
            #else
                #define QS_SHADOWS 1
                #define QS_BLOOM 1
                #define QS_FULL 1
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

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            float4 _QS_Dof;
            float4 _QS_DofAF;
            float SceneDist(float2 uv) { return LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams); }

            half3 FetchRaw(float2 uv) { return SAMPLE_TEXTURE2D_X_LOD(_SourceTex, sampler_SourceTex, uv, 0).rgb; }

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

            #include "QSWorld.hlsl"

            // Soft version: nine gathers read 6x6 shadow-map texels, weighted by a smooth bump about 5 texels wide. The edge fades with no
            // steps, bands or second outline. (Five scattered copies of the crisp one, as in the first 2.0 beta, left ghost edges.)
            // slope: how the surface's own depth changes across the map, so a floor isn't compared with the wrong height and shades itself.
            half QSSoft(TEXTURE2D_PARAM(tex, smp), float2 uv, float d, float t, float2 slope)
            {
                float2 p = uv / t - 0.5, b = floor(p), f = p - b;
                half3 wa, wb, wc, wd; // weight of texel -2..3 on each axis: (x even, x odd, y even, y odd)
                float3 ex = float3(-2, 0, 2) - f.x, ox = float3(-1, 1, 3) - f.x, ey = float3(-2, 0, 2) - f.y, oy = float3(-1, 1, 3) - f.y;
                const float k = 1.0 / (2.9 * 2.9);
                ex = saturate(1 - ex * ex * k); ox = saturate(1 - ox * ox * k); ey = saturate(1 - ey * ey * k); oy = saturate(1 - oy * oy * k);
                wa = ex * ex; wb = ox * ox; wc = ey * ey; wd = oy * oy;
                half lit = 0;
                UNITY_UNROLL for (int y = 0; y < 3; y++)
                    UNITY_UNROLL for (int x = 0; x < 3; x++)
                    {
                        float2 c = (b + float2(x, y) * 2 - 1) * t; // the corner shared by four texels
                        float dc = d + dot(slope, c - uv);
                        float2 h = slope * (t * 0.5);
                        // Gather order: (-,+) (+,+) (+,-) (-,-)
                        half4 l = GATHER_RED_TEXTURE2D(tex, smp, c) >= dc + float4(h.y - h.x, h.x + h.y, h.x - h.y, -h.x - h.y) ? 1 : 0;
                        lit += dot(l, half4(wa[x] * wd[y], wb[x] * wd[y], wb[x] * wc[y], wa[x] * wc[y]));
                    }
                return lit / (dot(wa + wb, 1) * dot(wc + wd, 1));
            }

            // 1 = lit, 0 = shadowed, with bilinear blending between the 4 nearest shadow-map texels.
            half QSLit(float2 uv, float d, float t)
            {
                float2 p = uv / t - 0.5;
                float2 f = frac(p);
                float2 b = (floor(p) + 0.5) * t;
                half a0 = SAMPLE_TEXTURE2D_LOD(_QS_SMTex, sampler_QS_SMTex, b, 0).r >= d ? 1 : 0;
                half a1 = SAMPLE_TEXTURE2D_LOD(_QS_SMTex, sampler_QS_SMTex, b + float2(t, 0), 0).r >= d ? 1 : 0;
                half a2 = SAMPLE_TEXTURE2D_LOD(_QS_SMTex, sampler_QS_SMTex, b + float2(0, t), 0).r >= d ? 1 : 0;
                half a3 = SAMPLE_TEXTURE2D_LOD(_QS_SMTex, sampler_QS_SMTex, b + float2(t, t), 0).r >= d ? 1 : 0;
                return lerp(lerp(a0, a1, f.x), lerp(a2, a3, f.x), f.y);
            }

            float4 _QS_SMParams; // x: world size of one shadow-map texel (m), y: 1 = soft edges (0 = crisp)

            // Sun: world-space map along the light direction.
            half QSSunShadow(float3 w, float3 nrm, float vd)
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
                w += nrm * (_QS_SMParams.x * 1.5 * close);
                float2 suv = mul(_QS_SM, float4(w, 1)).xy;
                float2 edge = min(suv, 1 - suv);
                if (edge.x <= 0 || edge.y <= 0) return 1;
                float d = dot(w - _QS_SMOrigin.xyz, _QS_SMDir.xyz) - _QS_SMOpts.z * close;
                float t = _QS_SMDir.w;
                half lit;
            #if QS_FULL
                UNITY_BRANCH if (_QS_SMParams.y > 0)
                {
                    float3 r0 = _QS_SM[0].xyz, r1 = _QS_SM[1].xyz;
                    float2 slope = float2(dot(nrm, r0) / dot(r0, r0), dot(nrm, r1) / dot(r1, r1)) / max(ndl, 0.2);
                    lit = QSSoft(TEXTURE2D_ARGS(_QS_SMTex, sampler_QS_SMTex), suv, d, t, slope);
                }
                else
            #endif
                lit = QSLit(suv, d, t);
                half shade = (1 - lit) * face * saturate(min(edge.x, edge.y) * 10); // fade out near the edge of the map
                return 1 - shade * _QS_SMOrigin.w;
            }

            // Flashlight: a perspective map from the held flashlight, storing distance from the light.
            TEXTURE2D(_QS_FLTex); SAMPLER(sampler_QS_FLTex);
            float4x4 _QS_FLM;     // world -> flashlight clip
            float4 _QS_FLPos;     // xyz: flashlight position, w: strength (0 = off)
            float4 _QS_FLDir;     // xyz: beam direction, w: cos(outer half-angle)
            float4 _QS_FLParams;  // x: range, y: 1/res, z: cos(inner half-angle), w: bias (m)
            float4 _QS_FLParams2; // x: extra flashlight light on every surface (0 = off), z: 1 = soft edges
            float _QS_FLURP;      // 1 = the engine is drawing a shadow map for the flashlight (slice 0)
            TEXTURE2D_SHADOW(_AdditionalLightsShadowmapTexture); SAMPLER_CMP(sampler_AdditionalLightsShadowmapTexture);
            float4x4 _AdditionalLightsWorldToShadow[4];

            // x: flashlight shadow (1 = not blocked), y: how strongly the flashlight lights this spot (0..1)
            half QSLitFL(float2 uv, float d, float t)
            {
                float2 p = uv / t - 0.5;
                float2 f = frac(p);
                float2 b = (floor(p) + 0.5) * t;
                half a0 = SAMPLE_TEXTURE2D_LOD(_QS_FLTex, sampler_QS_FLTex, b, 0).r >= d ? 1 : 0;
                half a1 = SAMPLE_TEXTURE2D_LOD(_QS_FLTex, sampler_QS_FLTex, b + float2(t, 0), 0).r >= d ? 1 : 0;
                half a2 = SAMPLE_TEXTURE2D_LOD(_QS_FLTex, sampler_QS_FLTex, b + float2(0, t), 0).r >= d ? 1 : 0;
                half a3 = SAMPLE_TEXTURE2D_LOD(_QS_FLTex, sampler_QS_FLTex, b + float2(t, t), 0).r >= d ? 1 : 0;
                return lerp(lerp(a0, a1, f.x), lerp(a2, a3, f.x), f.y);
            }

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
                // Smooth mode: normals come from screen depth, so every polygon got its own flat brightness. Lean on them less.
                if (_QS_FLParams2.z > 0) face = smoothstep(-0.1, 0.55, dot(nrm, -l));
                if (face <= 0) return half2(1, 0);
                float3 wo = w + nrm * (0.008 * dist + 0.02); // off the surface (more further away, texels grow with distance): no self-shadow stripes on hands
                float4 c = mul(_QS_FLM, float4(wo, 1));
                if (c.w <= 0) return half2(1, 0);
                float2 fuv = c.xy / c.w * 0.5 + 0.5;
                float2 edge = min(fuv, 1 - fuv);
                if (edge.x <= 0 || edge.y <= 0) return half2(1, 0);
                float d = length(wo - _QS_FLPos.xyz) - _QS_FLParams.w;
                float t = _QS_FLParams.y;
                half lit;
            #if QS_FULL
                UNITY_BRANCH if (_QS_FLParams2.z > 0) lit = QSSoft(TEXTURE2D_ARGS(_QS_FLTex, sampler_QS_FLTex), fuv, d - 0.008 * dist, t, 0);
                else
            #endif
                lit = QSLitFL(fuv, d, t);
                // Level geometry (walls, floors...) from the engine's own shadow map for this flashlight, so light and shadows
                // don't pass through walls. Our map above covers you, held items and props.
                UNITY_BRANCH if (_QS_FLURP > 0.5)
                {
                    float4 sc = mul(_AdditionalLightsWorldToShadow[0], float4(wo, 1));
                    if (sc.w > 0)
                    {
                        sc.xyz /= sc.w;
                        if (sc.x > 0 && sc.x < 1 && sc.y > 0 && sc.y < 1)
                            lit *= SAMPLE_TEXTURE2D_SHADOW(_AdditionalLightsShadowmapTexture, sampler_AdditionalLightsShadowmapTexture, sc.xyz);
                    }
                }
                // Smooth falloffs: soft beam edge and a light-like fade with distance (bright close, long gentle tail),
                // instead of straight lines that left bright bands and dark patches.
                half cone = smoothstep(_QS_FLDir.w, _QS_FLParams.z, cosA);
                float k = dist / (_QS_FLParams.x * 0.3);
                half near = saturate(1 / (1 + k * k) - 0.05 * dist / _QS_FLParams.x);
                half beam = face * cone * near;
                return half2(1 - (1 - lit) * beam * _QS_FLPos.w, lit * beam);
            }

            bool QSShadowOn() { return _QS_NoWorld < 0.5 && (_QS_SMOrigin.w > 0 || _QS_FLPos.w > 0); }
            half QSShadow(QSGeo g)
            {
                UNITY_BRANCH if (!QSShadowOn()) return 1;
                if (g.sky || g.panel > 0.99) return 1;
                float3 w = g.w, nrm = g.nrm, wn = g.wn;
                half s = 1;
                UNITY_BRANCH if (_QS_SMOrigin.w > 0) s = QSSunShadow(w, nrm, distance(w, wn));
                half2 f = QSFlash(w, nrm);
                // Where the flashlight reaches, it lights up the sun shadow (a flashlight pointed into a shadow brightens it);
                // things blocking the beam still throw their own flashlight shadow.
                // _QS_FLParams2.y = 1 for a map lamp: it only throws shadows, it doesn't light up the sun's shadows.
                s = lerp(s, 1, saturate(f.y * 1.5) * (1 - _QS_FLParams2.y));
                // QuestShade's own flashlight light on top: BONELAB's flashlight only lights materials that take extra lights, so whole
                // walls and floors stayed dark. This brightens every surface the beam actually reaches (not through blockers).
                return lerp(s * f.x * (1 + f.y * _QS_FLParams2.x), 1, g.panel);
            }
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

            float4 _QS_Live;
            float4 _QS_LiveBloom;
            float4 _QS_LiveTint;
            float4 _QS_LiveFlare;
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
                    g += s * smoothstep(0.35, 1.1, max(s.r, max(s.g, s.b)));
                }
                c *= 1 - m * 0.10 * saturate(amount);           // it also blocks a little
                return c + g * (m * amount * 0.055);
            }

            // Headset depth of field: only what is further away than what you look at goes soft. Near things stay sharp (blurred hands are
            // what made it hard to look at), and it comes in gently.
            float QSFarBlur(float d, float f) { return smoothstep(0, 1, (d / max(f, 0.3) - 1.4) / 3.0) * saturate(_QS_Dof.x); }

            half3 FetchMainFrom(half3 c, float2 uv)
            {
            #if QS_FULL
                bool dof = _QS_Live.y > 0 && _QS_Dof.x > 0;
                QSGeo g = (QSGeo)0;
                half sh = 1;
                UNITY_BRANCH if (dof || QSWorldOn() || QSShadowOn())
                {
                    g = QSGetGeo(uv);
                    sh = QSShadow(g);
                    half3 raw0 = c;
                    c = QSWorldFx(c * sh, uv, g);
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
                            // Only the difference is added: shadows, clouds and puddles stay where they are.
                            c = max(c + (acc / wsum - raw0) * (sh * saturate(R - 0.6)), 0);
                        }
                    }
                }
                UNITY_BRANCH if (_QS_LiveDirt.x > 0 && g.panel < 0.5)
                {
                    c = QSDust(c, uv, 7, 1, _QS_LiveDirt.x, 0.5);
                    c = QSDust(c, uv, 13, 2, _QS_LiveDirt.x * 0.8, 0.45);
                    c = QSDust(c, uv, 24, 3, _QS_LiveDirt.x * 0.7, 0.35);
                }
            #elif QS_SHADOWS
                UNITY_BRANCH if (QSShadowOn()) c *= QSShadow(QSGetGeo(uv));
            #endif
            #if QS_BLOOM
                UNITY_BRANCH if (_QS_Live.x > 0)
                {
                    half3 b = 0;
                    float2 rad = _QS_LiveBloom.z * float2(_QS_SrcTexel.w * _QS_SrcTexel.x, 1);
                    half knee = max(_QS_LiveBloom.y, 1e-4);
                    float2 cell = floor(frac(uv * _QS_SrcTexel.zw * 0.5) * 2.0);
                    float phase = cell.x + cell.y * 2.0;
                    float sp, cp;
                    sincos(phase * 2.3999632, sp, cp);
                    float2 rx = float2(cp, -sp) * rad.x, ry = float2(sp, cp) * rad.y;
                    UNITY_UNROLL for (int k = 0; k < 16; k++)
                    {
                        float a = k * 9.5998528;
                        float2 dir = float2(cos(a), sin(a));
                        float2 o = float2(dot(dir, rx), dot(dir, ry)) * sqrt((k * 4.0 + phase + 0.5) / 64.0);
                        half3 s = FetchRaw(uv + o);
                        half br = max(s.r, max(s.g, s.b));
                        half soft = clamp(br - _QS_LiveBloom.x + knee, 0, 2 * knee);
                        soft = soft * soft / (4 * knee + 1e-4);
                        b += s * (max(soft, br - _QS_LiveBloom.x) / max(br, 1e-4)) * exp(-2.5 * (k * 4.0 + 0.5) / 64.0);
                    }
                    c += b * (2.72 / 16.0 * exp(-0.0390625 * phase)) * _QS_Live.x * _QS_LiveTint.rgb;
                    UNITY_BRANCH if (_QS_LiveFlare.x > 0)
                    {
                        float2 g = (0.5 - uv) * _QS_LiveFlare.y;
                        half thr = max(_QS_LiveBloom.x, 0.85);
                        half3 f = 0;
                        UNITY_UNROLL for (int k = 1; k <= 4; k++)
                        {
                            float2 p = uv + g * k;
                            half edge = all(p == saturate(p)) ? 1 : 0;
                            half3 s = FetchRaw(saturate(p));
                            half br = max(s.r, max(s.g, s.b));
                            half w = pow(saturate(1 - length(0.5 - p) * 1.414), 4) * edge;
                            half3 tint = k == 1 ? half3(1.0, 0.75, 0.5) : k == 2 ? half3(0.55, 0.8, 1.0) : k == 3 ? half3(1.0, 0.6, 0.85) : half3(0.7, 1.0, 0.75);
                            f += s * (saturate(br - thr) / max(br, 1e-4)) * w * tint;
                        }
                        float gl = length(g);
                        float2 hp = uv + (gl > 1e-5 ? g / gl : float2(0, 0)) * _QS_LiveFlare.z;
                        half hedge = all(hp == saturate(hp)) ? 1 : 0;
                        half3 hs = FetchRaw(saturate(hp));
                        half hb = max(hs.r, max(hs.g, hs.b));
                        half hw = pow(saturate(1 - length(0.5 - hp) * 1.6), 6) * hedge;
                        f += hs * (saturate(hb - thr) / max(hb, 1e-4)) * hw * half3(1.0, 0.9, 0.8);
                        c += f * _QS_LiveFlare.x;
                    }
                }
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

            #define QS_FETCH(uv) FetchRaw(uv)
            #define QS_FETCH_MAIN_FROM(c, uv) FetchMainFrom(c, uv)
            #include "QSEffects.hlsl"

#if defined(QS_PREPASS)
            half4 Prepass(float2 uv)
            {
                half3 c = FetchSrc(uv);
                c = (any(isnan(c)) || any(isinf(c))) ? half3(0, 0, 0) : min(max(c, 0), 32);
            #if QS_FULL
                UNITY_BRANCH if (QSWorldOn() || QSShadowOn())
                {
                    QSGeo g = QSGetGeo(uv);
                    c *= QSShadow(g); // shadows in camera photos/videos (the camera uses this pass when bloom / depth of field are on)
                    c = QSWorldFx(c, uv, g);
                }
            #elif QS_SHADOWS
                UNITY_BRANCH if (QSShadowOn()) c *= QSShadow(QSGetGeo(uv));
            #endif
                half coc = 0;
                UNITY_BRANCH if (_QS_Dof.x > 0) coc = CoC(SceneDist(uv), FocusDist());
                coc = isnan(coc) ? 0 : saturate(coc);
                return half4(c, coc);
            }
#endif

            half4 Fragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
#if defined(QS_PREPASS)
                return Prepass(input.uv);
#else
                half4 outc = half4(QSStack(input.uv, input.positionCS.xy), 1);
                #ifdef _LINEAR_TO_SRGB_CONVERSION
                outc = LinearToSRGB(outc);
                #endif
                return outc;
#endif
            }
            ENDHLSL
        }
    }
}
