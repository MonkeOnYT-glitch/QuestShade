using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace QuestShade
{
    // How much the glow (bloom) does and in how many steps, for the headset and the in-game camera. What the steps do is in QSGlowSteps.hlsl.
    // With a preset's usual values (intensity 0.6, threshold 0.85, scatter 0.7) it looks like the glow in BONELAB's PC version.
    internal static class Glow
    {
        public static readonly int A = Shader.PropertyToID("_QS_GlowA"), B = Shader.PropertyToID("_QS_GlowB"), T = Shader.PropertyToID("_QS_GlowT");

        // How many pictures: the first one has a quarter of the size, every next one half of that. The bigger the picture, the more there are, so a lamp
        // glows just as wide at every resolution. In between two numbers each of them is softened a little more.
        public static int Sizes(int w, int h, out float spread)
        {
            float x = Mathf.Log(Mathf.Max(w, h), 2f) - 4f; int n = Mathf.Clamp(Mathf.FloorToInt(x), 4, 8);
            spread = Mathf.Clamp(x + 0.5f - n, 0.5f, 1.5f);
            return n - 1;
        }
        // Wide or narrow (see Weight), there is always the same amount of light.
        public static float Even(int sizes, float weight)
        {
            float sum = 2f, k = weight;
            for (int i = 1; i < sizes; i++) { sum += k; k *= weight; }
            return (sizes + 1) / sum;
        }
        public static float Power(float threshold) => 1f + Mathf.Clamp(threshold, 0f, 4f) / 0.85f;
        public static float Weight(float scatter) => scatter <= 0.7f ? Mathf.Lerp(0.4f, 1f, scatter / 0.7f) : Mathf.Lerp(1f, 1.3f, (scatter - 0.7f) / 0.3f);
        // The PC version adds 7.3% of all sizes together.
        public static float Amount(float intensity) => 0.0732f * Level(intensity) / 0.693f;
        private static float Level(float intensity) => intensity <= 0f ? 0f : intensity * Mathf.Clamp(Mathf.Sqrt(0.8f / intensity), 0.6f, 1.4f); // strong presets are held back a little, weak ones helped
    }

    // The headset's glow and lens flare, drawn right before the last step (HeadPass.cs calls it there). All of it happens in small pictures, the largest has
    // a quarter of the size, and the last step then needs one look per pixel. Before 2.4.0 that step looked at 16 spots for every single pixel.
    internal static unsafe class HeadGlow
    {
        private static Material _mat; private static CommandBuffer _cb; private static Matrix4x4 _one;
        private static RenderTexture[] _down, _up; private static RenderTexture _out, _lamps, _disc;
        private static int _w, _h, _sizes, _pendW, _pendH; private static float _spread, _pendAt; private static bool _square, _dead, _new, _shown, _rec, _recFlare, _recGlow; private static float _off; private static int _skipped;
        private static RenderTextureDescriptor _like; private static RenderTargetIdentifier _recLevel;
        private static float _amount, _power = 2f, _weight = 1f, _flare; private static Color _tint = Color.white;

        private static readonly int InId = Shader.PropertyToID("_QS_GlowIn"), LowId = Shader.PropertyToID("_QS_GlowLow"), FlareId = Shader.PropertyToID("_QS_GlowF"),
            TexId = Shader.PropertyToID("_QS_GlowTex"), OnId = Shader.PropertyToID("_QS_GlowOn");

        public static bool Want { get; private set; }
        public static bool Flares => _flare > 0f && !_dead;
        public static bool Possible => !_dead && ShaderPack.HeadGlow != null;

        // From the preset and the menu. amount 0: only the lens flare.
        public static void Set(float amount, float threshold, float scatter, Color tint, float flare)
        {
            _amount = Mathf.Max(0f, amount); _power = Glow.Power(threshold); _weight = Glow.Weight(scatter); _tint = tint; _flare = Mathf.Max(0f, flare);
            Send();
        }

        private static void Send()
        {
            if (_mat == null || _sizes == 0) return;
            bool square = Mathf.Abs(_power - 2f) < 0.02f && _mat.passCount > 8; if (square != _square) { _square = square; _rec = false; }
            bool glow = _amount > 0f; float much = glow ? _amount * Glow.Even(_sizes, _weight) : 1f;
            _mat.SetVector(Glow.A, new Vector4(_power, 1f, 4f, glow ? _weight : 1f));
            _mat.SetVector(Glow.B, glow ? new Vector4(_tint.r * much, _tint.g * much, _tint.b * much, 2f) : new Vector4(1f, 1f, 1f, 0f));
            _mat.SetVector(FlareId, new Vector4(_flare / much, _w / (float)Mathf.Max(1, _h), 0f, 0f));
        }

        // Straight ahead in each eye (xy left, zw right): the middle the reflections in a lens turn around.
        public static void Middle(Vector4 mid) { if (_mat != null) _mat.SetVector(WorldFx.OvMidId, mid); }

        // Once per frame, before the headset's camera draws. The pictures are made here, not in the middle of drawing.
        public static void Frame(bool on)
        {
            Want = false;
            if (_dead) return;
            if (!on)
            {
                if (_shown) Hide();
                if (_out != null && Time.unscaledTime > _off) Free();
                return;
            }
            _off = Time.unscaledTime + 5f;
            try
            {
                if (_mat == null)
                {
                    if (ShaderPack.HeadGlow == null) { Fail("the shader isn't supported here"); return; }
                    _one = Matrix4x4.identity;
                    _mat = new Material(ShaderPack.HeadGlow) { name = "QuestShade_HeadGlow", hideFlags = HideFlags.HideAndDontSave };
                    ShaderPack.SetStereo(_mat, true);
                }
                if (HeadPass.Missing) { Fail("this game version works differently"); return; }
                if (_new) { _new = false; Free(); Make(); }
                else if (_out != null && !_out.IsCreated()) { Free(); Make(); }
                Want = true;
            }
            catch (Exception e) { Fail(e.Message); }
        }

        // The level is finished. level: that picture, like: how it is described.
        public static void Draw(IntPtr context, RenderTargetIdentifier* level, RenderTextureDescriptor* like)
        {
            int* size = (int*)like; // width, height, smoothing, eyes
            if (_out == null) { _like = *like; _w = size[0]; _h = size[1]; _pendW = _w; _pendH = _h; _new = true; return; }
            if (size[0] != _w || size[1] != _h)
            {
                // Dynamic resolution jitters rapidly during loading screens: wait until a new size settles before rebuilding 11 stereo RTs.
                float now = Time.unscaledTime;
                if (size[0] != _pendW || size[1] != _pendH) { _pendW = size[0]; _pendH = size[1]; _pendAt = now + (LoadingCard.Loading ? 0.5f : 0.25f); }
                else if (now >= _pendAt) { _like = *like; _w = size[0]; _h = size[1]; _new = true; }
            }
            else { _pendW = _w; _pendH = _h; }
            bool flare = _flare > 0f, glow = _amount > 0f;
            if (!_rec || flare != _recFlare || glow != _recGlow || !Same(level)) { Record(*level, glow, flare); _recLevel = *level; _recFlare = flare; _recGlow = glow; _rec = true; }
            var ctx = *(ScriptableRenderContext*)&context;
            ctx.ExecuteCommandBuffer(_cb);
            _shown = true; _skipped = 0;
        }

        private static bool Same(RenderTargetIdentifier* level)
        {
            fixed (RenderTargetIdentifier* was = &_recLevel) { long* a = (long*)was, b = (long*)level; for (int i = 0; i < 5; i++) if (a[i] != b[i]) return false; }
            return true;
        }

        // This frame there is nothing to make a glow from. Said once if it stays like that.
        public static void Skip(string why)
        {
            if (_shown) Hide();
            if (++_skipped == 200) Mod.Log.Warning("Headset glow: not possible right now (" + why + ")");
        }

        private static void Hide() { _shown = false; Shader.SetGlobalFloat(OnId, 0f); }

        public static void Fail(string why)
        {
            if (_dead) return;
            _dead = true; Want = false;
            try { Hide(); Free(); } catch { }
            Mod.Log.Warning("Headset glow and lens flare are off, they don't work here (" + why + ")");
        }

        public static void Off() { Want = false; if (_out != null) Free(); }

        private static void Free()
        {
            if (_shown) Hide();
            if (_down != null) for (int i = 0; i < _down.Length; i++) { Drop(ref _down[i]); Drop(ref _up[i]); }
            Drop(ref _out); Drop(ref _lamps); Drop(ref _disc);
            _down = _up = null; _rec = false;
        }
        private static void Drop(ref RenderTexture rt) { if (rt == null) return; rt.Release(); UnityEngine.Object.Destroy(rt); rt = null; }

        private static void Make()
        {
            _sizes = Glow.Sizes(_w, _h, out _spread);
            _down = new RenderTexture[_sizes]; _up = new RenderTexture[_sizes];
            int w = Math.Max(1, (_w + 2) / 4), h = Math.Max(1, (_h + 2) / 4);
            _out = HeadPass.Picture(_like, w, h, false, "QuestShade_Glow");
            for (int i = 0; i < _sizes; i++)
            {
                _down[i] = HeadPass.Picture(_like, w, h, true, "QuestShade_GlowDown" + i);
                if (i > 0 && i < _sizes - 1) _up[i] = HeadPass.Picture(_like, w, h, true, "QuestShade_GlowUp" + i);
                if (i == 2) { _lamps = HeadPass.Picture(_like, w, h, true, "QuestShade_Lamps"); _disc = HeadPass.Picture(_like, w, h, true, "QuestShade_Discs"); }
                w = Math.Max(1, (w + 1) / 2); h = Math.Max(1, (h + 1) / 2);
            }
            Send();
            Mod.Log.Msg($"Headset glow: {_w}x{_h} per eye, {_sizes} small pictures, the largest {_out.width}x{_out.height} ({(HeadPass.HdrIs32 ? "32-bit HDR" : "64-bit HDR")})");
        }

        // All the steps in a row. The list is only written again when a picture changes, or when the lens flare is switched on or off.
        private static void Record(RenderTargetIdentifier level, bool glow, bool flare)
        {
            var cb = _cb ??= new CommandBuffer { name = "QuestShade glow" }; cb.Clear();
            int last = _sizes - 1;
            cb.SetGlobalTexture(InId, level);
            Step(cb, _down[0], _square ? 8 : 0, new Vector4(1f / _w, 1f / _h, 0f, 0f));
            for (int i = 1; i <= last; i++) { cb.SetGlobalTexture(InId, Id(_down[i - 1])); Step(cb, _down[i], 1, new Vector4(1f / _down[i - 1].width, 1f / _down[i - 1].height, 0f, 0f)); }
            if (flare)
            {
                cb.SetGlobalTexture(InId, Id(_down[1])); cb.SetGlobalTexture(LowId, Id(_down[last])); Step(cb, _lamps, 4, Vector4.zero);
                cb.SetGlobalTexture(InId, Id(_lamps)); Step(cb, _disc, 5, Vector4.zero);
                cb.SetGlobalTexture(LowId, Id(_disc)); Step(cb, _lamps, 6, Soft(_disc, 1f));
            }
            var low = _down[last];
            if (glow)
                for (int i = last - 1; i >= 1; i--) { cb.SetGlobalTexture(InId, Id(_down[i])); cb.SetGlobalTexture(LowId, Id(low)); Step(cb, _up[i], 2, Soft(low, _spread)); low = _up[i]; }
            else { low = _up[1]; Target(cb, low); cb.ClearRenderTarget(false, true, Color.clear); }
            // Pass 7 blends in-shader (QSG_A + flare) into _down[1], so no hardware Blend One One is needed on 32-bit HDR targets.
            if (flare) { cb.SetGlobalTexture(InId, Id(low)); cb.SetGlobalTexture(LowId, Id(_lamps)); Step(cb, _down[1], 7, Vector4.zero); low = _down[1]; }
            cb.SetGlobalTexture(InId, Id(_down[0])); cb.SetGlobalTexture(LowId, Id(low)); Step(cb, _out, 3, Soft(low, _spread));
            cb.SetGlobalTexture(TexId, Id(_out)); cb.SetGlobalFloat(OnId, 1f);
        }

        private static Vector4 Soft(RenderTexture low, float spread) => new Vector4(0f, 0f, spread / low.width, spread / low.height);
        private static RenderTargetIdentifier Id(RenderTexture rt) => new RenderTargetIdentifier(rt, 0, CubemapFace.Unknown, -1); // both eyes
        private static void Target(CommandBuffer cb, RenderTexture to)
        {
            cb.SetRenderTarget(Id(to), RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
            cb.SetViewport(new Rect(0f, 0f, to.width, to.height));
        }
        private static void Step(CommandBuffer cb, RenderTexture to, int pass, Vector4 t)
        {
            Target(cb, to); cb.SetGlobalVector(Glow.T, t);
            cb.DrawProcedural(_one, _mat, pass, MeshTopology.Quads, 4);
        }
    }
}
