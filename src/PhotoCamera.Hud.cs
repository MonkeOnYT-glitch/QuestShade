using System;
using UnityEngine;

namespace QuestShade
{
    // Camera overlays with writing on them: the bodycam and the GoPro one. Only ever on the camera's pictures, never in the headset.
    // The GoPro layout comes from bodycam-overlays by Zix (MIT, see THIRD_PARTY_NOTICES). The letters are Barlow, Share Tech Mono and Rajdhani (OFL).
    internal sealed partial class PhotoCamera
    {
        private Overlay _hud; private RenderTexture _hudRT; private string _hudText; private float _hudNext;
        private static readonly int[][] HudWide =
        {
            new[] { 128,189,183,406,317,517,396,90,174,174,243,300,145,230,152,253,325,198,307,302,323,302,302,276,306,296,186,166,300,300,300,280,506,341,346,339,348,330,312,343,358,154,325,346,312,399,376,347,334,330,341,325,325,358,339,488,337,329,305,227,253,227,277,285,129,302,315,301,315,306,209,309,312,149,145,299,136,475,312,314,318,318,218,280,206,310,285,422,288,277,261,200,108,200,315 },
            new[] { 346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346,346 },
            new[] { 141,152,226,428,337,474,396,120,196,196,255,362,131,200,131,262,343,214,316,326,346,324,336,276,347,336,131,131,360,363,363,298,478,357,355,344,354,307,288,349,369,171,334,357,288,465,375,353,339,364,350,345,284,358,334,517,346,331,334,207,262,207,327,238,191,332,337,263,337,316,227,332,335,158,158,302,158,511,335,326,337,332,223,280,226,335,300,445,296,302,288,202,148,202,362 },
        };

