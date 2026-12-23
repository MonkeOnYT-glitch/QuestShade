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
    internal static class ShadowMap
    {
        private static RenderTexture _rt;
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
        private static readonly ShadowTiles _sunTile = new ShadowTiles("_QS_SMTile"), _flTile = new ShadowTiles("_QS_FLTile");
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
            if (Perf.Level >= 1) res = Mathf.Min(res, 1024); else if (Perf.Light) res = Mathf.Min(res, 1536);
            // 8 m around a point in front of you: shadows up to 12 m ahead (it was 6, so anyone further away had none), little behind your back.
            float range = Mathf.Clamp(Mathf.Max(cfg.ShadowMapRange, 8f), 3f, 20f), depth = range * 4f;
            Ensure(res);
            if (_rt == null) { Off(); return; }

            // No camera may see the body copies.
            int bit = 1 << L;
            if ((head.cullingMask & bit) != 0) head.cullingMask &= ~bit;
            if (lens != null && (lens.cullingMask & bit) != 0) lens.cullingMask &= ~bit;

            // The headset needs scene depth to place each pixel in the world.
            HeadDepth.Want();
            // So does the in-game camera, for shadows in its photos and videos.
            if (lens != null && cfg.ShadowMapCamera)
            {
                try
                {
                    if (_lensData == null || _lensData.gameObject != lens.gameObject) _lensData = lens.GetComponent<UniversalAdditionalCameraData>();
                    if (_lensData != null && !_lensData.requiresDepthTexture) _lensData.requiresDepthTexture = true;
                }
                catch { }
            }

            // Around the player, snapped to whole shadow-map texels, so edges don't shimmer as you walk.
            dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.down;
            var rot = Quaternion.LookRotation(dir, Mathf.Abs(dir.y) > 0.99f ? Vector3.forward : Vector3.up);
            Vector3 right = rot * Vector3.right, up = rot * Vector3.up;
            Vector3 c = head.transform.position, ahead = head.transform.forward; ahead.y = 0f;
            c += Vector3.ClampMagnitude(ahead, 1f) * (range * 0.5f);
            float texel = 2f * range / res;
            float cx = Mathf.Round(Vector3.Dot(c, right) / texel) * texel, cy = Mathf.Round(Vector3.Dot(c, up) / texel) * texel, cz = Vector3.Dot(c, dir);
            Vector3 center = right * cx + up * cy + dir * cz;
            _view = View(center - dir * (depth * 0.5f), rot);
            _proj = Matrix4x4.Ortho(-range, range, -range, range, 0.02f, depth);
            _dir = dir; _texel = texel; _res1 = 1f / res;
            // Distances are counted from your head, not from the far end of the map: the map holds small numbers very exactly and big
            // ones only roughly (steps of 1 to 3 cm), and those steps are what drew lines over bodies and floors.
            _originXYZ = center;
            // The close-up half: your body and your shadow are always at the same place in it, so it only has to be as big as you are.
            float ntexel = 2f * NearRange / res; Vector3 nc = head.transform.position + Vector3.ClampMagnitude(ahead, 1f) * 0.4f + Vector3.down * 0.5f;
            _nearAt = right * (Mathf.Round(Vector3.Dot(nc, right) / ntexel) * ntexel) + up * (Mathf.Round(Vector3.Dot(nc, up) / ntexel) * ntexel) + dir * cz;
            _zoom = range / NearRange;
            _on = true; _drawn = false;
            if (!_logged)
            {
                _logged = true;
                Mod.Log.Msg($"Shadow map on: {res}x{res}, {range * 2f:0} m across and {NearRange * 2f:0.#} m close up, layer {L}, {(cfg.ShadowMapCpuMatrices ? "CPU" : "built-in")} eye matrices{(cfg.ShadowMapFlipY ? ", flipped" : "")}");
            }
        }

        private const float NearRange = 2.2f; private static Vector3 _nearAt; private static float _zoom = 1f;
        private static readonly int ZoomId = Shader.PropertyToID("_QS_SMZoom"), NearId = Shader.PropertyToID("_QS_SMNear"), ZoomAtId = Shader.PropertyToID("_QS_SMZoomAt");
        private static Matrix4x4 _view, _proj; private static Vector3 _dir; private static float _texel, _res1, _listAt; private static int _listVer = -1; private static RenderTexture _listRt; private static Transform _listSkip;
        private static readonly int SoftId = Shader.PropertyToID("_QS_Soft");
        private static CommandBuffer _cb, _flCb; private static bool _drawWarned, _flOld = true;
        private static Matrix4x4 View(Vector3 at, Quaternion rot) => Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) * Matrix4x4.TRS(at, rot, Vector3.one).inverse;
        private static readonly Matrix4x4 ScaleBias = Matrix4x4.TRS(new Vector3(0.5f, 0.5f, 0f), Quaternion.identity, new Vector3(0.5f, 0.5f, 1f));

        // Once per frame, right before the first camera that shows shadows: by then every body is in its final pose.
        public static bool SoftOn => _cfg != null && _cfg.SoftShadows && Perf.Level < 1; // the game is far behind: crisp ones are much cheaper
        private static void DrawNow()
        {
            _drawn = true;
            Shader.SetGlobalFloat(SoftId, SoftOn ? 1f : 0f);
            long t0 = Prof.Now;
            try
            {
                // The list follows moving things by itself; it is only written again when something was added, removed or switched off.
                float now = Time.unscaledTime;
                if (_listVer != Shadows.CastVersion || now >= _listAt || _listRt != _rt || _listSkip != Lamps.Skip) { _listVer = Shadows.CastVersion; _listAt = now + 0.25f; _listRt = _rt; _listSkip = Lamps.Skip; RecordSun(); _flOld = true; }
                RenderFlash(_cfg);
                if (_dark <= 0.001f) { Prof.Add("(drawing shadow maps)", t0); return; } // a lamp has taken over from the sun
                Shader.SetGlobalFloat(ModeId, 0f);
                var vp = GL.GetGPUProjectionMatrix(_proj, true) * _view; var uv = ScaleBias * _proj * _view;
                Shader.SetGlobalMatrix(VPId, vp);
                Vector3 nz = vp.MultiplyPoint3x4(_nearAt), nu = uv.MultiplyPoint3x4(_nearAt);
                Shader.SetGlobalVector(ZoomAtId, new Vector4(nz.x, nz.y, _zoom, 0f));
                Shader.SetGlobalVector(NearId, new Vector4(nu.x, nu.y, _zoom, _texel / _zoom));
                Shader.SetGlobalVector(DirId, new Vector4(_dir.x, _dir.y, _dir.z, _res1));
                Shader.SetGlobalVector(OriginId, new Vector4(_originXYZ.x, _originXYZ.y, _originXYZ.z, _dark));
                Graphics.ExecuteCommandBuffer(_cb);
                _sunTile.Use();
                Shader.SetGlobalMatrix(SMId, uv);
                Shader.SetGlobalTexture(SMTexId, _rt);
                Shader.SetGlobalVector(ParamsId, new Vector4(_texel, 0f, 0f, 0f));
            }
            catch (Exception e) { if (!_drawWarned) { _drawWarned = true; Mod.Log.Warning("Shadow map: " + e); } }
            Prof.Add("(drawing shadow maps)", t0);
        }

        private static void RecordSun()
        {
            var cb = _cb ??= new CommandBuffer { name = "QuestShade shadow map" };
            cb.Clear();
            cb.SetRenderTarget(new RenderTargetIdentifier(_rt), RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
            Shadows.PickCasts(_nearAt, _dir, NearRange);
            bool npcs = Shadows.NpcsPicked();
            cb.ClearRenderTarget(true, true, new Color(1000f, 0f, 0f, 1f), npcs ? 0f : 1f);
            if (npcs) { Halves(cb, true); cb.SetViewport(new Rect(0f, 0f, _res * 2, _res)); cb.ClearRenderTarget(true, false, Color.clear, 1f); }
            Halves(cb, false);
            _sunTile.Record(cb, _rt, 128, 64, true);
        }

        private static void Halves(CommandBuffer cb, bool npcs)
        {
            cb.SetViewport(new Rect(0f, 0f, _res, _res)); cb.EnableScissorRect(new Rect(0f, 0f, _res, _res));
            cb.SetGlobalFloat(ZoomId, 1f);
            Shadows.DrawPicked(cb, true, npcs);
            cb.SetViewport(new Rect(_res, 0f, _res, _res)); cb.EnableScissorRect(new Rect(_res, 0f, _res, _res));
            cb.SetGlobalFloat(ZoomId, 0f);
            Shadows.DrawPicked(cb, false, npcs);
            cb.DisableScissorRect();
        }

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
            Shader.SetGlobalVector(OriginId, new Vector4(_originXYZ.x, _originXYZ.y, _originXYZ.z, head || lens ? _dark : 0f));
            Shader.SetGlobalVector(FLPosId, new Vector4(_flPos.x, _flPos.y, _flPos.z, head || lens ? _flStrength : 0f));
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
            int res = 1024;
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
            Shader.SetGlobalVector(FLColId, Vector4.one);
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
            if (cfg.FlashlightWorldShadows) WallShadows.DrawFlash(_flRt, t.position, fwd, spot + 4f, range, vp);
            _flTile.Draw(_flRt, 64, 64);
            float inner = l.innerSpotAngle > 1f ? l.innerSpotAngle : spot * 0.6f;
            Shader.SetGlobalTexture(FLTexId, _flRt);
            Shader.SetGlobalMatrix(FLMId, proj * view);
            Shader.SetGlobalVector(FLDirId, new Vector4(fwd.x, fwd.y, fwd.z, Mathf.Cos(spot * 0.5f * Mathf.Deg2Rad)));
            Shader.SetGlobalVector(FLParamsId, new Vector4(range, 1f / res, Mathf.Cos(inner * 0.5f * Mathf.Deg2Rad), 0.06f));
            _flStrength = Mathf.Clamp01(cfg.FlashShadowDarkness);
            Shader.SetGlobalVector(FLParams2Id, new Vector4(Mathf.Clamp(cfg.FlashlightLight, 0f, 3f), 0f, 0f, 0f));
            if (!_flLogged) { _flLogged = true; Mod.Log.Msg($"Flashlight shadows on ({spot:0} deg, {range:0} m)"); }
        }
        private static bool _flLogged;

        // A lamp: you, NPCs and things are drawn every frame, the walls around it only once (they tell where its light doesn't reach).
        private static RenderTexture _lampRt; private static Matrix4x4 _lampVp;
        private static readonly int FLColId = Shader.PropertyToID("_QS_FLCol"), LampTexId = Shader.PropertyToID("_QS_LSTex");
        private static void RenderLamp(Config cfg, int res)
        {
            if (_lampRt == null)
            {
                _lampRt = new RenderTexture(res, res, 0, _flRt.format, RenderTextureReadWrite.Linear)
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
            _flTile.Draw(_flRt, 64, 64);
            Shader.SetGlobalTexture(FLTexId, _flRt); Shader.SetGlobalTexture(LampTexId, _lampRt);
            Shader.SetGlobalMatrix(FLMId, proj * view);
            float half = fov * 0.5f * Mathf.Deg2Rad;
            Shader.SetGlobalVector(FLDirId, new Vector4(fwd.x, fwd.y, fwd.z, Mathf.Cos(half)));
            Shader.SetGlobalVector(FLParamsId, new Vector4(range, 1f / res, Mathf.Cos(half * 0.6f), 0.06f));
            Shader.SetGlobalVector(FLColId, new Vector4(Lamps.Tint.r, Lamps.Tint.g, Lamps.Tint.b, 1f));
            _flStrength = Mathf.Clamp01(cfg.ShadowDarkness) * Lamps.Share * Lamps.K;
            Shader.SetGlobalVector(FLParams2Id, new Vector4(Lamps.Gain * Lamps.K, 0.2f, 0f, 1f));
        }

        private static void Ensure(int res)
        {
            if (_rt != null && _res != res) { _rt.Release(); UnityEngine.Object.Destroy(_rt); _rt = null; }
            if (_rt == null)
            {
                var fmt = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RHalf) ? RenderTextureFormat.RHalf : RenderTextureFormat.RFloat;
                _rt = new RenderTexture(res * 2, res, 16, fmt, RenderTextureReadWrite.Linear)
                { name = "QuestShade_ShadowMap", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, useMipMap = false, hideFlags = HideFlags.HideAndDontSave };
                _rt.Create();
                _res = res;
            }
        }
    }
}
