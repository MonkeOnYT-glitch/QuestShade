using System;
using UnityEngine;

namespace QuestShade
{
    // The Timeline studio's animated effects. They go on top of the preset and of the slow-mo effects, and only on the camera's materials:
    // your own view in the headset never changes.
    internal sealed partial class Effects
    {
        private readonly float[] _st = new float[Studio.Count]; private bool _stOn;
        private Vector4 _lensDistort, _hurtNow, _toneCam; private float _slowK;
        private float St(Fx f) => _st[(int)f];

        // The values of this moment, or null: nothing going on.
        public void SetStudio(float[] now)
        {
            if (_matMono == null) return;
            bool on = now != null, changed = on != _stOn || (on && !_slowBase); // the preset was just applied again: put them back on top
            if (on) for (int i = 0; i < _st.Length; i++) { if (Mathf.Abs(now[i] - _st[i]) > 0.0005f) changed = true; _st[i] = now[i]; }
            else if (_stOn) Array.Clear(_st, 0, _st.Length);
            _stOn = on;
            if (!changed) return;
            if (_cfg != null) SendExtra(_cfg, false);
            SendDistort(); SendHurt(); SendTone();
        }

        private void SendCam(int id, Vector4 v)
        {
            _matMono.SetVector(id, v);
            if (_matPre != null) _matPre.SetVector(id, v);
            if (_post != null) _post.SetVector(id, v);
        }

        private void SendDistort()
        {
            var v = _lensDistort; float b = St(Fx.Bulge);
            if (b != 0f)
            {
                if (v.x == 0f && v.y == 0f) v.y = 1f; // the preset has none
                // Pinching has to stay weaker: past this the corners fold over and show the picture mirrored.
                v.x = b > 0f ? Mathf.Min(v.x + b * 0.6f, Mathf.Max(1.2f, v.x)) : Mathf.Max(v.x + b * 0.35f, Mathf.Min(-0.4f, v.x));
                v.y = Mathf.Clamp(v.y - b * (b > 0f ? 0.18f : 0.1f), 0.6f, 1.4f);
            }
            SendCam(ID.Distort, v); _postPlainAsk = true;
        }
        private void SendHurt() { var v = _hurtNow; v.x = Mathf.Max(v.x, St(Fx.RedPulse)); SendCam(ID.Hurt, v); _postPlainAsk = true; }
        private void SendTone()
        {
            var v = _toneCam;
            if (_stOn) { v.x *= MathF.Pow(2f, 2f * St(Fx.Brightness)); v.w = Mathf.Clamp(v.w + St(Fx.Saturation), -1f, 2f); }
            _postTone = v;
            SendCam(ID.Tone, v);
        }