        private void UpdateHud(Config cfg)
        {
            var want = !Open || (Hidden && !Streaming) || Fx == null || !Fx.CanHud ? Overlay.Off : cfg.OverlayCamera >= Overlay.Bodycam ? cfg.OverlayCamera
                : cfg.Timestamp == StampMode.PoliceBodycam && Mode == CamMode.PoliceCam ? Overlay.Bodycam : Overlay.Off;
            if (want == Overlay.Off) { _hud = want; if (_hudRT != null) { _hudRT.Release(); UnityEngine.Object.Destroy(_hudRT); _hudRT = null; } return; }
            bool bodycam = want == Overlay.Bodycam;
            if (want == _hud && _hudRT != null && _hudRT.IsCreated() && Time.unscaledTime < _hudNext) return;
            _hudNext = Time.unscaledTime + 0.1f;
            var now = DateTime.Now; var en = System.Globalization.CultureInfo.InvariantCulture;
            string text = (int)want + now.ToString("yyyyMMddHHmmss", en) + cfg.OverlayNumber + "|" + cfg.OverlayName;
            if (text == _hudText && want == _hud && _hudRT != null && _hudRT.IsCreated()) return;
            var art = ShaderPack.Tex(bodycam ? "QSHudAxon" : "QSHudGoPro"); var letters = ShaderPack.Tex("QSHudText");
            if (art == null || letters == null) { _hud = Overlay.Off; return; }
            if (_hudRT != null && _hudRT.width != art.width) { _hudRT.Release(); UnityEngine.Object.Destroy(_hudRT); _hudRT = null; }
            if (_hudRT == null)
                _hudRT = new RenderTexture(art.width, art.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
                { name = "QuestShade_CameraOverlay", hideFlags = HideFlags.HideAndDontSave, useMipMap = true, autoGenerateMips = false, filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp };
            _hud = want; _hudText = text;
            var was = RenderTexture.active;
            Fx.HudArt(art, _hudRT);
            void T(string s, int font, float x, float y, float size, float gap, int align, Color c) => HudLine(letters, s, font, x, y, size, gap, align, c, bodycam ? 1f : 3f);
            if (bodycam)
            {
                T(now.ToString("yyyy-MM-dd", en), 0, 208f, 55.5f, 88.5f, -1f, 0, Color.white);
                T("T" + now.ToString("HH", en), 0, 514f, 55.5f, 88.5f, -1f, 0, Color.white);
                T(":", 0, 592f, 55.5f, 88.5f, 0f, 0, Color.white);
                T(now.ToString("mm", en), 0, 661f, 55.5f, 88.5f, -1f, 0, Color.white);
                T(":", 0, 726f, 55.5f, 88.5f, 0f, 0, Color.white);
                T(now.ToString("ss", en) + "Z", 0, 876f, 55.5f, 88.5f, -1f, 1, Color.white);
                T(cfg.OverlayNumber, 0, 876f, 137f, 79f, 0.7f, 1, Color.white);
            }
            else
            {
                T(now.ToString("ddd MMM dd yyyy", en).ToUpperInvariant(), 1, 119f, 50.5f, 11f, 0f, -1, new Color(0.667f, 0.667f, 0.667f));
                T(cfg.OverlayName.ToUpperInvariant(), 2, 29f, 92.2f, 14f, 1f, -1, Color.white);
                T(now.ToString("HH", en), 1, 29f, 120.6f, 16f, 1f, -1, Color.white);
                T(now.ToString("mm", en), 1, 61.92f, 120.6f, 16f, 1f, -1, Color.white);
                T(now.ToString("ss", en), 1, 94.84f, 120.6f, 16f, 1f, -1, Color.white);
            }
            _hudRT.GenerateMips();
            RenderTexture.active = was;
        }

        // One line of writing. align: -1 x is its left end, 0 its middle, 1 its right end.
        private void HudLine(Texture2D letters, string s, int font, float x, float y, float size, float gap, int align, Color c, float dense)
        {
            if (string.IsNullOrEmpty(s)) return;
            if (s.Length > 24) s = s.Substring(0, 24);
            float k = size / 640f, wide = -gap; var w = HudWide[font];
            int At(char ch) => ch < ' ' || ch > '~' ? '?' - ' ' : ch - ' ';
            foreach (char ch in s) wide += w[At(ch)] * k + gap;
            if (align == 0) x -= wide / 2f; else if (align > 0) x -= wide;
            var v = new float[48];
            for (int i = 0; i < s.Length; i++) { int g = At(s[i]); v[i] = g; v[24 + i] = x + w[g] * k / 2f; x += w[g] * k + gap; }
            Matrix4x4 M(int from) { var m = new Matrix4x4(); for (int e = 0; e < 16; e++) m[e >> 2, e & 3] = v[from + e]; return m; }
            Fx.HudText(letters, _hudRT, M(0), M(16), M(32), new Vector4(_hudRT.width / dense, _hudRT.height / dense, y, size / 64f),
                new Vector4(font == 0 ? 1f : 0f, font == 1 ? 1f : 0f, font == 2 ? 1f : 0f, 0f), new Vector4(c.r, c.g, c.b, dense));
        }

        private bool DrawHud(RenderTexture dst)
        {
            if (_hud == Overlay.Off || _hudRT == null) return false;
            bool bodycam = _hud == Overlay.Bodycam; float dense = bodycam ? 1f : 3f, unit = Mathf.Min(dst.width, dst.height) / 1080f;
            float b = Mathf.PingPong(Time.unscaledTime / 1.2f, 1f);
            Fx.HudDraw(_hudRT, dst, _vertical, new Vector4(_hudRT.width / dense, _hudRT.height / dense, unit * (bodycam ? 0.47f : 1.6f), bodycam ? 1f : 0f),
                bodycam ? Vector4.zero : new Vector4(123f, 34.5f, 4f, Mathf.Lerp(1f, 0.1f, b * b * (3f - 2f * b))), bodycam ? new Vector4(34f * unit, 30f * unit, dense, 0f) : new Vector4(8f * unit, 4f * unit, dense, 0f));
            return true;
        }
    }
}
