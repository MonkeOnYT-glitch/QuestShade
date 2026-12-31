using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace QuestShade
{
    // QuestShade's own shadow map, rendered next to BONELAB's renderer:
    //  1. everything that casts (you, held items, nearby NPCs and props) is drawn into a distance map seen from the sun, in world
    //     space, so shadows never swim with head movement. That is one recorded list of draws, run right before the headset draws:
    //     no extra cameras (each one cost about a millisecond a frame) and always in the same pose as what you see;
    //  2. the headset's final pass reconstructs each pixel's world position from scene depth and darkens it if a
    //     caster sits between it and the sun. That lands on floors, walls, tables, props and over edges alike.
    internal static unsafe class ShadowMap
    {
        private static Camera _head, _lens;
        private static UniversalAdditionalCameraData _lensData;
        private static int _layer = -2, _res;
        private static bool _on, _logged, _drawn = true;
        private static float _dark;
        private static Config _cfg;

        private static readonly int SMTexId = Shader.PropertyToID("_QS_SMTex"), SMId = Shader.PropertyToID("_QS_SM"),
            OriginId = Shader.PropertyToID("_QS_SMOrigin"), DirId = Shader.PropertyToID("_QS_SMDir"), OptsId = Shader.PropertyToID("_QS_SMOpts"),
            InvVP0Id = Shader.PropertyToID("_QS_InvVP0"), InvVP1Id = Shader.PropertyToID("_QS_InvVP1"), ParamsId = Shader.PropertyToID("_QS_SMParams"),
            ModeId = Shader.PropertyToID("_QS_SMMode"), VPId = Shader.PropertyToID("_QS_SWVP"), FLTexId = Shader.PropertyToID("_QS_FLTex"), FLMId = Shader.PropertyToID("_QS_FLM"),
            FLPosId = Shader.PropertyToID("_QS_FLPos"), FLDirId = Shader.PropertyToID("_QS_FLDir"), FLParamsId = Shader.PropertyToID("_QS_FLParams"), FLParams2Id = Shader.PropertyToID("_QS_FLParams2");
        private static readonly ShadowTiles _sunTile = new ShadowTiles("_QS_SMTile"), _fewTile = new ShadowTiles("_QS_SMTile"), _flTile = new ShadowTiles("_QS_FLTile");
        private static RenderTexture _flRt;
        private static float _flStrength;
        private static Vector3 _flPos;

        // The lowest free layer (the camera's lens-only layer takes the highest one).
        public static int Layer
        {
            get
            {
                if (_layer != -2) return _layer;
                _layer = -1;
                for (int l = 8; l <= 31; l++) if (string.IsNullOrEmpty(LayerMask.LayerToName(l))) { _layer = l; break; }
                Mod.Log.Msg(_layer >= 0 ? $"Shadow map: caster layer {_layer}" : "Shadow map: no free layer, shadow map off");
                return _layer;
            }
        }

        public static int Size(ShadowRes q) => q == ShadowRes.Low ? 1024 : q == ShadowRes.Medium ? 1536 : q == ShadowRes.High ? 2048 : 3072;
        // Soft edges: how far apart the points are that they look at. More quality = more of them, so shapes keep their fingers and the edge gets narrower.
        // (Until 2.7.2 it was 2.3 cm whatever the quality said.) When the game can't keep up it is never finer than that.
        private static float SoftGap(ShadowRes q) => q == ShadowRes.Low ? 0.0313f : q == ShadowRes.Medium || Perf.Level >= 1 ? 0.0234f : q == ShadowRes.High ? 0.0156f : 0.0117f;
        private static int SoftLight(ShadowRes q) => q == ShadowRes.Low ? 256 : q == ShadowRes.Medium || Perf.Level >= 1 ? 340 : q == ShadowRes.High ? 512 : 684;
        public static bool Available => ShaderPack.ShadowCaster != null && Layer >= 0;

        public static void Off()
        {
            if (!_on) return;
            _on = false; _drawn = true;
            Shader.SetGlobalVector(OriginId, Vector4.zero);
            _flStrength = 0f; Shader.SetGlobalVector(FLPosId, Vector4.zero);
        }

        public static void Update(Config cfg, Camera head, Camera lens, Vector3 dir, float darkness)
        {
            _cfg = cfg; _head = head; _lens = lens; _dark = Mathf.Clamp01(darkness);
            int L = Layer;
            if (L < 0 || head == null) { Off(); return; }
            int res = Mathf.Min(Size(cfg.ShadowQuality), 2048); // more than that nobody could see, and it is drawn every frame
            if (SoftOn) res = 2048; // (only a number for them: how far to keep off a surface)
            else if (Perf.Level >= 1) res = Mathf.Min(res, 1024); else if (Perf.Light) res = Mathf.Min(res, 1536);
            // 8 m around a point in front of you: shadows up to 12 m ahead (it was 6, so anyone further away had none), little behind your back.
            float range = Mathf.Clamp(Mathf.Max(cfg.ShadowMapRange, 8f), 3f, 20f), depth = range * 4f;
            _res = res;

            // No camera may see the body copies.
            int bit = 1 << L;
            if ((head.cullingMask & bit) != 0) head.cullingMask &= ~bit;
            if (lens != null && (lens.cullingMask & bit) != 0) lens.cullingMask &= ~bit;

            // The headset needs scene depth to place each pixel in the world.
            HeadDepth.Want();
            // So does the in-game camera, for shadows in its photos and videos (scheduled late by HeadDepth.BeginLens).
            if (lens != null && cfg.ShadowMapCamera) HeadDepth.WantLens();

            // Around the player, snapped to whole shadow-map texels, so edges don't shimmer as you walk.
            // (Plain numbers: every Vector3 sum in a mod is a slow call into the game.)
            float len = (float)Math.Sqrt(dir.x * dir.x + dir.y * dir.y + dir.z * dir.z);
            if (len > 1e-3f) { dir.x /= len; dir.y /= len; dir.z /= len; } else { dir.x = dir.z = 0f; dir.y = -1f; }
            Fast.Sides(dir, out var right, out var up);
            var ht = head.transform; Vector3 hp = ht.position, ahead = ht.forward; // (flat, so never longer than 1)
            float ax = ahead.x, az = ahead.z, texel = 2f * range / res;
            // Soft edges look at points 1.2 to 3.1 cm apart, crisp ones at every dot.
            _few = SoftOn ? Mathf.Clamp(4 * (int)Math.Round(2f * range / (4f * SoftGap(cfg.ShadowQuality))), 256, 1712) : 0;
            Vector3 center = Snap(hp.x + ax * range * 0.5f, hp.y, hp.z + az * range * 0.5f, right, up, dir, _few > 0 ? 2f * range / _few : texel, out float cz);
            float back = depth * 0.5f; _view = Fast.View(center.x - dir.x * back, center.y - dir.y * back, center.z - dir.z * back, right, up, dir);
            if (_projFor != range) { _projFor = range; var p = Matrix4x4.Ortho(-range, range, -range, range, 0.02f, depth); _toMap = Fast.From(GL.GetGPUProjectionMatrix(p, true)); _toUv = Fast.From(ScaleBias * p); }
            _right = right; _up = up;
            _dir = dir; _texel = texel; _res1 = 1f / res;
            // Distances are counted from your head, not from the far end of the map: the map holds small numbers very exactly and big
            // ones only roughly (steps of 1 to 3 cm), and those steps are what drew lines over bodies and floors.
            _originXYZ = center;
            // The close-up half: your body and your shadow are always at the same place in it, so it only has to be as big as you are.
            float ntexel = 2f * NearRange / res; 
            _nearAt = Snap(hp.x + ax * 0.4f, hp.y - 0.5f, hp.z + az * 0.4f, right, up, dir, ntexel, out _, cz);
            _zoom = range / NearRange;
            _on = true; _drawn = false;
            if (!_logged)
            {
                _logged = true;
                Mod.Log.Msg($"Shadow map on: {(_few > 0 ? $"soft edges, {_few}x{_few}, {range * 2f:0} m across" : $"{res}x{res}, {range * 2f:0} m across and {NearRange * 2f:0.#} m close up")}, layer {L}, {(cfg.ShadowMapCpuMatrices ? "CPU" : "built-in")} eye matrices{(cfg.ShadowMapFlipY ? ", flipped" : "")}");
            }
        }

        private const float NearRange = 2.2f; private static Vector3 _nearAt; private static float _zoom = 1f;
        private static readonly int NearId = Shader.PropertyToID("_QS_SMNear"), ZoomAtId = Shader.PropertyToID("_QS_SMZoomAt");
        private static Fast.Mat _view, _toMap, _toUv; private static float _projFor = -1f; private static Vector3 _dir, _right, _up;
        // The nearest whole texel. along: how far along the light instead of its own.
        private static Vector3 Snap(float x, float y, float z, Vector3 r, Vector3 u, Vector3 d, float texel, out float cz, float along = float.NaN)
        {
            float a = (float)Math.Round((x * r.x + y * r.y + z * r.z) / texel) * texel, b = (float)Math.Round((x * u.x + y * u.y + z * u.z) / texel) * texel;
            cz = float.IsNaN(along) ? x * d.x + y * d.y + z * d.z : along;
            Vector3 o = default; o.x = r.x * a + u.x * b + d.x * cz; o.y = r.y * a + u.y * b + d.y * cz; o.z = r.z * a + u.z * b + d.z * cz; return o;
        }
        private static float Row(in Fast.Mat m, int r, Vector3 p) => m.M[r] * p.x + m.M[r + 4] * p.y + m.M[r + 8] * p.z + m.M[r + 12];
        private static float _texel, _res1, _listAt; private static int _listVer = -1; private static Transform _listSkip;
        private static readonly int SoftId = Shader.PropertyToID("_QS_Soft"), FewId = Shader.PropertyToID("_QS_SMFew"); private static int _few;
        private static CommandBuffer _cb, _flCb; private static bool _drawWarned, _flOld = true;
        private static Matrix4x4 View(Vector3 at, Quaternion rot) => Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) * Matrix4x4.TRS(at, rot, Vector3.one).inverse;
        private static readonly Matrix4x4 ScaleBias = Matrix4x4.TRS(new Vector3(0.5f, 0.5f, 0f), Quaternion.identity, new Vector3(0.5f, 0.5f, 1f));

        // Once per frame, right before the first camera that shows shadows: by then every body is in its final pose.
        public static bool SoftOn => _cfg != null && _cfg.SoftShadows;
        private static void DrawNow()
        {
            _drawn = true;
            Fast.Set(SoftId, SoftOn ? 1f : 0f);
            long t0 = Prof.Now;
            try
            {
                // The flashlight's list follows moving things by itself; it is only written again when something was added, removed or switched off.
                float now = Time.unscaledTime;
                if (_listVer != Shadows.CastVersion || now >= _listAt || _listSkip != Lamps.Skip) { _listVer = Shadows.CastVersion; _listAt = now + 0.25f; _listSkip = Lamps.Skip; _flOld = true; }
                RenderFlash(_cfg);
                if (_dark <= 0.001f) { Prof.Add("(drawing shadow maps)", t0); return; } // a lamp has taken over from the sun
                Fast.Set(ModeId, 0f);
                var vp = _toMap * _view; var uv = _toUv * _view;
                Fast.Set(VPId, vp);
                Fast.Set(ZoomAtId, Row(vp, 0, _nearAt), Row(vp, 1, _nearAt), _zoom, 0f);
                Fast.Set(NearId, Row(uv, 0, _nearAt), Row(uv, 1, _nearAt), _zoom, _texel / _zoom);
                Fast.Set(DirId, _dir.x, _dir.y, _dir.z, _res1);
                Fast.Set(OriginId, _originXYZ.x, _originXYZ.y, _originXYZ.z, _dark);
                RecordSun();
                Graphics.ExecuteCommandBuffer(_cb);
                (_few > 0 ? _fewTile : _sunTile).Use(); Fast.Set(FewId, _few > 0 ? 1f : 0f, _few > 0 ? 1f / _few : 0f, 0f, 0f);
                Fast.Set(SMId, uv);
                Shader.SetGlobalTexture(SMTexId, _few > 0 ? ShadowAtlas.Few : ShadowAtlas.Map);
                Fast.Set(ParamsId, _texel, 0f, 0f, 0f);
            }
            catch (Exception e) { if (!_drawWarned) { _drawWarned = true; Mod.Log.Warning("Shadow map: " + e); } }
            Prof.Add("(drawing shadow maps)", t0);
        }

        // Every frame: which things are where decides how small the map can be.
        private static void RecordSun()
        {
            _cb ??= new CommandBuffer { name = "QuestShade shadow map" };
            ShadowAtlas.Begin(_res, _projFor, NearRange, _originXYZ, _nearAt, _right, _up, _few > 0);
            Shadows.SetFrustum(_head, _lens, _dir, LampOn);
            Shadows.PickCasts(_nearAt);
            if (_few > 0) { ShadowAtlas.RecordFew(_cb, _fewTile, _few); return; }
            ShadowAtlas.NoFew();
            ShadowAtlas.Record(_cb, _sunTile, _toMap.M[5] < 0f);
            if (!_sizeLogged) { _sizeLogged = true; Mod.Log.Msg($"Shadow map: packed into {ShadowAtlas.Now} (all of it would be {_res * 2}x{_res})"); }
        }
        private static bool _sizeLogged;

        private static void Record(ref CommandBuffer cb, RenderTexture rt, Transform skip = null)
        {
            cb ??= new CommandBuffer { name = "QuestShade shadow map" };
            cb.Clear();
            // Depth is only needed while drawing: never read back in or written out, which a Quest GPU would otherwise do every frame.
            cb.SetRenderTarget(new RenderTargetIdentifier(rt), RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
            bool npcs = Shadows.NpcsCast();
            cb.ClearRenderTarget(true, true, new Color(1000f, 0f, 0f, 1f), npcs ? 0f : 1f);
            if (npcs) { Shadows.DrawCasts(cb, skip, true); cb.ClearRenderTarget(true, false, Color.clear, 1f); }
            Shadows.DrawCasts(cb, skip, false);
        }

        // Anything for the final pass to draw?
        public static bool LampOn => _flStrength > 0f;
        public static bool Drawing => _on && (_dark > 0f || _flStrength > 0f);
        public static bool NeedsLensDepth => _on && _cfg != null && _cfg.ShadowMapCamera;

        private static Vector3 _originXYZ;

        // Shadows only on the headset (the camera's own footage is handled separately); everything else gets darkness 0.
        public static void BeginCamera(Camera cam)
        {
            if (!_on || cam == null || _cfg == null) return;
            bool head = _head != null && cam.Pointer == _head.Pointer;
            bool lens = !head && _lens != null && _cfg.ShadowMapCamera && cam.Pointer == _lens.Pointer;
            if ((head || lens) && !_drawn) { bool moved = HeadFix.ToNeck(); try { DrawNow(); } finally { if (moved) HeadFix.HeadBack(); } }
            Fast.Set(OriginId, _originXYZ.x, _originXYZ.y, _originXYZ.z, head || lens ? _dark : 0f);
            Fast.Set(FLPosId, _flPos.x, _flPos.y, _flPos.z, head || lens ? _flStrength : 0f);
            WallShadows.BeginCamera(head || lens ? _dark : 0f);
            if (!head && !lens) return;
            Matrices(cam, lens, _cfg);
        }

        // How the final pass turns a pixel back into a world position (shadows and the 2.0 world effects both need it).
        public static void Matrices(Camera cam, bool lens, Config _cfg)
        {
            if (_cfg == null) return;
            // The in-game camera always uses its own (CPU) matrices; the headset uses the built-in eye matrices unless switched.
            bool cpu = lens || _cfg.ShadowMapCpuMatrices;
            bool flip = lens ? _cfg.ShadowMapCameraFlipY : _cfg.ShadowMapFlipY;
            Shader.SetGlobalVector(OptsId, new Vector4(cpu ? 1f : 0f, flip ? 1f : 0f, Mathf.Clamp(_cfg.ShadowMapBias, 0f, 0.5f), Mathf.Clamp(_cfg.ShadowMapSoftness, 0.5f, 4f)));
            if (!cpu) return;
            try
            {
                if (!lens && cam.stereoEnabled)
                {
                    Shader.SetGlobalMatrix(InvVP0Id, Inv(WideFov.Eye(cam, Camera.StereoscopicEye.Left), cam.GetStereoViewMatrix(Camera.StereoscopicEye.Left)));
                    Shader.SetGlobalMatrix(InvVP1Id, Inv(WideFov.Eye(cam, Camera.StereoscopicEye.Right), cam.GetStereoViewMatrix(Camera.StereoscopicEye.Right)));
                }
                else
                {
                    var m = Inv(cam.projectionMatrix, cam.worldToCameraMatrix);
                    Shader.SetGlobalMatrix(InvVP0Id, m); Shader.SetGlobalMatrix(InvVP1Id, m);
                }
            }
            catch { }
        }

        private static Matrix4x4 Inv(Matrix4x4 proj, Matrix4x4 view) => (GL.GetGPUProjectionMatrix(proj, true) * view).inverse;

        // Flashlight shadows: a perspective map from the held flashlight (only while one is on). Drawn with the same caster
        // copies; the near clip starts past the flashlight and the hand holding it so they don't block the whole beam.
        private static void RenderFlash(Config cfg)
        {
            Light l = null;
            if (cfg.FlashlightShadows) { try { l = Flashlights.ActiveSpot(); } catch { } }
            bool lamp = l == null && Lamps.On;
            if (l == null && !lamp) { _flStrength = 0f; Shader.SetGlobalVector(FLPosId, Vector4.zero); return; }
            // Soft edges only look at every third dot of 1024.
            int res = SoftOn ? SoftLight(cfg.ShadowQuality) : 1024;
            if (_flRt != null && _flRt.width != res) { _flRt.Release(); UnityEngine.Object.Destroy(_flRt); _flRt = null; }
            if (_flRt == null)
            {
                var fmt = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RHalf) ? RenderTextureFormat.RHalf : RenderTextureFormat.RFloat;
                _flRt = new RenderTexture(res, res, 16, fmt, RenderTextureReadWrite.Linear)
                { name = "QuestShade_FlashShadowMap", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, useMipMap = false, hideFlags = HideFlags.HideAndDontSave };
                _flRt.Create();
                _flOld = true;
            }
            if (_flOld) { _flOld = false; Record(ref _flCb, _flRt, Lamps.Skip); } // only while a light needs it
            if (lamp) { RenderLamp(cfg, res); return; }
            Shader.SetGlobalVector(FLColId, new Vector4(1f, 1f, 1f, 1f / LampRes));
            var t = l.transform;
            float spot = Mathf.Clamp(l.spotAngle, 10f, 150f), range = Mathf.Clamp(l.range, 2f, 25f);
            var view = View(t.position, t.rotation); var proj = Matrix4x4.Perspective(spot + 4f, 1f, 0.25f, range);
            _flPos = t.position;
            var fwd = t.forward;
            Shader.SetGlobalVector(OriginId, new Vector4(_flPos.x, _flPos.y, _flPos.z, 0f));
            Shader.SetGlobalVector(DirId, new Vector4(fwd.x, fwd.y, fwd.z, 0f));
            Shader.SetGlobalFloat(ModeId, 1f);
            var vp = GL.GetGPUProjectionMatrix(proj, true) * view;
            Shader.SetGlobalMatrix(VPId, vp);
            Graphics.ExecuteCommandBuffer(_flCb);
            // Walls, doors and shelves block the beam too.
            if (cfg.FlashlightWorldShadows) WallShadows.DrawFlash(_flRt, t.position, fwd, spot + 4f, range, vp, res / 1024f);
            FlashTile(res);
            float inner = l.innerSpotAngle > 1f ? l.innerSpotAngle : spot * 0.6f;
            Shader.SetGlobalTexture(FLTexId, _flRt);
            Shader.SetGlobalMatrix(FLMId, proj * view);
            Shader.SetGlobalVector(FLDirId, new Vector4(fwd.x, fwd.y, fwd.z, Mathf.Cos(spot * 0.5f * Mathf.Deg2Rad)));
            Shader.SetGlobalVector(FLParamsId, new Vector4(range, 1f / res, Mathf.Cos(inner * 0.5f * Mathf.Deg2Rad), 0.06f));
            _flStrength = Mathf.Clamp01(cfg.FlashShadowDarkness);
            Shader.SetGlobalVector(FLParams2Id, new Vector4(Mathf.Clamp(cfg.FlashlightLight, 0f, 3f), 0f, res < 1024 ? 1f : 3f, 0f));
            if (!_flLogged) { _flLogged = true; Mod.Log.Msg($"Flashlight shadows on ({spot:0} deg, {range:0} m)"); }
        }
        private static bool _flLogged; private const int LampRes = 1024;
        private static void FlashTile(int res) { int n = res < 1024 ? res / 4 : 64; _flTile.Draw(_flRt, n, n); }

        // A lamp: you, NPCs and things are drawn every frame, the walls around it only once (they tell where its light doesn't reach).
        private static RenderTexture _lampRt; private static Matrix4x4 _lampVp;
        private static readonly int FLColId = Shader.PropertyToID("_QS_FLCol"), LampTexId = Shader.PropertyToID("_QS_LSTex");
        private static void RenderLamp(Config cfg, int res)
        {
            if (_lampRt == null)
            {
                _lampRt = new RenderTexture(LampRes, LampRes, 0, _flRt.format, RenderTextureReadWrite.Linear)
                { name = "QuestShade_LampWalls", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, useMipMap = false, hideFlags = HideFlags.HideAndDontSave };
                _lampRt.Create(); Lamps.WallsOld = true;
            }
            Vector3 at = Lamps.Pos, fwd = Lamps.Aim; float fov = Lamps.Fov, range = Lamps.Range;
            var view = View(at, Quaternion.LookRotation(fwd, Mathf.Abs(fwd.y) > 0.99f ? Vector3.forward : Vector3.up));
            var proj = Matrix4x4.Perspective(fov + 4f, 1f, 0.25f, range);
            var vp = GL.GetGPUProjectionMatrix(proj, true) * view;
            if (Lamps.WallsOld) { Lamps.WallsOld = false; WallShadows.DrawLamp(_lampRt, at, fwd, fov + 4f, range, vp); }
            _flPos = at;
            Shader.SetGlobalVector(OriginId, new Vector4(at.x, at.y, at.z, 0f));
            Shader.SetGlobalVector(DirId, new Vector4(fwd.x, fwd.y, fwd.z, 0f));
            Shader.SetGlobalFloat(ModeId, 1f);
            Shader.SetGlobalMatrix(VPId, vp);
            Graphics.ExecuteCommandBuffer(_flCb);
            FlashTile(res);
            Shader.SetGlobalTexture(FLTexId, _flRt); Shader.SetGlobalTexture(LampTexId, _lampRt);
            Shader.SetGlobalMatrix(FLMId, proj * view);
            float half = fov * 0.5f * Mathf.Deg2Rad;
            Shader.SetGlobalVector(FLDirId, new Vector4(fwd.x, fwd.y, fwd.z, Mathf.Cos(half)));
            Shader.SetGlobalVector(FLParamsId, new Vector4(range, 1f / res, Mathf.Cos(half * 0.6f), 0.06f));
            Shader.SetGlobalVector(FLColId, new Vector4(Lamps.Tint.r, Lamps.Tint.g, Lamps.Tint.b, 1f / LampRes));
            _flStrength = Mathf.Clamp01(cfg.ShadowDarkness) * Lamps.Share * Lamps.K;
            Shader.SetGlobalVector(FLParams2Id, new Vector4(Lamps.Gain * Lamps.K, 0.2f, res < 1024 ? 1f : 3f, 1f));
        }
    }
}
