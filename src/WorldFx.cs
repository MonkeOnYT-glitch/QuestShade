using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace QuestShade
{
    // Feeds the world effects in the final pass (QSWorld.hlsl): headset motion blur, wet floors, clouds and headset zoom.
    internal static class WorldFx
    {
        private static readonly int VP0 = Shader.PropertyToID("_QS_VP0"), VP1 = Shader.PropertyToID("_QS_VP1"), PVP0 = Shader.PropertyToID("_QS_PVP0"), PVP1 = Shader.PropertyToID("_QS_PVP1"),
            MB = Shader.PropertyToID("_QS_MB"), WetId = Shader.PropertyToID("_QS_Wet"), CloudId = Shader.PropertyToID("_QS_Cloud"), TintId = Shader.PropertyToID("_QS_CloudTint"), SkyId = Shader.PropertyToID("_QS_CloudMap"),
            NoiseId = Shader.PropertyToID("_QS_NoiseTex"), ZoomCId = Shader.PropertyToID("_QS_ZoomC"), MBCId = Shader.PropertyToID("_QS_MBC"),
            RefTexId = Shader.PropertyToID("_QS_RefTex"), RefHDRId = Shader.PropertyToID("_QS_RefHDR"), RefPosId = Shader.PropertyToID("_QS_RefPos"), RefMinId = Shader.PropertyToID("_QS_RefMin"), RefMaxId = Shader.PropertyToID("_QS_RefMax");
        public static readonly int OvMidId = Shader.PropertyToID("_QS_OvMid");
        public static readonly int ZoomId = Shader.PropertyToID("_QS_Zoom");
        private static Texture2D _noise;
        private static Config _cfg;
        private static Matrix4x4 _p0, _p1; private static bool _havePrev; private static int _prevFrame = -10;
        private static Vector2 _wind; private static Vector4 _wet;
        private static float _blur;
        private static Light _sun; private static float _sunAt;
        private static UniversalAdditionalCameraData _ld;

        // Anything that needs scene depth and eye matrices.
        public static bool Active { get; private set; }
        // Of those: needs the whole heavy final pass. Clouds and the headset's motion blur have small ones of their own.
        public static bool Heavy { get; private set; }
        public static bool Sky { get; private set; }   // there are clouds
        public static bool Moving { get; private set; } // your own view gets motion blur in this frame
        public static float Spin; // tests: as if your head turned this many degrees every frame

        public static void OnLevel() { _havePrev = false; _sun = null; _sunAt = 0f; _ld = null; _probes = null; _probeAt = 0f; }

        public static void Tick(Config cfg, Camera head, Camera lens, Material headMat)
        {
            _cfg = cfg;
            bool on = Mod.BetaOn && cfg.Enabled, heavy = on && Perf.Level < 2; // the game is far behind: drop these first
            // Never the clouds: the level goes up and down every few seconds, and a sky that comes and goes is worse than the little they cost now.
            float wet = heavy ? cfg.Wet : 0f, clouds = on ? cfg.Clouds : 0f;
            _blur = heavy ? cfg.HeadsetBlur : 0f;
            bool lensWater = on && cfg.OverlayCamera == Overlay.Underwater;
            Active = head != null && (wet > 0.01f || clouds > 0.01f || _blur > 0.01f || lensWater || (on && cfg.OverlayHeadset == Overlay.Underwater));
            Heavy = Active && (wet > 0.01f || lensWater || cfg.OverlayHeadset == Overlay.Underwater); Sky = Active && clouds > 0.01f;
            float dt = Mathf.Min(Time.deltaTime, 0.1f);
            _wind += new Vector2(0.0035f, 0.0014f) * (cfg.CloudSpeed * dt);
            if (_wind.x > 100f) _wind -= new Vector2(100f, 0f);
            _wet = new Vector4(Active ? wet : 0f, Time.time % 1000f, head != null ? head.transform.position.y - 0.45f : 0f, 0f);
            Shader.SetGlobalVector(WetId, _wet);
            Shader.SetGlobalVector(CloudId, new Vector4(Active ? clouds : 0f, _wind.x, _wind.y, 0f));
            if (headMat != null) headMat.SetVector(ZoomId, on && cfg.HeadsetZoom > 1.01f ? new Vector4(1f / cfg.HeadsetZoom, 0f, 0f, 0f) : Vector4.zero);
            if (!Active) { _havePrev = Moving = false; Shader.SetGlobalVector(MB, Vector4.zero); return; }
            if (_noise == null) _noise = Noise();
            Shader.SetGlobalTexture(NoiseId, _noise);
            if (clouds > 0.01f) DrawClouds(clouds);
            if (wet > 0.01f) Probe(head.transform.position);
            if (clouds > 0.01f)
            {
                if (Time.unscaledTime >= _sunAt) { _sunAt = Time.unscaledTime + 5f; try { _sun = RenderSettings.sun; } catch { _sun = null; } }
                Color t = Color.white;
                try { if (_sun != null) t = Color.Lerp(Color.white, _sun.color, 0.5f); } catch { }
                Shader.SetGlobalVector(TintId, new Vector4(t.r, t.g, t.b, 1f));
            }
            HeadDepth.Want();
            if (lens != null && (wet > 0.01f || clouds > 0.01f || lensWater)) HeadDepth.WantLens();
        }

        // The level's own reflection pictures: what wet floors show where the screen has nothing to mirror.
        private static List<ReflectionProbe> _probes; private static float _probeAt; private static ReflectionProbe _probe; private static Cubemap _plain; private static bool _probeLogged;
        private static void Probe(Vector3 at)
        {
            if (Time.unscaledTime < _probeAt) return;
            _probeAt = Time.unscaledTime + 0.5f;
            try
            {
                if (_probes == null) { _probes = new List<ReflectionProbe>(); foreach (var p in UnityEngine.Object.FindObjectsOfType<ReflectionProbe>()) _probes.Add(p); _probeLogged = false; }
                ReflectionProbe best = null; float size = float.MaxValue;
                foreach (var p in _probes)
                {
                    if (p == null || p.texture == null) continue;
                    var b = p.bounds; if (!b.Contains(at)) continue;
                    float v = b.size.x * b.size.y * b.size.z;
                    if (v < size) { size = v; best = p; }
                }
                if (best != null)
                {
                    var b = best.bounds; var pos = best.transform.position;
                    Shader.SetGlobalTexture(RefTexId, best.texture); Shader.SetGlobalVector(RefHDRId, best.textureHDRDecodeValues);
                    Shader.SetGlobalVector(RefPosId, new Vector4(pos.x, pos.y, pos.z, best.boxProjection ? 1f : 0f));
                    Shader.SetGlobalVector(RefMinId, b.min); Shader.SetGlobalVector(RefMaxId, b.max);
                }
                else
                {
                    // No probe here: plain sky over ground, in the level's own light colours.
                    if (_plain == null) _plain = new Cubemap(4, TextureFormat.RGBA32, false) { name = "QuestShade_PlainSky", hideFlags = HideFlags.HideAndDontSave };
                    Color sky = RenderSettings.ambientSkyColor, mid = RenderSettings.ambientEquatorColor;
                    for (int f = 0; f < 6; f++) for (int y = 0; y < 4; y++) for (int x = 0; x < 4; x++) _plain.SetPixel((CubemapFace)f, x, y, f == 2 ? sky : f == 3 ? mid : Color.Lerp(sky, mid, y / 3f));
                    _plain.Apply();
                    Shader.SetGlobalTexture(RefTexId, _plain); Shader.SetGlobalVector(RefHDRId, new Vector4(1f, 1f, 0f, 0f)); Shader.SetGlobalVector(RefPosId, Vector4.zero);
                    _probeAt = Time.unscaledTime + 3f;
                }
                if (!_probeLogged || best != _probe) { _probe = best; _probeLogged = true; Mod.Log.Msg("Wet floors: reflecting " + (best != null ? "probe '" + best.name + "'" + (best.boxProjection ? " (room)" : "") : "plain sky, no reflection probe here")); }
            }
            catch (Exception e) { _probeAt = Time.unscaledTime + 30f; Mod.Log.Warning("Wet floor reflections: " + e.Message); }
        }

        private static void NeedDepth(Camera c, ref UniversalAdditionalCameraData d)
        {
            try
            {
                if (d == null || d.gameObject != c.gameObject) d = c.GetComponent<UniversalAdditionalCameraData>();
                if (d != null && !d.requiresDepthTexture) d.requiresDepthTexture = true;
            }
            catch { }
        }

        private static Matrix4x4 VP(Matrix4x4 proj, Matrix4x4 view) => GL.GetGPUProjectionMatrix(proj, true) * view;

        // Straight ahead on screen: each eye's picture is off-centre, so zooming around the middle of it would cross your eyes.
        private static Vector2 Ahead(Matrix4x4 proj)
        {
            var c = proj * new Vector4(0f, 0f, -1f, 0f);
            return Mathf.Abs(c.w) < 1e-4f ? new Vector2(0.5f, 0.5f) : new Vector2(c.x / c.w * 0.5f + 0.5f, c.y / c.w * 0.5f + 0.5f);
        }

        public static void BeginCamera(Camera cam, bool head, bool lens, Material headMat)
        {
            if (!head && !lens) { if (Active) Shader.SetGlobalVector(MB, Vector4.zero); return; }
            bool stereo = head && cam.stereoEnabled;
            if (head && _cfg != null && headMat != null && (_blur > 0.01f || _cfg.HeadsetZoom > 1.01f || _cfg.HeadsetDirt > 0.01f || _cfg.OverlayHeadset != Overlay.Off || HeadGlow.Flares))
            {
                var l = Ahead(stereo ? WideFov.Eye(cam, Camera.StereoscopicEye.Left) : cam.projectionMatrix);
                var r = stereo ? Ahead(WideFov.Eye(cam, Camera.StereoscopicEye.Right)) : l;
                var mid = new Vector4(l.x, l.y, r.x, r.y);
                headMat.SetVector(ZoomCId, mid); headMat.SetVector(OvMidId, mid); headMat.SetVector(MBCId, mid); HeadGlow.Middle(mid);
            }
            if (head) Moving = false;
            if (!Active) return;
            Shader.SetGlobalVector(WetId, new Vector4(_wet.x, _wet.y, _wet.z, head ? 1f : 0f));
            Matrix4x4 a, b;
            if (stereo)
            {
                a = VP(WideFov.Eye(cam, Camera.StereoscopicEye.Left), cam.GetStereoViewMatrix(Camera.StereoscopicEye.Left));
                b = VP(WideFov.Eye(cam, Camera.StereoscopicEye.Right), cam.GetStereoViewMatrix(Camera.StereoscopicEye.Right));
            }
            else a = b = VP(cam.projectionMatrix, cam.worldToCameraMatrix);
            Shader.SetGlobalMatrix(VP0, a); Shader.SetGlobalMatrix(VP1, b);
            float s = 0f;
            if (head)
            {
                if (_blur > 0.01f && _havePrev && Time.frameCount - _prevFrame <= 2)
                {
                    Shader.SetGlobalMatrix(PVP0, _p0); Shader.SetGlobalMatrix(PVP1, _p1);
                    // Same blur length whatever the frame rate (it would double at 36 fps otherwise).
                    s = _blur * 0.9f * Mathf.Clamp(1f / 72f / Mathf.Max(Time.unscaledDeltaTime, 0.004f), 0.3f, 1.5f);
                    if (Spin != 0f) { var turn = Matrix4x4.Rotate(Quaternion.Euler(0f, Spin, 0f)); var at = cam.transform.position; turn = Matrix4x4.Translate(at) * turn * Matrix4x4.Translate(-at); Shader.SetGlobalMatrix(PVP0, a * turn); Shader.SetGlobalMatrix(PVP1, b * turn); Moving = true; }
                    else Moving = Streaks(cam.transform, a, _p0, s) || (stereo && Streaks(cam.transform, b, _p1, s));
                    if (!Moving) s = 0f; // not one pixel would change
                }
                if (Time.frameCount != _prevFrame) { _p0 = a; _p1 = b; _havePrev = true; _prevFrame = Time.frameCount; }
            }
            Shader.SetGlobalVector(MB, new Vector4(s, 0f, 0f, 0f));
        }

        // Is anything in view moved far enough for the blur to show? The same sum the shader does, at the rim of the view and halfway there, near and far.
        // While you hold still that's a no, and the picture doesn't pay for an effect that changes nothing.
        private static readonly float[] Dists = { 0.85f, 1.2f, 4f, 60f };
        private static bool Streaks(Transform t, Matrix4x4 now, Matrix4x4 was, float s)
        {
            Vector3 o = t.position, f = t.forward, r = t.right, u = t.up;
            for (int y = -2; y <= 2; y++) for (int x = -2; x <= 2; x++)
            {
                if (x > -2 && x < 2 && y > -2 && y < 2 && (x | y) == 0) continue; // the middle never blurs
                Vector3 dir = f + r * (x * 0.6f) + u * (y * 0.6f);
                for (int i = 0; i < Dists.Length; i++)
                {
                    float d = Dists[i]; Vector3 p = o + dir * d;
                    float w0 = now.m30 * p.x + now.m31 * p.y + now.m32 * p.z + now.m33, w1 = was.m30 * p.x + was.m31 * p.y + was.m32 * p.z + was.m33;
                    if (w0 < 0.01f || w1 < 0.01f) continue;
                    float dx = (now.m00 * p.x + now.m01 * p.y + now.m02 * p.z + now.m03) / w0 - (was.m00 * p.x + was.m01 * p.y + was.m02 * p.z + was.m03) / w1;
                    float dy = (now.m10 * p.x + now.m11 * p.y + now.m12 * p.z + now.m13) / w0 - (was.m10 * p.x + was.m11 * p.y + was.m12 * p.z + was.m13) / w1;
                    float k = 0.5f * s * Mathf.Clamp01((d * dir.magnitude - 0.7f) * 2f);
                    if ((dx * dx + dy * dy) * k * k > 0.00115f * 0.00115f) return true;
                }
            }
            return false;
        }

        // The sky as one picture (QSPost pass 13), looked up by direction. Drawn again when the clouds moved (10 times a second at most) or changed.
        private static RenderTexture _sky; private static Material _skyMat; private static Vector3 _skyFor; private static float _skyAt;
        private static void DrawClouds(float amount)
        {
            var now = new Vector3(amount, _wind.x, _wind.y); bool lost = _sky == null || !_sky.IsCreated();
            if (!lost && (now == _skyFor || (Time.unscaledTime < _skyAt && now.x == _skyFor.x))) return;
            if (_sky == null)
            {
                _sky = new RenderTexture(1536, 1536, 0, SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RG16) ? RenderTextureFormat.RG16 : RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear) { name = "QuestShade_Clouds", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, useMipMap = false, hideFlags = HideFlags.HideAndDontSave };
                _skyMat = new Material(ShaderPack.Post) { name = "QuestShade_CloudDraw", hideFlags = HideFlags.HideAndDontSave };
            }
            if (lost) _sky.Create();
            _skyFor = now; _skyAt = Time.unscaledTime + 0.1f;
            _skyMat.SetVector(CloudId, new Vector4(amount, _wind.x, _wind.y, 0f));
            var was = RenderTexture.active; Graphics.Blit(_noise, _sky, _skyMat, 13); RenderTexture.active = was;
            Shader.SetGlobalTexture(SkyId, _sky);
        }

        // Tiling cloud noise: five octaves of wrapped value noise.
        private static Texture2D Noise()
        {
            const int N = 256;
            var v = new float[N * N]; var rng = new System.Random(4242);
            float amp = 0.5f, sum = 0f;
            for (int cells = 4; cells <= 64; cells *= 2)
            {
                var g = new float[cells * cells]; for (int i = 0; i < g.Length; i++) g[i] = (float)rng.NextDouble();
                for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
                {
                    float fx = x / (float)N * cells, fy = y / (float)N * cells; int ix = (int)fx, iy = (int)fy; fx -= ix; fy -= iy;
                    fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy);
                    int jx = (ix + 1) % cells, jy = (iy + 1) % cells;
                    float a = g[iy * cells + ix] + (g[iy * cells + jx] - g[iy * cells + ix]) * fx, b = g[jy * cells + ix] + (g[jy * cells + jx] - g[jy * cells + ix]) * fx;
                    v[y * N + x] += (a + (b - a) * fy) * amp;
                }
                sum += amp; amp *= 0.5f;
            }
            float lo = float.MaxValue, hi = 0f; foreach (var f in v) { if (f < lo) lo = f; if (f > hi) hi = f; }
            var px = new Color32[N * N];
            for (int i = 0; i < px.Length; i++) { byte b = (byte)(255f * (v[i] - lo) / Math.Max(1e-4f, hi - lo)); px[i] = new Color32(b, b, b, 255); }
            var t = new Texture2D(N, N, TextureFormat.RGBA32, true, true) { name = "QuestShade_Noise", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            t.SetPixels32(px); t.Apply(true, true);
            return t;
        }
    }
}
