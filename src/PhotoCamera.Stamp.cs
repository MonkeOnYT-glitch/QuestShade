using System;
using UnityEngine;

namespace QuestShade
{
    public enum StampMode { Off, PoliceBodycam, AllModes }

    // The date + time in the corner. It's drawn onto the finished picture, after blur, glow, lens dirt and everything else, so nothing can smear it.
    internal sealed partial class PhotoCamera
    {
        private const string Letters = "\u00000123456789-:QSBODYCAMX"; // the order of the letters in the QSStamp picture
        private bool _stampOn;
        private int _overlayLayer = -2;
        private float _stampNext;
        private string _stampText;
        private Matrix4x4 _stA, _stB, _stC;

        internal int OverlayMask => _overlayLayer >= 0 ? 1 << _overlayLayer : 0;
        internal int LensOnlyLayer => Open ? _overlayLayer : -1;

        private int PickOverlayLayer()
        {
            for (int l = 31; l >= 8; l--)
                if (l != _screenLayer && string.IsNullOrEmpty(LayerMask.LayerToName(l))) return l;
            return -1;
        }

        private void UpdateStamp(Config cfg, Camera head)
        {
            if (_overlayLayer == -2)
            {
                _overlayLayer = PickOverlayLayer();
                Mod.Log.Msg(_overlayLayer >= 0 ? $"Camera: lens-only layer {_overlayLayer}" : "Camera: no free lens-only layer");
                _layoutMode = -1;
            }
            if (_overlayLayer >= 0 && Open && _cam != null)
            {
                int ob = 1 << _overlayLayer;
                if (head != null && (head.cullingMask & ob) != 0) head.cullingMask &= ~ob;
                if ((_cam.cullingMask & ob) == 0) _cam.cullingMask |= ob;
            }
            UpdateHud(cfg);
            _stampOn = _hud == Overlay.Off && Open && (!Hidden || Streaming) && Fx != null && Fx.CanStamp && (cfg.Timestamp == StampMode.AllModes || (cfg.Timestamp == StampMode.PoliceBodycam && Mode == CamMode.PoliceCam));
            if (!_stampOn || Time.unscaledTime < _stampNext) return;
            _stampNext = Time.unscaledTime + 0.2f;
            string t = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + (Mode == CamMode.PoliceCam ? "\nQS BODY CAM X1" : "");
            if (t == _stampText) return;
            _stampText = t;
            var v = new float[48];
            var lines = t.Split('\n');
            for (int l = 0; l < lines.Length && l < 2; l++)
                for (int i = 0; i < lines[l].Length; i++)
                {
                    int at = 24 - lines[l].Length + i;
                    if (at >= 0) v[l * 24 + at] = Mathf.Max(0, Letters.IndexOf(lines[l][i]));
                }
            Matrix4x4 M(int from) { var m = new Matrix4x4(); for (int e = 0; e < 16; e++) m[e >> 2, e & 3] = v[from + e]; return m; }
            _stA = M(0); _stB = M(16); _stC = M(32);
        }

        private void DrawStamp(RenderTexture dst)
        {
            if (dst == null || Fx == null) return;
            var was = RenderTexture.active;
            if (Covered) Fx.Cover(dst, StudioBlack, StudioWhite); // under the overlay: the clock keeps running over a black picture, like on a real recorder
            if (DrawHud(dst) || !_stampOn || _stampText == null) { RenderTexture.active = was; return; }
            Fx.DrawStamp(dst, ShaderPack.Tex("QSStamp"), _stA, _stB, _stC, _vertical);
            RenderTexture.active = was;
        }

        private void HideStamp() { _stampOn = false; _hud = Overlay.Off; }
    }
}
