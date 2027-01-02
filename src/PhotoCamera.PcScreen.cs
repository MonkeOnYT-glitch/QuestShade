using System;
using UnityEngine;

namespace QuestShade
{
    // PC: the camera's picture for the game's window (PcScreen.cs puts it there). While a video or stream runs it's the video's own picture. Otherwise the
    // camera draws one just like it, with the same effects, colours and overlay, and the camera's own little screen gets a small copy.
    internal sealed partial class PhotoCamera
    {
        private RenderTexture _pcRaw, _pcMid, _pcPic; private bool _pcOn, _pcHQ, _pcDeep, _pcDrawn, _pcSide, _pcFailed; private int _pcW, _pcH;

        private static RenderTexture PcPicture(int w, int h, int depth, string name)
        {
            var t = new RenderTexture(w, h, depth, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = name, antiAliasing = 1, useMipMap = false, hideFlags = HideFlags.HideAndDontSave };
            t.Create(); return t;
        }

        // The one the window shows. A new size starts with the last picture, until the camera has drawn a new one.
        private void PcSize(int w, int h)
        {
            if (_pcPic is not null && _pcPic.width == w && _pcPic.height == h) return;
            var was = _pcPic; _pcPic = PcPicture(w, h, 0, "QuestShade_Window");
            if (was is not null) { Graphics.Blit(was, _pcPic); PcScreen.Swap(was, _pcPic); Free(ref was); }
        }

        // No video is running. false: the window shows your headset, and the camera only draws its little screen.
        private bool PcScreenTick(Config cfg, Camera head, float dt)
        {
            if (_pcFailed || !PcScreen.Wanted(cfg)) { PcScreenOff(); return false; }
            try
            {
                bool hq = Fx != null && Fx.CanPost, deep = hq && Fx.WantsHQ && Fx.WantsDepth;
                PcScreen.Fit(cfg, _vertical, out int w, out int h);
                if (!_pcOn || hq != _pcHQ || deep != _pcDeep || w != _pcW || h != _pcH)
                {
                    LeavePreviewHQ(); _pcOn = true; _pcHQ = hq; _pcDeep = deep; _pcW = w; _pcH = h; PcSize(w, h);
                    if (hq) { _pcRaw = MakeRaw(w, h, "QuestShade_WindowRaw", deep); BeginHQ(deep); } else _pcRaw = PcPicture(w, h, 24, "QuestShade_WindowRaw");
                    _cam.targetTexture = _pcRaw;
                }
                if (_pcDrawn)
                {
                    _pcDrawn = false; long t = Prof.Now;
                    bool little = cfg.PreviewEnabled && !Hidden && ScreenInView(head);
                    // Like in a video: the colours once more, because you see the camera's own screen through them too.
                    bool twice = hq && cfg.MatchPreview, atOnce = twice && !little && !Fx.MotionBlurActive;
                    var first = twice && !atOnce ? _pcMid ??= PcPicture(w, h, 0, "QuestShade_WindowMid") : _pcPic;
                    if (hq) Fx.ProcessHQ(_pcRaw, first, Fx.WantsHQ && Perf.RecordingExtras, motionBlur: true, quick: true, grade2: atOnce); else Graphics.Blit(_pcRaw, first);
                    if (little) { Smaller(first, _previewRT); DrawStamp(_previewRT); }
                    if (!ReferenceEquals(first, _pcPic) && !Fx.GradeAgain(first, _pcPic)) Graphics.Blit(first, _pcPic);
                    if (!RealShade.Twice) RealShade.Paint(_pcPic, true);
                    DrawStamp(_pcPic); PcScreen.Show(_pcPic, _pcSide);
                    Prof.Add("cam: PC screen", t);
                }
                _accum += dt; float step = 1f / PcScreen.Rate(dt);
                bool render = _accum >= step && !(Perf.Hitch(dt) && _accum < step * 2f);
                if (render) { _accum = Mathf.Min(_accum - step, step); _pcDrawn = true; _pcSide = _vertical; }
                if (_cam.enabled != render) _cam.enabled = render;
                return true;
            }
            catch (Exception e) { _pcFailed = true; Mod.Log.Warning("PC screen: shows the headset again (" + e.Message + ")"); PcScreenOff(); return false; }
        }

        // A picture of a video or stream, before ReShade and the overlay go over it.
        private void PcScreenVideo(Config cfg, RenderTexture frame)
        {
            if (_pcFailed || !PcScreen.Wanted(cfg)) { PcScreenOff(); return; }
            if (!RealShade.Twice) { PcScreen.Show(frame, _vertical); return; } // they follow right after this, still before the window is drawn
            PcScreen.Fit(cfg, _vertical, out int w, out int h); PcSize(w, h); // ReShade does the window by itself: this one doesn't get it from us
            Smaller(frame, _pcPic); DrawStamp(_pcPic); PcScreen.Show(_pcPic, _vertical);
        }

        // A video ended and takes its pictures with it: the window keeps the last one until the camera has drawn a new one.
        private void PcScreenKeep()
        {
            var was = PcScreen.Pic; if (was is null || ReferenceEquals(was, _pcPic)) return;
            if (_pcPic is null) PcSize(was.width, was.height);
            Graphics.Blit(was, _pcPic); PcScreen.Show(_pcPic, _vertical);
        }

        // Half the size at a time, so thin lines don't flicker in the small one.
        private static void Smaller(RenderTexture from, RenderTexture to)
        {
            RenderTexture at = from, mine = null; int w = from.width, h = from.height;
            while (w > to.width * 2)
            {
                w /= 2; h /= 2; var next = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB); Graphics.Blit(at, next);
                if (mine is not null) RenderTexture.ReleaseTemporary(mine); at = mine = next;
            }
            Graphics.Blit(at, to); if (mine is not null) RenderTexture.ReleaseTemporary(mine);
        }

        // The camera is needed for something else (a photo, a video). The window keeps its last picture. Whoever calls this tells the camera where to draw.
        private void LeavePcScreen()
        {
            if (!_pcOn) return;
            _pcOn = _pcDrawn = false; EndHQ(); Free(ref _pcRaw); Free(ref _pcMid); if (!Recording) Fx?.EndRecording();
        }

        private void PcScreenOff()
        {
            if (_pcOn) { LeavePcScreen(); if (_cam != null) _cam.targetTexture = _previewRT; }
            if (PcScreen.Pic is not null) PcScreen.Show(null, false);
            if (_pcPic is not null) Free(ref _pcPic);
        }
    }
}