        // Colour fringe, grain, dark edges and the glitch / TV effects: preset + slow-mo + studio.
        private void SendExtra(Config cfg, bool headsetToo)
        {
            var mats = _slowMats; mats[0] = _mat; mats[1] = _matMono; mats[2] = _matPre; mats[3] = _post;
            if (!_slowBase)
            {
                _slowBases.Clear();
                foreach (var m in mats)
                    if (m != null) _slowBases[m.Pointer] = new Plain { Ca = m.GetVector(ID.CA), Grain = m.GetVector(ID.Grain), Vig = m.GetVector(ID.Vignette), VigC = m.GetVector(ID.VignetteCenter),
                        Glitch = m.GetVector(ID.Glitch), Noise = m.GetVector(ID.Noise), Scan = m.GetVector(ID.Scan), Posterize = m.GetVector(ID.Posterize), Curve = m.GetVector(ID.Curve) };
                _slowBase = true;
            }
            for (int i = headsetToo ? 0 : 1; i < mats.Length; i++)
            {
                var m = mats[i];
                if (m == null || !_slowBases.TryGetValue(m.Pointer, out var b)) continue;
                bool cam = i > 0; float k = _slowK;
                float fringe = k * cfg.SlowFxFringe * 1.5f, grain = k * cfg.SlowFxGrain * 0.7f, dark = k * cfg.SlowFxVignette * 2.4f;
                if (cam) { fringe += 4f * St(Fx.Fringe); grain += 1.4f * St(Fx.Grain); }

                var ca = b.Ca; ca.x += fringe; m.SetVector(ID.CA, ca);
                var g = b.Grain;
                if (grain > 0f) { if (g.x <= 0f) g = new Vector4(0f, 0.8f, 1.5f, 0f); g.x += grain; }
                m.SetVector(ID.Grain, g);
                var v = b.Vig; var vc = b.VigC;
                if (cam) dark += (v.w > 0.5f ? 0.8f : 2.4f) * St(Fx.Vignette); // the other kind of vignette gets dark much sooner
                if (dark > 0f) { if (v.x <= 0f) { v = new Vector4(0f, 1f, 1f, 0f); vc = new Vector4(0.5f, 0.5f, 0f, 0f); m.SetVector(ID.VignetteColor, new Vector4(0f, 0f, 0f, 1f)); } v.x += dark; }
                m.SetVector(ID.Vignette, v); m.SetVector(ID.VignetteCenter, vc);
                if (!cam) continue;

                float f = St(Fx.Glitch); var x = b.Glitch;
                if (f > 0f) { if (x.x <= 0f) x = new Vector4(0f, 40f, 12f, 0f); x.x = Mathf.Clamp01(x.x + f); }
                m.SetVector(ID.Glitch, x);
                x = b.Noise; x.x = Mathf.Clamp01(x.x + St(Fx.Static)); m.SetVector(ID.Noise, x);
                x = b.Curve; x.x = Mathf.Clamp01(x.x + 0.6f * St(Fx.OldTv)); m.SetVector(ID.Curve, x);
                f = St(Fx.ScanLines); x = b.Scan;
                if (f > 0f) { if (x.x <= 0f) x = new Vector4(0f, 270f, 1f, 1f); x.x = Mathf.Clamp01(x.x + 0.35f * f); }
                m.SetVector(ID.Scan, x);
                f = St(Fx.Blocky); x = b.Posterize;
                if (f > 0f) { float steps = 64f * MathF.Pow(3f / 64f, f); x.x = x.x > 1f ? Mathf.Min(x.x, steps) : steps; }
                m.SetVector(ID.Posterize, x);
            }
            _postPlainAsk = true;
        }

        // Fade to black and white flash: one flat colour over the finished picture. It goes through the pass that draws the overlays.
        private readonly Texture2D[] _coverTex = new Texture2D[2]; private readonly int[] _coverNow = { -1, -1 };
        public void Cover(RenderTexture dst, float black, float white)
        {
            if (!CanHud || dst == null) return;
            for (int i = 0; i < 2; i++)
            {
                float v = Mathf.Clamp01(i == 0 ? black : white);
                // The picture is mixed in linear light. Without the curve a fade would be over long before its end.
                int a = Mathf.RoundToInt(255f * (i == 0 ? 1f - MathF.Pow(1f - v, 2.2f) : MathF.Pow(v, 2.2f)));
                if (a == 0) continue;
                var t = _coverTex[i];
                if (t == null)
                {
                    t = _coverTex[i] = new Texture2D(1, 1, TextureFormat.RGBA32, false, true) { name = "QuestShade_Cover", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave };
                    _coverNow[i] = -1;
                }
                if (_coverNow[i] != a)
                {
                    _coverNow[i] = a; byte c = i == 0 ? (byte)0 : (byte)a;
                    t.SetPixels32(new[] { new Color32(c, c, c, (byte)a) }); t.Apply(false, false);
                }
                _post.SetVector(StSize, new Vector4(dst.width, dst.height, 0f, 0f)); _post.SetVector(HdPlace, new Vector4(dst.width, dst.height, 1f, 0f));
                _post.SetVector(HdDot, Vector4.zero); _post.SetVector(HdEdge, new Vector4(0f, 0f, 1f, 0f));
                _post.SetVector(RectId, Vector4.zero);
                Graphics.Blit(t, dst, _post, 12);
            }
        }
    }
}
