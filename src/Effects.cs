using System.Runtime.InteropServices;
using System;
using System.IO;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;

namespace QuestShade
{
    internal sealed partial class Effects
    {
        public bool Active { get; private set; }
        public Camera BoundCamera => _cam;
        public Transform BoundTransform { get { if (_camT == null || _camTFor != _cam) { _camTFor = _cam; _camT = _cam != null ? _cam.transform : null; } return _camT; } }
        private Transform _camT; private Camera _camTFor;
        public string Status { get; private set; } = "starting";

        private Material _mat;
        private Material _matMono;
        private bool _cbRegistered, _stereoReady, _headLogged;
        public Camera PhotoCamera; public PhotoCamera Held;
        private bool _bundleTried;
        private Texture2D _lut;

        private Camera _cam;
        private UniversalAdditionalCameraData _data;
        private UniversalRenderer _renderer;
        private Material _origBlit;
        private IntermediateTextureMode _origMode;
        private bool _hooked;

        private bool _dirty = true, _hasAnything, _hasHQ;
        private Vector4 _flareVec;
        private float _dirtAmt;
        private Texture2D _dirtTex;
        private bool LensFx => _flareVec.x > 0f || _dirtAmt > 0f;
        private Vector4 _godVec;
        public float GodRays => _godVec.x;
        private Transform _sunT; private int _sunScene = -1; private float _sunLookAt;
        private float _baseExposure, _tonemap, _appliedEv = float.NaN, _appliedLift, _adaptStrength = -1f;
        private int _frame;

        private static bool IsQuest => Application.platform == RuntimePlatform.Android;

        public void MarkDirty() => _dirty = true;
        private float _rebuiltAt = -10f; private string _lutKey, _gradeKey; // _gradeKey: the colours in use, null = none

        private bool EnsureShader()
        {
            if (_mat != null) return true;
            if (_bundleTried) return false;
            _bundleTried = true;
            if (!ShaderPack.Load()) { Status = ShaderPack.Error; return false; }
            _mat = new Material(ShaderPack.FinalBlit) { name = "QuestShade_FinalBlit_XR", hideFlags = HideFlags.HideAndDontSave };
            _matMono = new Material(ShaderPack.FinalBlitLens != null ? ShaderPack.FinalBlitLens : ShaderPack.FinalBlit) { name = "QuestShade_FinalBlit", hideFlags = HideFlags.HideAndDontSave };
            _mat.SetVector(ID.God, Vector4.zero); _matMono.SetVector(ID.God, Vector4.zero); // not in the shader's own list: reading it before it was ever set logs an error every frame
            ShaderPack.SetStereo(_matMono, false);
            if (ShaderPack.Post != null)
            {
                _matPre = new Material(ShaderPack.FinalBlitLens != null ? ShaderPack.FinalBlitLens : ShaderPack.FinalBlit) { name = "QuestShade_Prepass", hideFlags = HideFlags.HideAndDontSave };
                _matPre.SetVector(ID.God, Vector4.zero);
                _post = new Material(ShaderPack.Post) { name = "QuestShade_Post", hideFlags = HideFlags.HideAndDontSave };
            }
            return true;
        }

        private Material _matPre, _post;
        private float _bloomIntensity, _dofStrength, _dofMaxBlur, _dofBokeh, _flareFrom;
        private Vector4 _glowA; private Color _glowTint = Color.white; // the camera's glow, see QSGlowSteps.hlsl
        public bool CanPost => Active && _post != null && _cfg != null;
        public bool PhotoHQ;
        private Config _cfg;
        // Pass 8 is the motion blur blend. If the shader pack predates it, blitting with it draws nothing and the
        // preview/photos come out black, so only use it when the shader really has it.
        private bool MotionBlurOn => _cfg != null && _cfg.MotionBlur && _cfg.MotionBlurStrength > 0.01f && _post != null && _post.passCount > 8;
        public bool MotionBlurActive => MotionBlurOn;
        private bool HQReady => Active && _post != null && _cfg != null && (_bloomIntensity > 0f || _dofStrength > 0f || LensFx || MotionBlurOn);
        public bool WantsHQ => HQReady && _cfg.BloomDofCapture;
        public bool WantsPreviewHQ => HQReady && _cfg.BloomDofPreview;
        public bool WantsDepth => _dofStrength > 0f;

        private bool _liveDof, _liveGlow;
        private void ApplyHeadsetDepth() { if (Active && _liveDof && _data != null) HeadDepth.Want(); }

        // In the headset: glow, lens flare (both in HeadGlow.cs) and blurred far things.
        private void SetLive(Config cfg, Ini p)
        {
            _matMono.SetVector(ID.Live, Vector4.zero); if (_matPre != null) _matPre.SetVector(ID.Live, Vector4.zero);
            // Only the switch in the menu counts, not "Extra glow" (that one is for photos and videos). A preset without glow of its own gets the PC version's.
            float own = p.Enabled("Bloom") ? p.Float("Bloom", "Intensity", 0f) : 0f;
            float glow = cfg.HeadsetBloom && (cfg.HeadsetEffects || !Mod.BetaOn) ? Glow.Amount(own > 0f ? own : 0.6f) * cfg.HeadsetGlow : 0f;
            float flare = cfg.HeadsetFlare > 0.01f ? cfg.HeadsetFlare : 0f;
            HeadGlow.Set(glow, p.Float("Bloom", "Threshold", 0.85f), Mathf.Clamp01(p.Float("Bloom", "Scatter", 0.7f)), _glowTint, flare);
            _liveGlow = (glow > 0f || flare > 0f) && HeadGlow.Possible;
            _liveDof = cfg.HeadsetDof && _dofMaxBlur >= 0.5f; // the same here
            int eyeH = XRSettings.enabled && XRSettings.eyeTextureHeight > 0 ? XRSettings.eyeTextureHeight : (_cam != null ? _cam.pixelHeight : 1080);
            float blur = Mathf.Min(_dofMaxBlur * 0.4f, 8f) * eyeH / 1080f; // gentle: a wide blur right in front of your eyes is hard to look at
            _mat.SetVector(ID.Live, new Vector4(_liveGlow ? 1f : 0f, _liveDof ? 1f : 0f, blur, _dofBokeh));
            if (_liveGlow || _liveDof) Mod.Log.Msg($"In the headset: glow {(glow > 0f ? glow.ToString("0.###") : "off")}, lens flare {(flare > 0f ? flare.ToString("0.##") : "off")}, blurred far things {(_liveDof ? "on" : "off")}");
        }
        private readonly RenderTexture[] _down = new RenderTexture[8], _up = new RenderTexture[8];
        private RenderTexture _recDof, _recDof2;
        private readonly RenderTexture[] _recDown = new RenderTexture[8], _recUp = new RenderTexture[8];
        private int _recW, _recH;

        private static RenderTexture MakeRecRT(int w, int h, RenderTextureFormat fmt, string name)
        {
            var rt = new RenderTexture(w, h, 0, fmt, RenderTextureReadWrite.Linear) { name = name, useMipMap = false, hideFlags = HideFlags.HideAndDontSave };
            rt.Create();
            return rt;
        }
        private static void DropRT(ref RenderTexture rt) { if (rt == null) return; rt.Release(); UnityEngine.Object.Destroy(rt); rt = null; }
        public void EndRecording()
        {
            DropRT(ref _recDof); DropRT(ref _recDof2);
            for (int i = 0; i < _recDown.Length; i++) { DropRT(ref _recDown[i]); DropRT(ref _recUp[i]); }
            _recW = _recH = 0;
        }

        private int _postPlainMode; private bool _postPlainAsk = true, _postPlainFits, _postGrain; private Vector4 _postTone;
        private void SetPostPlain(bool grade2, Vector4 tone2)
        {
            if (_post == null) return;
            if (_postPlainAsk)
            {
                _postPlainAsk = false;
                bool No(int id) => _post.GetVector(id).x <= 0f;
                var gr = _post.GetVector(ID.Grain);
                _postPlainFits = No(ID.CA) && No(ID.Noise) && No(ID.Scan) && No(ID.Glitch) && No(ID.Curve) && _post.GetVector(ID.Distort).x == 0f
                    && _post.GetVector(ID.Posterize).x <= 1f && _post.GetVector(ID.Overlay).x <= 0.5f && _post.GetVector(ID.Hurt).x <= 0.001f
                    && _post.GetVector(ID.Vignette).w <= 0.5f && gr.w <= 0.001f;
                _postGrain = gr.x > 0f;
            }
            bool on = _postPlainFits && !NoPlain && _tonemap <= 0.5f && (_gradeKey == null || BlockReady());
            if (on && _block != null) _post.SetTexture(BlockId, _block);
            bool fx = _postTone.z > 0.001f || Mathf.Abs(_postTone.w) > 0.001f || _hurtNow.y > 0.001f || _postGrain
                || (grade2 && (tone2.z > 0.001f || Mathf.Abs(tone2.w) > 0.001f));
            int mode = !on ? 0 : fx ? 2 : 1;
            if (mode == _postPlainMode) return;
            _postPlainMode = mode;
            if (mode == 1) { _post.DisableKeyword(PlainFxKey); _post.EnableKeyword(PlainKey); }
            else if (mode == 2) { _post.DisableKeyword(PlainKey); _post.EnableKeyword(PlainFxKey); }
            else { _post.DisableKeyword(PlainKey); _post.DisableKeyword(PlainFxKey); }
        }

        private static readonly int SourceTexId = Shader.PropertyToID("_SourceTex");
        private Material _matGrade;

        private RenderTexture _mbPrev, _mbNext;
        private void ResetMotionBlur()
        {
            if (_mbPrev == null) return;
            if (_post != null) _post.SetTexture(ID.PrevTex, null);
            UnityEngine.Object.Destroy(_mbPrev);
            _mbPrev = null;
            if (_mbNext != null) { UnityEngine.Object.Destroy(_mbNext); _mbNext = null; }
        }

        public bool GradeAgain(RenderTexture src, RenderTexture dst)
        {
            if (!Active || src == null || dst == null) return false;
            try
            {
                // Fast 3D-LUT path via QSPost Pass 28: avoids CopyPropertiesFromMaterial + 15 SetVectors + 2D strip LUT every video frame.
                if (_post != null && _post.passCount > 28 && !NoPlain && _tonemap <= 0.5f && (_gradeKey == null || BlockReady()))
                {
                    if (_block != null) _post.SetTexture(BlockId, _block);
                    var t = _toneCam;
                    _post.SetVector(ID.Grade2, new Vector4(1f, t.x, t.z, t.w));
                    Graphics.Blit(src, dst, _post, 28);
                    return true;
                }
                if (_matMono == null) return false;
                _matGrade ??= new Material(_matMono) { name = "QuestShade_GradeAgain", hideFlags = HideFlags.HideAndDontSave };
                _matGrade.CopyPropertiesFromMaterial(_matMono);
                foreach (var id in GradeZeroIds)
                    _matGrade.SetVector(id, Vector4.zero);
                if (_stOn) _matGrade.SetVector(ID.Tone, _toneCam); // the studio's brightness and saturation are in the picture already
                _matGrade.SetFloat(ID.NoWorld, 1f);
                _variant.Remove(_matGrade.Pointer); SetVariant(_matGrade, 1); // the copy above brought the other material's size along
                _matGrade.SetVector(ID.Texel, new Vector4(1f / dst.width, 1f / dst.height, dst.width, dst.height));
                _matGrade.SetTexture(SourceTexId, src);
                Graphics.Blit(src, dst, _matGrade, 0); // 0: only the final picture. Without it every step of the shader is drawn, one over the other (4 ms per video frame)
                _matGrade.SetTexture(SourceTexId, null);
                return true;
            }
            catch (Exception e) { Mod.Log.Warning("Second grade pass failed: " + e.Message); return false; }
        }

        // quick: videos. Blurred parts are worked out at half the size, which costs a fraction and looks the same. Photos take their time.
        // grade2: fuse MatchPreview's second grade directly into Pass 4 (eliminating GradeAgain + duplicate DrawStamp when the VR screen is out of view).
        // back: put the blurred picture back into dst. Without it the result is Blurred, and nothing gets copied (null = nothing was blurred, dst is it).
        public RenderTexture Blurred { get; private set; }
        public void ProcessHQ(RenderTexture raw, RenderTexture dst, bool extras = true, bool light = false, bool motionBlur = false, bool quick = false, bool grade2 = false, bool back = true)
        {
            Blurred = null; if (raw == null || dst == null || _post == null) return;
            int w = raw.width, h = raw.height;
            if (quick && (w != _recW || h != _recH)) { EndRecording(); _recW = w; _recH = h; }
            RenderTexture src = raw, soft = null, dof = null, dof2 = null, flare = null, flare2 = null;
            var hdrFmt = HeadPass.HdrFormat;
            try
            {
                var tex = new Vector4(1f / dst.width, 1f / dst.height, dst.width, dst.height);
                _post.SetVector(ID.Texel, tex);
                bool ss = raw.width > dst.width + 1;
                // Photos and videos have no anti-aliasing of their own: the last pass smooths the edges (not for the camera's little screen).
                _post.SetVector(ID.SS, ss ? new Vector4(1, 0.25f / dst.width, 0.25f / dst.height, 0) : light ? Vector4.zero : new Vector4(0, 1f / w, 1f / h, 1));
                float glow = extras ? Glow.Amount(_bloomIntensity) : 0f; if (_stOn) glow *= 1f + 4f * St(Fx.Glow);
                bool lens = extras && LensFx, flares = lens && _flareVec.x > 0f;
                if (flares && !_calDone) Calibrate(raw);
                float from = Mathf.Max(_flareFrom, _calThr);
                _post.SetVector(ID.Bloom, new Vector4(glow > 0f ? 1f : 0f, from, from * 0.8f, 0f));
                _post.SetVector(ID.God, Vector4.zero);
                _post.SetVector(ID.Flare, lens ? _flareVec : Vector4.zero);
                _post.SetVector(ID.Dirt, lens ? new Vector4(_dirtAmt, 0, 0, 0) : Vector4.zero);
                if (lens && _dirtAmt > 0f) _post.SetTexture(ID.DirtTex, DirtTexture());
                _post.SetFloat(DofMixId, 0f);
                if (extras && _dofStrength > 0f && (quick || light) && _post.passCount > 16)
                {
                    float wide = _dofMaxBlur * h / 1080f * MotionScale; int hw = Math.Max(1, w / 2), hh = Math.Max(1, h / 2);
                    _post.SetVector(ID.DofPx, new Vector4(wide, _dofBokeh, light ? 12 : 22, 0));
                    RenderTexture d1, d2;
                    if (quick)
                    {
                        d1 = _recDof ??= MakeRecRT(hw, hh, RenderTextureFormat.ARGBHalf, "QuestShade_RecDof");
                        d2 = _recDof2 ??= MakeRecRT(hw, hh, hdrFmt, "QuestShade_RecDof2");
                    }
                    else
                    {
                        d1 = dof = RenderTexture.GetTemporary(hw, hh, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
                        d2 = dof2 = RenderTexture.GetTemporary(hw, hh, 0, hdrFmt, RenderTextureReadWrite.Linear);
                    }
                    d1.DiscardContents();
                    Graphics.Blit(raw, d1, _post, 16);
                    _post.SetVector(ID.DofPx, new Vector4(wide * 0.5f, _dofBokeh, 0, 0));
                    d2.DiscardContents();
                    Graphics.Blit(d1, d2, _post, 5);
                    _post.SetTexture(DofTexId, d2); _post.SetFloat(DofMixId, wide);
                    soft = d2;
                }
                else if (extras && _dofStrength > 0f)
                {
                    _post.SetVector(ID.DofPx, new Vector4(_dofMaxBlur * h / 1080f * MotionScale, _dofBokeh, light ? 20 : 0, 0));
                    dof = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
                    Graphics.Blit(raw, dof, _post, 0);
                    // The second pass smooths the first one out. The camera's screen used to skip it and came out grainy.
                    {
                        dof2 = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
                        Graphics.Blit(dof, dof2, _post, 5);
                        src = dof2;
                    }
                }
                if (glow > 0f) CameraGlow(soft != null ? soft : src, w, h, glow, quick, hdrFmt);
                if (flares)
                {
                    // The preset's own lens flare: what is bright, smaller and smaller, then thrown across the picture.
                    int fw = Math.Max(1, w / 2), fh = Math.Max(1, h / 2); var one = soft != null ? soft : src;
                    for (int i = 0; i < 3; i++, fw = Math.Max(1, fw / 2), fh = Math.Max(1, fh / 2))
                    {
                        var next = RenderTexture.GetTemporary(fw, fh, 0, hdrFmt, RenderTextureReadWrite.Linear);
                        Graphics.Blit(one, next, _post, i == 0 ? 1 : 2);
                        if (i > 0) RenderTexture.ReleaseTemporary(one);
                        one = next;
                    }
                    flare = RenderTexture.GetTemporary(one.width, one.height, 0, hdrFmt, RenderTextureReadWrite.Linear);
                    Graphics.Blit(one, flare, _post, 6);
                    RenderTexture.ReleaseTemporary(one);
                    flare2 = RenderTexture.GetTemporary(Math.Max(1, flare.width / 2), Math.Max(1, flare.height / 2), 0, hdrFmt, RenderTextureReadWrite.Linear);
                    Graphics.Blit(flare, flare2, _post, 2);
                    _post.SetTexture(ID.FlareTex, flare2);
                }
                var tone2 = _toneCam;
                _post.SetVector(ID.Grade2, grade2 ? new Vector4(1f, tone2.x, tone2.z, tone2.w) : Vector4.zero);
                SetPostPlain(grade2, tone2);
                Graphics.Blit(src, dst, _post, 4);
                // Motion blur blends with the previous frame, so it only makes sense on video. The preview and photos never use it
                // (feeding it the preview frame by frame could leave the preview black).
                if (motionBlur && MotionBlurOn)
                {
                    float blurW = Mathf.Clamp01(_cfg.MotionBlurStrength) * 0.85f;
                    if (_mbPrev == null || _mbPrev.width != dst.width || _mbPrev.height != dst.height)
                    {
                        if (_mbPrev != null) ResetMotionBlur();
                        _mbPrev = new RenderTexture(dst.width, dst.height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { name = "QuestShade_MotionBlur", hideFlags = HideFlags.HideAndDontSave };
                        _mbPrev.Create();
                        Graphics.Blit(dst, _mbPrev);
                    }
                    else
                    {
                        // The two pictures take turns: the new one is next frame's old one, so it isn't copied back a second time.
                        if (_mbNext == null)
                        {
                            _mbNext = new RenderTexture(dst.width, dst.height, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { name = "QuestShade_MotionBlur2", hideFlags = HideFlags.HideAndDontSave };
                            _mbNext.Create();
                        }
                        _post.SetTexture(ID.PrevTex, _mbPrev);
                        _post.SetFloat(ID.MotionBlur, blurW);
                        Graphics.Blit(dst, _mbNext, _post, 8);
                        if (back) Graphics.Blit(_mbNext, dst); else Blurred = _mbNext;
                        (_mbPrev, _mbNext) = (_mbNext, _mbPrev);
                    }
                }
            }
            catch (Exception e) { Mod.Log.Error("Bloom/DOF pass failed: " + e.Message); Graphics.Blit(raw, dst); }
            finally
            {
                if (dof != null) RenderTexture.ReleaseTemporary(dof);
                if (dof2 != null) RenderTexture.ReleaseTemporary(dof2);
                if (flare != null) RenderTexture.ReleaseTemporary(flare);
                if (flare2 != null) RenderTexture.ReleaseTemporary(flare2);
                for (int i = 0; i < _down.Length; i++)
                {
                    if (_down[i] != null) { RenderTexture.ReleaseTemporary(_down[i]); _down[i] = null; }
                    if (_up[i] != null) { RenderTexture.ReleaseTemporary(_up[i]); _up[i] = null; }
                }
            }
        }

        // The camera's glow: the same steps as in the headset, from the camera's own picture, which knows how bright a lamp really is.
        // from: the picture (the blurred one with half the size, if there is one). The result stays in up[0].
        private void CameraGlow(RenderTexture from, int w, int h, float amount, bool quick, RenderTextureFormat fmt)
        {
            int n = Glow.Sizes(w, h, out float spread), bw = Math.Max(1, (w + 2) / 4), bh = Math.Max(1, (h + 2) / 4);
            float much = amount * Glow.Even(n, _glowA.w);
            _post.SetVector(Glow.A, _glowA); _post.SetVector(Glow.B, new Vector4(_glowTint.r * much, _glowTint.g * much, _glowTint.b * much, 2f));
            var dn = quick ? _recDown : _down; var up = quick ? _recUp : _up;
            int firstPass = Mathf.Abs(_glowA.x - 2f) < 0.02f && _post.passCount > 27 ? 27 : 19;
            for (int i = 0; i < n; i++, bw = Math.Max(1, (bw + 1) / 2), bh = Math.Max(1, (bh + 1) / 2))
            {
                if (quick) dn[i] ??= MakeRecRT(bw, bh, fmt, "QuestShade_RecGlowD" + i);
                else dn[i] = RenderTexture.GetTemporary(bw, bh, 0, fmt, RenderTextureReadWrite.Linear);
                dn[i].DiscardContents();
                _post.SetVector(Glow.T, i == 0 ? new Vector4(1f / w, 1f / h, 0f, 0f) : new Vector4(1f / dn[i - 1].width, 1f / dn[i - 1].height, 0f, 0f));
                Graphics.Blit(i == 0 ? from : dn[i - 1], dn[i], _post, i == 0 ? firstPass : 20);
            }
            var low = dn[n - 1];
            for (int i = n - 2; i >= 0; i--)
            {
                if (quick) up[i] ??= MakeRecRT(dn[i].width, dn[i].height, fmt, "QuestShade_RecGlowU" + i);
                else up[i] = RenderTexture.GetTemporary(dn[i].width, dn[i].height, 0, fmt, RenderTextureReadWrite.Linear);
                up[i].DiscardContents();
                _post.SetTexture(ID.BloomLow, low); _post.SetVector(Glow.T, new Vector4(0f, 0f, spread / low.width, spread / low.height));
                Graphics.Blit(dn[i], up[i], _post, i == 0 ? 21 : 3);
                low = up[i];
            }
            _post.SetTexture(ID.BloomTex, low);
        }

        // Convert a pixel box [x0..x1, y0..y1] in upright `size` space (snapped to integer pixels + 4 px pad) to UV rect for VertRect.
        private static Vector4 BoxToUv(int dstW, int dstH, bool sideways, float x0, float y0, float x1, float y1)
        {
            float sw = sideways ? dstH : dstW, sh = sideways ? dstW : dstH;
            x0 = Mathf.Clamp(Mathf.Floor(x0 - 4f), 0f, sw); y0 = Mathf.Clamp(Mathf.Floor(y0 - 4f), 0f, sh);
            x1 = Mathf.Clamp(Mathf.Ceil(x1 + 4f), 0f, sw); y1 = Mathf.Clamp(Mathf.Ceil(y1 + 4f), 0f, sh);
            return sideways
                ? new Vector4(y0 / dstW, 1f - x1 / dstH, y1 / dstW, 1f - x0 / dstH)
                : new Vector4(x0 / dstW, y0 / dstH, x1 / dstW, y1 / dstH);
        }

        // The timestamp, on top of the finished picture (see pass 9 of QSPost).
        public bool CanStamp => _post != null && _post.passCount > 9;
        public void DrawStamp(RenderTexture dst, Texture2D letters, Matrix4x4 a, Matrix4x4 b, Matrix4x4 c, bool sideways)
        {
            if (!CanStamp || dst == null || letters == null) return;
            float h = Mathf.Min(dst.width, dst.height) * (sideways ? 0.05f : 0.046f), w = h * 0.58f;
            float sw = sideways ? dst.height : dst.width, sh = sideways ? dst.width : dst.height;
            _post.SetMatrix(StA, a); _post.SetMatrix(StB, b); _post.SetMatrix(StC, c);
            _post.SetVector(StSize, new Vector4(dst.width, dst.height, sideways ? 1f : 0f, h));
            _post.SetVector(RectId, BoxToUv(dst.width, dst.height, sideways, sw - h * 0.9f - 24f * w, sh - h * 0.9f - 2f * h, sw - h * 0.9f, sh - h * 0.9f));
            Graphics.Blit(letters, dst, _post, 9);
        }
        public bool CanHud => _post != null && _post.passCount > 12;
        public void HudArt(Texture art, RenderTexture to) => Graphics.Blit(art, to, _post, 10);
        public void HudText(Texture letters, RenderTexture to, Matrix4x4 a, Matrix4x4 b, Matrix4x4 c, Vector4 line, Vector4 font, Vector4 col)
        {
            _post.SetMatrix(HdA, a); _post.SetMatrix(HdB, b); _post.SetMatrix(HdC, c); _post.SetVector(HdLine, line); _post.SetVector(HdFont, font); _post.SetVector(HdCol, col);
            Graphics.Blit(letters, to, _post, 11);
        }
        public void HudDraw(RenderTexture hud, RenderTexture dst, bool sideways, Vector4 place, Vector4 dot, Vector4 edge)
        {
            if (!CanHud) return;
            float sw = sideways ? dst.height : dst.width, sh = sideways ? dst.width : dst.height;
            float bw = place.x * place.z, bh = place.y * place.z;
            float x0 = place.w > 0.5f ? sw - edge.x - bw : edge.x;
            float y0 = sh - edge.y - bh;
            _post.SetVector(StSize, new Vector4(dst.width, dst.height, sideways ? 1f : 0f, 0f)); _post.SetVector(HdPlace, place); _post.SetVector(HdDot, dot); _post.SetVector(HdEdge, edge);
            _post.SetVector(RectId, BoxToUv(dst.width, dst.height, sideways, x0, y0, x0 + bw, y0 + bh));
            Graphics.Blit(hud, dst, _post, 12);
        }
        private static readonly int HdA = Shader.PropertyToID("_QS_HdA"), HdB = Shader.PropertyToID("_QS_HdB"), HdC = Shader.PropertyToID("_QS_HdC"), HdLine = Shader.PropertyToID("_QS_HdLine"), HdFont = Shader.PropertyToID("_QS_HdFont"),
            HdCol = Shader.PropertyToID("_QS_HdCol"), HdPlace = Shader.PropertyToID("_QS_HdPlace"), HdDot = Shader.PropertyToID("_QS_HdDot"), HdEdge = Shader.PropertyToID("_QS_HdEdge"), RectId = Shader.PropertyToID("_QS_Rect");
        private static readonly int StA = Shader.PropertyToID("_QS_StA"), StB = Shader.PropertyToID("_QS_StB"), StC = Shader.PropertyToID("_QS_StC"), StSize = Shader.PropertyToID("_QS_StSize");

        private Vector4 _dofV; private bool _autoFocus; private float _headFocus = -1f, _headFocusTo, _headFocusIn;
        public bool AutoFocus => _autoFocus && _dofStrength > 0f;
        private RenderTexture _calRT;
        private AsyncGPUReadbackRequest _calReq;
        private bool _calPending, _calDone;
        private float _calThr;
        private readonly byte[] _calBytes = new byte[64 * 36 * 4];

        public void ResetCalibration() { _calDone = _calPending = false; _calThr = 0f; }

        // The lens flare of a preset is for what is brighter than most of the level: a lamp in a dark room, but not the whole sky outside.
        // How bright that is gets read from the camera's first picture in every level.
        private void Calibrate(RenderTexture raw)
        {
            if (_calDone || _calPending || raw == null) return;
            try
            {
                if (_calRT == null)
                {
                    _calRT = new RenderTexture(64, 36, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear) { name = "QuestShade_Calib", hideFlags = HideFlags.HideAndDontSave };
                    _calRT.Create();
                }
                Graphics.Blit(raw, _calRT);
                _calReq = AsyncGPUReadback.Request(_calRT, 0, (Il2CppSystem.Action<AsyncGPUReadbackRequest>)null);
                _calPending = true;
            }
            catch (Exception e) { _calDone = true; Mod.Log.Warning("Camera lens flare: brightness of the level unknown (" + e.Message + ")"); }
        }

        private void CalibrationTick()
        {
            if (!_calPending || !_calReq.done) return;
            _calPending = false;
            if (_calReq.hasError) return;
            try
            {
                Marshal.Copy(_calReq.GetDataRaw(0), _calBytes, 0, _calBytes.Length);
                int n = _calBytes.Length / 4; var lum = new float[n]; double sum = 0;
                for (int i = 0; i < n; i++)
                {
                    float l = (0.2126f * _calBytes[i * 4] + 0.7152f * _calBytes[i * 4 + 1] + 0.0722f * _calBytes[i * 4 + 2]) / 255f;
                    lum[i] = l; sum += l;
                }
                Array.Sort(lum);
                float mean = (float)(sum / n), p90 = lum[(int)(n * 0.9f)], p95 = lum[(int)(n * 0.95f)];
                if (mean < 0.02f && p90 < 0.05f) return;
                float bright = Mathf.InverseLerp(0.3f, 0.7f, mean);
                _calThr = Mathf.Clamp(Mathf.Lerp(p90 * 0.85f, p95 * 0.97f, bright), 0f, Mathf.Lerp(0.85f, 0.95f, bright));
                _calDone = true;
                Mod.Log.Msg($"Camera lens flare: this level's brightness is {mean:0.00} (top 10% {p90:0.00}), so it starts at {Mathf.Max(_flareFrom, _calThr):0.00}");
            }
            catch (Exception e) { _calDone = true; Mod.Log.Warning("Camera lens flare: " + e.Message); }
        }

        private static readonly int DofTexId = Shader.PropertyToID("_QS_DofTex"), DofMixId = Shader.PropertyToID("_QS_DofMix");
        public float MotionScale = 1f;

        public void SetCaptureFocus(float metres)
        {
            if (!AutoFocus || _matPre == null) return;
            var v = _dofV; v.y = metres; _matPre.SetVector(ID.Dof, v);
        }

        public void TickHeadsetFocus(float dt)
        {
            if (!_liveDof || _cam == null || _mat == null) return;
            if (_autoFocus)
            {
                _headFocusIn -= dt;
                if (_headFocusIn <= 0f || _headFocus <= 0f)
                {
                    _headFocusIn = 0.1f;
                    // Never closer than this: looking at your hands or a menu must not turn the whole room to mush.
                    _headFocusTo = Mathf.Max(1.5f, Focus.Raycast(_cam.transform.position, _cam.transform.forward, -1, null, _headFocus));
                }
                _headFocus = Focus.Smooth(_headFocus, _headFocusTo, dt);
            }
            var v = _dofV; if (_autoFocus) v.y = _headFocus;
            v.x = Perf.Level >= 1 ? 0f : v.x > 0f ? Mathf.Min(v.x, 1f) : 1f;
            _mat.SetVector(ID.Dof, v);
        }

        private void RebuildHQ(Ini p)
        {
            if (_post == null) { _bloomIntensity = _dofStrength = 0f; return; }
            _bloomIntensity = p.Enabled("Bloom") ? Mathf.Max(0f, p.Float("Bloom", "Intensity", 0f)) * (_cfg != null ? _cfg.BloomStrength : 1f) : 0f;
            float thr = Mathf.Clamp(p.Float("Bloom", "Threshold", 0.85f), 0f, 4f);
            _glowA = new Vector4(Glow.Power(thr), 0f, 12f, Glow.Weight(Mathf.Clamp01(p.Float("Bloom", "Scatter", 0.7f))));
            _glowTint = p.Color("Bloom", "Tint", Color.white); _flareFrom = thr * 0.5f;
            _post.SetVector(ID.Bloom, Vector4.zero);
            _post.SetTexture(ID.BloomTex, Texture2D.blackTexture);

            float fl = p.Enabled("LensFlare") ? Mathf.Clamp(p.Float("LensFlare", "Intensity", 0f), 0f, 3f) : 0f;
            _flareVec = new Vector4(fl * 0.18f, Mathf.Clamp(p.Float("LensFlare", "Spacing", 0.35f), 0.05f, 1f),
                                    Mathf.Clamp(p.Float("LensFlare", "Halo", 0.5f), 0f, 2f), Mathf.Clamp(p.Float("LensFlare", "Fringe", 0.5f), 0f, 2f));
            _dirtAmt = p.Enabled("LensDirt") ? Mathf.Clamp(p.Float("LensDirt", "Intensity", 0f), 0f, 3f) : 0f;
            _post.SetTexture(ID.FlareTex, Texture2D.blackTexture);
            float gr = p.Enabled("GodRays") ? Mathf.Clamp(p.Float("GodRays", "Intensity", 0f), 0f, 3f) : 0f;
            _godVec = new Vector4(gr, Mathf.Clamp(p.Float("GodRays", "Length", 0.6f), 0.1f, 1f), Mathf.Clamp(p.Float("GodRays", "Threshold", 0.7f), 0f, 1.5f), 0);
            _post.SetTexture(ID.GodTex, Texture2D.blackTexture);

            _dofStrength = p.Enabled("DepthOfField") ? Mathf.Max(0f, p.Float("DepthOfField", "Strength", 1f)) : 0f;
            _dofMaxBlur = Mathf.Clamp(p.Float("DepthOfField", "MaxBlur", 20f) * (_cfg != null ? _cfg.BlurStrength : 1f), 0f, 48f);
            if (_dofMaxBlur < 0.5f) _dofStrength = 0f;
            _dofBokeh = Mathf.Clamp(p.Float("DepthOfField", "BokehIntensity", 0.3f), 0f, 2f);
            float focus = p.Float("DepthOfField", "FocusDistance", 0f);
            var afc = p.Vec2("DepthOfField", "AutofocusCenter", new Vector2(0.5f, 0.5f));

            _matPre.CopyPropertiesFromMaterial(_matMono);
            ShaderPack.SetStereo(_matPre, false);
            _matPre.EnableKeyword("QS_PREPASS");
            var dofV = new Vector4(_dofStrength, focus, p.Float("DepthOfField", "FarCurve", 1.5f), p.Float("DepthOfField", "NearCurve", 6f));
            var afV = new Vector4(afc.x, afc.y, Mathf.Clamp01(p.Float("DepthOfField", "AutofocusRadius", 0.6f)), Mathf.Clamp01(p.Float("DepthOfField", "NearStrength", 0.25f)));
            _matPre.SetVector(ID.Dof, dofV); _matPre.SetVector(ID.DofAF, afV);
            _dofV = dofV; _autoFocus = focus <= 0f; _headFocus = -1f;
            _mat.SetVector(ID.Dof, dofV); _mat.SetVector(ID.DofAF, afV);

            foreach (var id in ID.Stack) _post.SetVector(id, _mat.GetVector(id));
            _postTone = _mat.GetVector(ID.Tone);
            _postPlainAsk = true;
            _hurtApplied = -1f; _deathApplied = -1f; _headHurtApplied = -1f; _headDeathApplied = -1f; _fisheyeApplied = -1f;
            if (_lut != null) _post.SetTexture(ID.Lut, _lut);
            if (_block != null && _blockKey == _gradeKey) _post.SetTexture(BlockId, _block);
            if (_bloomIntensity > 0f || _dofStrength > 0f || LensFx || MotionBlurOn)
                Mod.Log.Msg($"Photo/video extras: bloom {_bloomIntensity:0.##}, depth of field {_dofStrength:0.##} (focus {(focus > 0 ? focus.ToString("0.0") + " m" : "auto")}), lens flare {_flareVec.x:0.##}, lens dirt {_dirtAmt:0.##}, motion blur {(MotionBlurOn ? _cfg.MotionBlurStrength.ToString("0.##") : "off")}");
        }
        public void EnsureCamera(Config cfg)
        {
            var main = Camera.main;
            if (main == null) return;
            if (main != _cam)
            {
                Unhook();
                _cam = main;
                _data = main.GetComponent<UniversalAdditionalCameraData>();
                Mod.Log.Msg($"Bound to camera '{main.name}'");
            }
            RegisterCameraEvent(); // QS Extras (hiding your body) needs it even with effects off
            if (_data == null) return;

            bool want = cfg.Enabled && !Bans.All && (_hasAnything || _stOn) && EnsureShader();
            if (want) Hook(cfg); else Unhook();
            Active = want && _hooked;
            ApplyHeadsetDepth();
        }

        private void RegisterCameraEvent()
        {
            if (_cbRegistered) return;
            _cbRegistered = true;
            RenderPipelineManager.add_beginCameraRendering(
                DelegateSupport.ConvertDelegate<Il2CppSystem.Action<ScriptableRenderContext, Camera>>(
                    new Action<ScriptableRenderContext, Camera>(OnBeginCamera)));
            RenderPipelineManager.add_endCameraRendering(
                DelegateSupport.ConvertDelegate<Il2CppSystem.Action<ScriptableRenderContext, Camera>>(
                    new Action<ScriptableRenderContext, Camera>((ctx, cam) => { HeadFix.Back(); LensDetail.Back(); Frames.CameraEnd(); try { WideFov.End(cam); } catch { } })));
        }

        private void Hook(Config cfg)
        {
            UniversalRenderer r = null;
            try { r = _data.scriptableRenderer?.TryCast<UniversalRenderer>(); } catch { }
            if (r == null) { Status = "no URP renderer on camera"; return; }

            if (_renderer != null && _renderer.Pointer != r.Pointer) Unhook();
            var fbp = r.m_FinalBlitPass;
            if (fbp == null) { Status = "renderer has no final blit"; return; }

            if (!_hooked)
            {
                _renderer = r;
                _origBlit = fbp.m_BlitMaterial;
                _origMode = r.m_IntermediateTextureMode;
                _hooked = true;
                Mod.Log.Msg($"Hooked final blit (intermediate texture was {_origMode}, shader was {(_origBlit != null ? _origBlit.shader.name : "null")})");
            }
            Status = "active";
        }

        // The final pass comes in a few sizes (see the shader). The whole thing is far too heavy to run when nothing needs it: Quest GPUs
        // slow down for code that is only there, not just for code that runs. So each camera gets the smallest one that does the job.
        private static readonly string[] Variants = { null, "QS_LITE", "QS_LITE_SHADOW", "QS_LITE_CLOUD", "QS_LITE_SOFTC", "QS_LITE_SOFT" };
        private readonly System.Collections.Generic.Dictionary<IntPtr, int> _variant = new System.Collections.Generic.Dictionary<IntPtr, int>();
        private int _headVariant = -1;
        private bool SetVariant(Material m, int v)
        {
            if (_variant.TryGetValue(m.Pointer, out int was) && was == v) return false;
            for (int i = 1; i < Variants.Length; i++) if (i != v) m.DisableKeyword(Variants[i]);
            if (v > 0) m.EnableKeyword(Variants[v]);
            _variant[m.Pointer] = v;
            return true;
        }
        private void PickVariant(Material m, bool head)
        {
            if (m == null) return;
            bool shadow = ShadowMap.Drawing;
            var live = m.GetVector(ID.Live);
            bool full = WorldFx.Heavy || live.y > 0f || m.GetVector(ID.Overlay).x > 0f || m.GetVector(ID.LiveDirt).x > 0f || m.GetVector(ID.God).x > 0f;
            bool blur = head && WorldFx.Moving;
            if (blur && (WorldFx.Sky || !HeadPass.CanBlur || _cfg.HeadsetZoom > 1.01f)) full = true; // (no small program for these together)
            int v = full ? 0 : shadow && ShadowMap.SoftOn ? (WorldFx.Sky ? 4 : 5) : WorldFx.Sky ? 3 : shadow ? 2 : 1;
            if (head) { HeadPass.Blur = blur && !full; HeadPass.Shadows = v >= 2; HeadPass.Sky = v == 3 || v == 4; SetPlain(v > 0 && m == _mat && ShaderPack.HeadsetActive); }
            if (SetVariant(m, v) && head && v != _headVariant) { _headVariant = v; Mod.Log.Msg("Headset pass: " + (v == 0 ? "everything (an extra effect is on)" : v == 1 ? "colours only" : v == 2 ? "colours + shadows" : v == 3 ? "colours + shadows + clouds" : v == 4 ? "colours + soft shadows + clouds" : "colours + soft shadows")); }
        }

        // Your own view while nothing bends it, splits its colours or breaks it up, which is most of the time: a short version of all the colours
        // (QSStack in QSEffects.hlsl, looks the same). Mode 1 (QS_PLAIN) omits lift/vivid/hurt/grain and gl_FragCoord when all four are off;
        // Mode 2 (QS_PLAIN_FX) enables them whenever any of those four is active.
        private const string PlainKey = "QS_PLAIN", PlainFxKey = "QS_PLAIN_FX"; public static bool NoPlain; // NoPlain: for tests
        private int _plainMode; private bool _plainSaid, _plainFits, _plainGrain, _plainAsk = true, _blockBad; private Texture3D _block; private string _blockKey, _blockMaking; private System.Threading.Tasks.Task<byte[]> _blockTask;
        private void SetPlain(bool may)
        {
            if (_plainAsk)
            {
                _plainAsk = false;
                bool No(int id) => _mat.GetVector(id).x <= 0f;
                var gr = _mat.GetVector(ID.Grain);
                _plainFits = No(ID.CA) && No(ID.Noise) && No(ID.Scan) && No(ID.Glitch) && No(ID.Curve) && _mat.GetVector(ID.Distort).x == 0f
                    && _mat.GetVector(ID.Posterize).x <= 1f && _mat.GetVector(ID.Vignette).w <= 0.5f && gr.w <= 0.001f;
                _plainGrain = gr.x > 0f;
            }
            bool on = may && _plainFits && !NoPlain && (_plainHeadset || _tonemap <= 0.5f) && !(_cfg != null && _cfg.HeadsetZoom > 1.01f) && (_plainHeadset || _gradeKey == null || BlockReady());
            bool fx = (!_plainHeadset && _appliedLift > 0.001f) || Mathf.Abs(_slowSat) > 0.001f || _headHurtApplied > 0.001f || _headDeathApplied > 0.001f || _plainGrain;
            int mode = !on ? 0 : fx ? 2 : 1;
            if (mode == _plainMode) return;
            if (!_plainSaid && mode > 0) { _plainSaid = true; Mod.Log.Msg("Headset colours: the short version"); }
            _plainMode = mode;
            if (mode == 1) { _mat.DisableKeyword(PlainFxKey); _mat.EnableKeyword(PlainKey); }
            else if (mode == 2) { _mat.DisableKeyword(PlainKey); _mat.EnableKeyword(PlainFxKey); }
            else { _mat.DisableKeyword(PlainKey); _mat.DisableKeyword(PlainFxKey); }
        }
        private bool BlockReady()
        {
            if (_blockKey == _gradeKey && _block != null) return true;
            if (_blockBad) return false;
            try
            {
                if (_blockTask == null)
                {
                    var calc = new Grade.Calc(_cfg.Preset); _blockMaking = _gradeKey;
                    _blockTask = System.Threading.Tasks.Task.Run(() => Grade.Block(calc));
                }
                if (!_blockTask.IsCompleted) return false;
                var bytes = _blockTask.Result; _blockTask = null; if (_blockMaking != _gradeKey) return false; // (the colours were changed in the meantime)
                _block = Grade.Fill(bytes, _block); _mat.SetTexture(BlockId, _block); if (_post != null) _post.SetTexture(BlockId, _block); _blockKey = _gradeKey;
                return true;
            }
            catch (Exception e) { _blockBad = true; _blockTask = null; Mod.Log.Warning("Colours: staying with the table as a strip (" + (e.InnerException ?? e).Message + ")"); return false; }
        }
        private static readonly int BlockId = Shader.PropertyToID("_QS_Lut3");

        public static Action<bool> LensHide;

        private void BeginV2(Camera cam)
        {
            if (cam == null) return;
            bool head = _cam != null && cam.Pointer == _cam.Pointer, lens = !head && PhotoCamera != null && cam.Pointer == PhotoCamera.Pointer;
            if (head) Held?.BeforeHead(cam);
            ExtrasLink.Camera(head); Panels.BeginCamera(head);
            if ((WorldFx.Active && (head || lens)) || (head && _liveDof)) ShadowMap.Matrices(cam, lens, _cfg);
            WorldFx.BeginCamera(cam, head, lens, _mat);
        }

        private void OnBeginCamera(ScriptableRenderContext ctx, Camera cam)
        {
            char was = StartGuard.In('C'); // can happen in the middle of our own update
            try { Frames.CameraStart(cam != null && _cam != null && cam.Pointer == _cam.Pointer, cam != null && PhotoCamera != null && cam.Pointer == PhotoCamera.Pointer); } catch { }
            try { BeginCamera(cam); } finally { StartGuard.In(was); }
        }

        private Camera _photoDataCam; private UniversalAdditionalCameraData _photoData;
        private UniversalAdditionalCameraData PhotoData(Camera cam)
        {
            if (cam == null) return null;
            if (_photoData == null || _photoDataCam != cam) { _photoDataCam = cam; _photoData = cam.GetComponent<UniversalAdditionalCameraData>(); }
            return _photoData;
        }

        private void BeginCamera(Camera cam)
        {
            HeadFix.Back(); LensDetail.Back();
            if (cam != null && PhotoCamera != null && cam.Pointer == PhotoCamera.Pointer) { LensDetail.Begin(cam); HeadFix.LensBegin(); SceneData.Frame(cam); }
            try { ShadowMap.BeginCamera(cam); } catch { }
            try { BeginV2(cam); } catch { }
            try
            {
                if (cam != null && LensHide != null)
                {
                    if (PhotoCamera != null && cam.Pointer == PhotoCamera.Pointer) LensHide(true);
                    else if (_cam != null && cam.Pointer == _cam.Pointer) LensHide(false);
                }
                if (!_hooked || _renderer == null || cam == null) return;
                var fbp = _renderer.m_FinalBlitPass;
                if (fbp == null) return;
                bool head = _cam != null && cam.Pointer == _cam.Pointer;
                bool photo = !head && PhotoCamera != null && cam.Pointer == PhotoCamera.Pointer;
                bool stereo = head && ShaderPack.HeadsetActive;
                if (stereo && !_stereoReady)
                {
                    ShaderPack.SetStereo(_mat, true, procedural: true);
                    _stereoReady = true;
                    Mod.Log.Msg($"XR stereo: {XRSettings.stereoRenderingMode}, multiview={SystemInfo.supportsMultiview}");
                }
                if (head && !_headLogged)
                {
                    _headLogged = true;
                    Mod.Log.Msg($"Headset camera path: {(stereo ? "VR stereo" : "flat")} (xr={XRSettings.enabled}, device={XRSettings.isDeviceActive}, eye={XRSettings.eyeTextureWidth}x{XRSettings.eyeTextureHeight}, cam.stereo={cam.stereoEnabled})");
                }
                if (photo) CamDiag.Step(PhotoHQ ? "lens render (bloom/dof prepass)" : "lens render");
                var pass = stereo ? _mat : head ? _matMono : photo ? (PhotoHQ && _matPre != null ? _matPre : _matMono) : null;
                PickVariant(pass, head);
                if (head) HeadGlow.Frame(stereo && _liveGlow);
                if (stereo && Live.On) Live.Frame(cam);
                if (head) { if (stereo && HeadPass.Begin(_renderer, cam, pass, HeadDepth.Wanted)) HeadDepth.NotNeeded(); else HeadDepth.Begin(_cfg, _renderer, _data); }
                else if (photo) HeadDepth.BeginLens(_cfg, _renderer, PhotoData(cam), (PhotoHQ && WantsDepth) || HeadDepth.LensWanted);
                if (pass != null && !IsQuest) KeepLastStep();
                fbp.m_BlitMaterial = pass != null ? pass : _origBlit;
                if (photo && cam.targetTexture != null)
                {
                    var rt = cam.targetTexture;
                    _matMono.SetVector(ID.Texel, new Vector4(1f / rt.width, 1f / rt.height, rt.width, rt.height));
                }
                _renderer.m_IntermediateTextureMode = (head || photo) ? IntermediateTextureMode.Always : _origMode;
                SetVrs(!photo);
            }
            catch { }
        }

        // PC: the game finishes its own picture first (its glow, its colours), QuestShade's look goes on top of that. With nothing left to do after
        // those, the engine would put its picture on the screen itself and skip the last step, which is the one QuestShade draws with: this empty
        // step keeps that one in. (Until 2.8.1 the game's own were switched off here instead.)
        private UnityEngine.Experimental.Rendering.Universal.RenderObjectsPass _after;
        private void KeepLastStep()
        {
            if (_after == null)
            {
                _after = new UnityEngine.Experimental.Rendering.Universal.RenderObjectsPass("QuestShade after the game's glow", RenderPassEvent.AfterRenderingPostProcessing, null, UnityEngine.Experimental.Rendering.Universal.RenderQueueType.Transparent, 0, new UnityEngine.Experimental.Rendering.Universal.RenderObjects.CustomCameraSettings());
                _after.ConfigureTarget(new RenderTargetIdentifier(0));
            }
            _renderer.EnqueuePass(_after);
        }

        private System.Collections.Generic.List<(ScriptableRendererFeature f, bool on)> _vrs;
        private bool _vrsOff;
        private void SetVrs(bool on)
        {
            if (_renderer == null) return;
            if (_vrs == null)
            {
                _vrs = new System.Collections.Generic.List<(ScriptableRendererFeature, bool)>();
                try
                {
                    var list = _renderer.rendererFeatures;
                    for (int i = 0; list != null && i < list.Count; i++)
                    {
                        var ft = list[i];
                        if (ft == null) continue;
                        string n = ""; try { n = ft.GetIl2CppType().Name; } catch { }
                        if (n.IndexOf("VRS", StringComparison.OrdinalIgnoreCase) >= 0) _vrs.Add((ft, ft.isActive));
                    }
                    Mod.Log.Msg($"Camera: found {_vrs.Count} VRS render feature(s), off for the in-game camera");
                }
                catch (Exception e) { Mod.Log.Warning("Camera: VRS feature lookup failed: " + e.Message); }
            }
            bool off = !on;
            if (off == _vrsOff) return;
            _vrsOff = off;
            foreach (var (ft, orig) in _vrs) { try { if (ft != null) ft.SetActive(off ? false : orig); } catch { } }
        }

        private void Unhook()
        {
            if (_vrsOff) SetVrs(true);
            _vrs = null;
            if (_hooked)
            {
                try
                {
                    if (_renderer != null)
                    {
                        var fbp = _renderer.m_FinalBlitPass;
                        if (fbp != null && _origBlit != null) fbp.m_BlitMaterial = _origBlit;
                        _renderer.m_IntermediateTextureMode = _origMode;
                    }
                }
                catch {  }
                Mod.Log.Msg("Final blit restored to the game's original");
            }
            HeadDepth.Unhooked(); HeadGlow.Off(); EndRecording();
            _hooked = false; _renderer = null; _origBlit = null;
            Active = false;
        }

        public void Tick(Config cfg)
        {
            // Applying everything takes a moment, so holding a menu button down only does it a few times a second, not on every click.
            if (_dirty && Time.unscaledTime - _rebuiltAt > 0.35f)
            {
                _dirty = false; _rebuiltAt = Time.unscaledTime;
                try { Rebuild(cfg); }
                catch (Exception e) { Mod.Log.Error("Failed to apply preset: " + e); }
                EnsureCamera(cfg);
            }
            CalibrationTick();
            if (!Active || _mat == null) return;
            ApplyHeadsetDepth();
            TickEyeAdaptation(cfg);
            TickGodRays(cfg);

            _frame++;
            var tv = new Vector4(Time.unscaledTime % 1000f, _frame % 4096, 0, 0);
            _mat.SetVector(ID.Time, tv); _matMono.SetVector(ID.Time, tv);
            if (_post != null && (_hasHQ || _stOn)) _post.SetVector(ID.Time, tv);
            if ((_frame & 31) == 0) SetTexel();
        }

        private Transform Sun()
        {
            int scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().handle;
            if (scene == _sunScene && (_sunT != null || Time.unscaledTime < _sunLookAt)) return _sunT;
            _sunScene = scene; _sunLookAt = Time.unscaledTime + 10f; _sunT = null;
            try
            {
                var s = RenderSettings.sun;
                if (s != null) _sunT = s.transform;
                else foreach (var l in UnityEngine.Object.FindObjectsOfType<Light>()) if (l != null && l.type == LightType.Directional) { _sunT = l.transform; break; }
            }
            catch { }
            return _sunT;
        }

        private bool SunOnScreen(Camera cam, out Vector4 uv)
        {
            uv = Vector4.zero;
            var sun = Sun();
            if (cam == null || sun == null) return false;
            var p = cam.WorldToViewportPoint(cam.transform.position - sun.forward * 1000f);
            if (p.z <= 0f) return false;
            uv = new Vector4(p.x, p.y, SunFade(p.x, p.y), 0);
            return uv.z > 0f;
        }
        private static float SunFade(float x, float y) => Mathf.Clamp01(1f - (Mathf.Max(Mathf.Abs(x - 0.5f), Mathf.Abs(y - 0.5f)) - 0.6f) / 0.5f);

        private void TickGodRays(Config cfg)
        {
            bool want = false;
            if (!want) { if (_godOn) { _mat.SetVector(ID.God, Vector4.zero); _godOn = false; } return; }
            var sun = Sun();
            if (sun == null) { if (_godOn) { _mat.SetVector(ID.God, Vector4.zero); _godOn = false; } return; }
            Vector3 toSun = -sun.forward;
            Vector4 l = Vector4.zero, r = Vector4.zero;
            if (XRSettings.enabled && _cam.stereoEnabled)
            {
                l = EyeSun(Camera.StereoscopicEye.Left, toSun);
                r = EyeSun(Camera.StereoscopicEye.Right, toSun);
            }
            else
            {
                var p = _cam.WorldToViewportPoint(_cam.transform.position + toSun * 1000f);
                if (p.z > 0f) l = new Vector4(p.x, p.y, SunFade(p.x, p.y), 0);
                r = l;
            }
            _mat.SetVector(ID.SunL, l); _mat.SetVector(ID.SunR, r);
            _mat.SetVector(ID.God, new Vector4(_godVec.x * 0.7f, _godVec.y, _godVec.z, 0));
            _godOn = true;
        }
        private bool _godOn;
        private Vector4 EyeSun(Camera.StereoscopicEye eye, Vector3 toSun)
        {
            var v = _cam.GetStereoViewMatrix(eye);
            var pr = WideFov.Eye(_cam, eye);
            var dir = v.MultiplyVector(toSun);
            var clip = pr * new Vector4(dir.x, dir.y, dir.z, 0f);
            if (clip.w <= 1e-4f) return Vector4.zero;
            float x = clip.x / clip.w * 0.5f + 0.5f, y = clip.y / clip.w * 0.5f + 0.5f;
            return new Vector4(x, y, SunFade(x, y), 0);
        }

        private float _fisheyeApplied = -1f;
        private Vector4 _presetDistort;
        // How the camera's picture is bent, for the 3D data: fisheye strength, its zoom, old TV curve.
        public Vector4 LensBend()
        {
            if (!Active || _matMono == null) return Vector4.zero;
            var d = _matMono.GetVector(ID.Distort); return new Vector4(d.x, d.y, _matMono.GetVector(ID.Curve).x, 0);
        }
        public void SetFisheye(float f)
        {
            if (_matMono == null || Mathf.Abs(f - _fisheyeApplied) < 0.005f) return;
            _fisheyeApplied = f;
            _lensDistort = f > 0.001f ? new Vector4(f * 0.6f, 1f - f * 0.18f, 0, 0) : _presetDistort;
            SendDistort();
        }
        private float _hurtApplied = -1f, _deathApplied = -1f;
        // Photos / videos: x = hurt (blur + red), y = death fade.
        public void SetHurt(float k, float death = 0f)
        {
            if (_matMono == null || (Mathf.Abs(k - _hurtApplied) < 0.005f && Mathf.Abs(death - _deathApplied) < 0.005f)) return;
            _hurtApplied = k; _deathApplied = death;
            _hurtNow = new Vector4(k, death, 0, 0);
            SendHurt();
        }

        // ---- Slow-mo effects (beta): colour fringe, saturation, film grain and vignette fade in with slow-mo, then back out.
        // Added on top of the preset (headset and camera), from the preset's own values saved when the fade starts.
        private bool _slowBase; private float _slowApplied, _slowSat;
        // The studio's effects (Effects.Studio.cs) go on top of the same saved values, on the camera only.
        private struct Plain { public Vector4 Ca, Grain, Vig, VigC, Glitch, Noise, Scan, Posterize, Curve; }
        private readonly System.Collections.Generic.Dictionary<IntPtr, Plain> _slowBases = new System.Collections.Generic.Dictionary<IntPtr, Plain>();

        private static readonly int[] GradeZeroIds = { ID.Vignette, ID.Sharpen, ID.CA, ID.Distort, ID.Grain, ID.Scan, ID.Glitch, ID.Noise, ID.Posterize, ID.Curve, ID.Hurt, ID.Overlay, ID.LiveDirt };
        private readonly Material[] _slowMats = new Material[4];
        public void SlowMoFxChanged() { if (_slowApplied != 0f) _slowApplied = -1f; } // a switch in the menu changed: set the values again, also in the middle of slow-mo
        public void SetSlowMoFx(float k, Config cfg)
        {
            if (k < 0.003f) k = 0f;
            if (k == 0f && _slowApplied == 0f) return;
            if (_slowBase && Mathf.Abs(k - _slowApplied) < 0.004f && k > 0f) return;
            _slowK = k; SendExtra(cfg, true); _plainAsk = true;
            _slowSat = k * cfg.SlowFxSaturation;
            _appliedEv = float.NaN; // re-send the tone values (saturation rides along in them)
            _slowApplied = k;
        }

        private float _headHurtApplied = -1f, _headDeathApplied = -1f;
        // Headset (PCVR style): red pulse at the edges and the death fade, but no blur (z = 1).
        public void SetHeadsetHurt(float k, float death)
        {
            if (_mat == null || (Mathf.Abs(k - _headHurtApplied) < 0.005f && Mathf.Abs(death - _headDeathApplied) < 0.005f)) return;
            _headHurtApplied = k; _headDeathApplied = death;
            _mat.SetVector(ID.Hurt, new Vector4(k, death, 1, 0));
        }

        private void TickEyeAdaptation(Config cfg)
        {
            float strength = _adaptStrength >= 0f ? _adaptStrength : cfg.EyeAdaptStrength;
            EyeAdaptation.Tick(BoundTransform, cfg.EyeAdapt, strength, cfg.EyeAdaptSpeed, Time.unscaledDeltaTime);
            float ev = EyeAdaptation.Ev;
            Panels.EyeGain = _plainHeadset ? 1f : MathF.Pow(2f, ev);
            float lift = _adaptStrength == 0f ? 0f : 0.6f * cfg.DarkMaps * EyeAdaptation.DarkMap;
            if (!float.IsNaN(_appliedEv) && Mathf.Abs(ev - _appliedEv) < 0.004f && Mathf.Abs(lift - _appliedLift) < 0.004f) return;
            _appliedEv = ev; _appliedLift = lift;
            var tone = new Vector4(MathF.Pow(2f, _baseExposure + ev), _tonemap, lift, _slowSat);
            _mat.SetVector(ID.Tone, _plainHeadset ? new Vector4(1f, 0f, 0f, _slowSat) : tone);
            _toneCam = tone; SendTone();
        }

        private Texture2D DirtTexture()
        {
            if (_dirtTex != null) return _dirtTex;
            const int W = 320, H = 180;
            var v = new float[W * H];
            var rng = new System.Random(1337);
            void Blob(float cx, float cy, float r, float a)
            {
                int x0 = Math.Max(0, (int)(cx - r)), x1 = Math.Min(W - 1, (int)(cx + r)), y0 = Math.Max(0, (int)(cy - r)), y1 = Math.Min(H - 1, (int)(cy + r));
                for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++)
                {
                    float d = MathF.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) / r;
                    if (d < 1f) v[y * W + x] += a * (1f - d * d) * (1f - d * d);
                }
            }
            for (int i = 0; i < 40; i++) Blob((float)rng.NextDouble() * W, (float)rng.NextDouble() * H, 6f + (float)rng.NextDouble() * 28f, 0.15f + (float)rng.NextDouble() * 0.45f);
            for (int i = 0; i < 160; i++) Blob((float)rng.NextDouble() * W, (float)rng.NextDouble() * H, 1f + (float)rng.NextDouble() * 2.5f, 0.4f + (float)rng.NextDouble() * 0.6f);
            for (int s = 0; s < 3; s++)
            {
                float sx = (float)rng.NextDouble() * W, sy = (float)rng.NextDouble() * H, ang = (float)(rng.NextDouble() * Math.PI);
                for (int k = 0; k < 60; k++) Blob(sx + MathF.Cos(ang) * k * 2.5f, sy + MathF.Sin(ang) * k * 2.5f, 5f, 0.05f);
            }
            var px = new Color32[W * H];
            for (int i = 0; i < px.Length; i++) { byte b = (byte)(Mathf.Clamp01(v[i]) * 255f); px[i] = new Color32(b, b, b, 255); }
            _dirtTex = new Texture2D(W, H, TextureFormat.RGBA32, false, true) { name = "QuestShade_LensDirt", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            _dirtTex.SetPixels32(px);
            _dirtTex.Apply(false, true);
            return _dirtTex;
        }

        private void SetTexel()
        {
            int w, h;
            if (XRSettings.enabled && XRSettings.eyeTextureWidth > 0) { w = XRSettings.eyeTextureWidth; h = XRSettings.eyeTextureHeight; }
            else if (_cam != null) { w = _cam.pixelWidth; h = _cam.pixelHeight; }
            else { w = Screen.width; h = Screen.height; }
            _mat.SetVector(ID.Texel, new Vector4(1f / Math.Max(1, w), 1f / Math.Max(1, h), w, h));
            if (PhotoCamera != null && PhotoCamera.targetTexture != null)
            {
                var rt = PhotoCamera.targetTexture;
                _matMono.SetVector(ID.Texel, new Vector4(1f / rt.width, 1f / rt.height, rt.width, rt.height));
            }
            else _matMono.SetVector(ID.Texel, new Vector4(1f / Math.Max(1, w), 1f / Math.Max(1, h), w, h));
        }

        private static readonly Ini DefaultExtras = Ini.Parse(@"
[Bloom]
Intensity = 0.6
Threshold = 0.9
SoftKnee = 0.5
Scatter = 0.7
[DepthOfField]
Strength = 1.0
FocusDistance = 0
MaxBlur = 16
FarCurve = 1.8
NearCurve = 6
BokehIntensity = 0.3
");

        private void Rebuild(Config cfg)
        {
            if (!EnsureShader()) { _hasAnything = false; return; }
            ResetMotionBlur();
            var p = cfg.Preset;
            int n = 0;
            var m = _mat;

            bool grade = Grade.HasGrading(p);
            if (grade)
            {
                // The colour table only changes with the colour settings, and working it out is the slow part.
                string lk = p.Key(Grade.Uses);
                if (_lut == null || lk != _lutKey) { _lut = Grade.Bake(p, _lut); _lutKey = lk; }
                _gradeKey = lk;
                m.SetTexture(ID.Lut, _lut);
                m.SetVector(ID.LutParams, new Vector4(1f / (Grade.Size * Grade.Size), 1f / Grade.Size, Grade.Size - 1, 1));
                n++;
            }
            else { m.SetVector(ID.LutParams, Vector4.zero); _gradeKey = null; }

            float exposure = p.Enabled("Color") ? p.Float("Color", "Exposure", 0f) : 0f;
            float tm = 0;
            if (p.Enabled("Tonemapping"))
            {
                var mode = (p.Str("Tonemapping", "Mode", "Neutral") ?? "").ToLowerInvariant();
                tm = mode == "aces" ? 2 : mode == "none" ? 0 : 1;
            }
            _baseExposure = exposure; _tonemap = tm; _appliedEv = float.NaN;
            _slowBase = false; // preset values changed: slow-mo effects re-read them next frame
            _adaptStrength = p.Has("EyeAdaptation") ? (p.Enabled("EyeAdaptation") ? Mathf.Clamp(p.Float("EyeAdaptation", "Strength", cfg.EyeAdaptStrength), 0f, 1.5f) : 0f) : -1f;
            EyeAdaptation.BrightenOnly = p.Bool("EyeAdaptation", "BrightenOnly", false);
            m.SetVector(ID.Tone, new Vector4(MathF.Pow(2f, exposure + EyeAdaptation.Ev), tm, 0, 0));
            if (exposure != 0 || tm > 0 || ((cfg.EyeAdapt || cfg.DarkMaps > 0f) && _adaptStrength != 0f)) n++;

            if (p.Enabled("Vignette") && string.Equals(p.Str("Vignette", "Mode", ""), "reshade", StringComparison.OrdinalIgnoreCase))
            {
                float aspect = _cam != null && _cam.pixelHeight > 0 ? _cam.pixelWidth / (float)_cam.pixelHeight : 16f / 9f;
                if (XRSettings.enabled && XRSettings.eyeTextureHeight > 0) aspect = XRSettings.eyeTextureWidth / (float)XRSettings.eyeTextureHeight;
                float radius = p.Float("Vignette", "Radius", 2f); if (Mathf.Abs(radius) < 0.01f) radius = 0.01f;
                m.SetVector(ID.Vignette, new Vector4(1f / radius, p.Float("Vignette", "Ratio", 1f), aspect, 1));
                var vc = p.Vec2("Vignette", "Center", new Vector2(.5f, .5f));
                m.SetVector(ID.VignetteCenter, new Vector4(vc.x, vc.y, p.Float("Vignette", "Amount", -1f), p.Float("Vignette", "Slope", 2f)));
                n++;
            }
            else if (p.Enabled("Vignette") && p.Float("Vignette", "Intensity", 0f) > 0f)
            {
                float aspect = _cam != null && _cam.pixelHeight > 0 ? _cam.pixelWidth / (float)_cam.pixelHeight : 1f;
                if (XRSettings.enabled && XRSettings.eyeTextureHeight > 0) aspect = XRSettings.eyeTextureWidth / (float)XRSettings.eyeTextureHeight;
                bool rounded = p.Bool("Vignette", "Rounded", false);
                m.SetVector(ID.Vignette, new Vector4(p.Float("Vignette", "Intensity", 0f) * 3f, p.Float("Vignette", "Smoothness", 0.2f) * 5f, rounded ? aspect : 1f, 0));
                var vc = p.Color("Vignette", "Color", Color.black);
                m.SetVector(ID.VignetteColor, new Vector4(vc.r, vc.g, vc.b, 1));
                var c = p.Vec2("Vignette", "Center", new Vector2(.5f, .5f));
                m.SetVector(ID.VignetteCenter, new Vector4(c.x, c.y, 0, 0));
                n++;
            }
            else m.SetVector(ID.Vignette, Vector4.zero);

            n += Set(m, ID.Sharpen, p, "Sharpen", s => { float a = Mathf.Clamp01(p.Float(s, "Amount", 0.5f)); return new Vector4(a, a > 0f ? -1f / Mathf.Lerp(8f, 5f, a) : 0f, 0, 0); }, v => v.x > 0);
            n += Set(m, ID.CA, p, "ChromaticAberration", s => new Vector4(p.Float(s, "Intensity", 0f), 0, 0, 0), v => v.x > 0);
            n += Set(m, ID.Distort, p, "LensDistortion", s => new Vector4(Mathf.Clamp(p.Float(s, "Intensity", 0f), -1f, 1f), p.Float(s, "Scale", 1f), 0, 0), v => v.x != 0);
            n += Set(m, ID.Grain, p, "FilmGrain", s => new Vector4(p.Float(s, "Intensity", 0f), p.Float(s, "Response", 0.8f), p.Float(s, "Size", 1.5f), p.Bool(s, "Colored", false) ? 1 : 0), v => v.x > 0);
            n += Set(m, ID.Scan, p, "Scanlines", s => new Vector4(Mathf.Clamp01(p.Float(s, "Intensity", 0.3f)), p.Float(s, "Count", 240f), p.Float(s, "Speed", 0f), p.Float(s, "RollingBar", 0f)), v => v.x > 0);
            n += Set(m, ID.Glitch, p, "Glitch", s => new Vector4(Mathf.Clamp01(p.Float(s, "Amount", 0.1f)), p.Float(s, "Rows", 40f), p.Float(s, "Speed", 12f), 0), v => v.x > 0);
            n += Set(m, ID.Noise, p, "Noise", s => new Vector4(Mathf.Clamp01(p.Float(s, "Intensity", 0.1f)), 0, 0, 0), v => v.x > 0);
            n += Set(m, ID.Posterize, p, "Posterize", s => new Vector4(p.Float(s, "Levels", 0f), 0, 0, 0), v => v.x > 1);
            n += Set(m, ID.Curve, p, "CRT", s => new Vector4(Mathf.Clamp01(p.Float(s, "Curvature", 0.3f)), 0, 0, 0), v => v.x > 0);

            _matMono.CopyPropertiesFromMaterial(_mat); _matMono.DisableKeyword(PlainKey); _matMono.DisableKeyword(PlainFxKey);
            _matMono.SetVector(ID.God, Vector4.zero);
            _hurtApplied = -1f; _deathApplied = -1f; _headHurtApplied = -1f; _headDeathApplied = -1f; _fisheyeApplied = -1f; _presetDistort = _lensDistort = _mat.GetVector(ID.Distort); _toneCam = _mat.GetVector(ID.Tone);
            ShaderPack.SetStereo(_matMono, false);
            SetTexel();

            _cfg = cfg;
            if (cfg.BloomDofAll && p.Str("Import", "Answer", "") != "compress") p = p.WithFallback(DefaultExtras, "Bloom", "DepthOfField");
            try { RebuildHQ(p); } catch (Exception e) { _bloomIntensity = _dofStrength = 0f; Mod.Log.Warning("Bloom/DOF setup failed: " + e.Message); }
            try { SetLive(cfg, p); } catch (Exception e) { _liveDof = _liveGlow = false; Mod.Log.Warning("Headset glow/blur setup failed: " + e.Message); }
            _hasHQ = _bloomIntensity > 0f || _dofStrength > 0f || LensFx || MotionBlurOn;
            if (_hasHQ) n++;
            n += ApplyV2(cfg);
            _hasAnything = n > 0;
            Mod.Log.Msg($"Preset '{cfg.PresetName}' applied ({n} effect{(n == 1 ? "" : "s")})");
        }

        // 2.0 extras that sit on top of the preset. Runs last in Rebuild, after the camera's materials copied the headset's.
        private bool _plainHeadset;
        private static readonly int OvTexId = Shader.PropertyToID("_QS_OvTex"), OvTileId = Shader.PropertyToID("_QS_OvTile"), UnderId = Shader.PropertyToID("_QS_Under");
        private static bool OverlayMaps(Material m, Overlay o, bool on)
        {
            if (!on || m == null) return true;
            var t = ShaderPack.Tex(o == Overlay.Frost ? "QSOvFrost" : o == Overlay.Blood ? "QSOvBlood" : "QSOvLens"); var tile = ShaderPack.Tex("QSOvTile");
            if (t == null || tile == null) return false;
            m.SetTexture(OvTexId, t); m.SetTexture(OvTileId, tile);
            return true;
        }
        private int ApplyV2(Config cfg)
        {
            _variant.Clear(); _plainAsk = true; _postPlainAsk = true; // the materials were just copied from each other, sizes included
            bool beta = Mod.BetaOn;
            var head = beta && cfg.OverlayHeadset != Overlay.Off ? new Vector4((int)cfg.OverlayHeadset, cfg.OverlayStrength, 1, 0) : Vector4.zero;
            var lens = beta && cfg.OverlayCamera != Overlay.Off && cfg.OverlayCamera < Overlay.Bodycam ? new Vector4((int)cfg.OverlayCamera, cfg.OverlayStrength, 0, 0) : Vector4.zero;
            if (!OverlayMaps(_mat, cfg.OverlayHeadset, head.x > 0)) head = Vector4.zero;
            if (!OverlayMaps(_matMono, cfg.OverlayCamera, lens.x > 0) || !OverlayMaps(_matPre, cfg.OverlayCamera, lens.x > 0) || !OverlayMaps(_post, cfg.OverlayCamera, lens.x > 0)) lens = Vector4.zero;
            _mat.SetVector(ID.Overlay, head);
            _matMono.SetVector(ID.Overlay, lens);
            float under = lens.x > 0 && cfg.OverlayCamera == Overlay.Underwater ? cfg.OverlayStrength : 0f; var mid = new Vector4(0.5f, 0.5f, 0.5f, 0.5f);
            _mat.SetFloat(UnderId, head.x > 0 && cfg.OverlayHeadset == Overlay.Underwater ? cfg.OverlayStrength : 0f);
            _matMono.SetFloat(UnderId, under); _matMono.SetVector(WorldFx.OvMidId, mid);
            if (_matPre != null) { _matPre.SetFloat(UnderId, under); _matPre.SetVector(WorldFx.OvMidId, mid); }
            if (_matPre != null) _matPre.SetVector(ID.Overlay, Vector4.zero); // the last pass (_post) draws it
            if (_post != null) _post.SetVector(ID.Overlay, lens);

            float dirt = beta ? cfg.HeadsetDirt : 0f;
            _mat.SetVector(ID.LiveDirt, new Vector4(dirt, 0, 0, 0));
            _matMono.SetVector(ID.LiveDirt, Vector4.zero);
            _matMono.SetVector(WorldFx.ZoomId, Vector4.zero); // it was copied from the headset's

            // "Effects in your headset" off: the preset only goes on the camera.
            _plainHeadset = beta && !cfg.HeadsetEffects;
            if (_plainHeadset)
            {
                foreach (var id in HeadsetPlainIds) _mat.SetVector(id, Vector4.zero);
                _mat.SetVector(ID.Tone, new Vector4(1f, 0f, 0f, 0f));
                var lv = _mat.GetVector(ID.Live); lv.y = 0f; _mat.SetVector(ID.Live, lv); _liveDof = false;
            }
            bool world = beta && (cfg.Wet > 0.01f || cfg.Clouds > 0.01f || cfg.HeadsetBlur > 0.01f || cfg.HeadsetZoom > 1.01f);
            return (head.x > 0 ? 1 : 0) + (lens.x > 0 ? 1 : 0) + (dirt > 0f ? 1 : 0) + (world ? 1 : 0) + (_liveGlow ? 1 : 0);
        }
        private static readonly int[] HeadsetPlainIds = { ID.LutParams, ID.Vignette, ID.Sharpen, ID.CA, ID.Distort, ID.Grain, ID.Scan, ID.Glitch, ID.Noise, ID.Posterize, ID.Curve };
        public Material HeadsetMaterial => _mat;

        private static int Set(Material m, int id, Ini p, string section, Func<string, Vector4> read, Func<Vector4, bool> on)
        {
            var v = p.Enabled(section) ? read(section) : Vector4.zero;
            if (!on(v)) v = Vector4.zero;
            m.SetVector(id, v);
            return on(v) ? 1 : 0;
        }

        private static long SafeMtime(string p) { try { return File.GetLastWriteTimeUtc(p).Ticks; } catch { return 0; } }

        private static class ID
        {
            public static readonly int Lut = Shader.PropertyToID("_QS_Lut"), LutParams = Shader.PropertyToID("_QS_LutParams"),
                Tone = Shader.PropertyToID("_QS_Tone"), Vignette = Shader.PropertyToID("_QS_Vignette"),
                VignetteColor = Shader.PropertyToID("_QS_VignetteColor"), VignetteCenter = Shader.PropertyToID("_QS_VignetteCenter"),
                Sharpen = Shader.PropertyToID("_QS_Sharpen"), CA = Shader.PropertyToID("_QS_CA"), Distort = Shader.PropertyToID("_QS_Distort"),
                Grain = Shader.PropertyToID("_QS_Grain"), Scan = Shader.PropertyToID("_QS_Scan"), Glitch = Shader.PropertyToID("_QS_Glitch"),
                Noise = Shader.PropertyToID("_QS_Noise"), Posterize = Shader.PropertyToID("_QS_Posterize"), Time = Shader.PropertyToID("_QS_Time"),
                Curve = Shader.PropertyToID("_QS_Curve"), Texel = Shader.PropertyToID("_QS_SrcTexel"),
                Dof = Shader.PropertyToID("_QS_Dof"), DofAF = Shader.PropertyToID("_QS_DofAF"), DofPx = Shader.PropertyToID("_QS_DofPx"),
                Bloom = Shader.PropertyToID("_QS_Bloom"),
                BloomTex = Shader.PropertyToID("_QS_BloomTex"), BloomLow = Shader.PropertyToID("_QS_BloomLow"),
                PrevTex = Shader.PropertyToID("_QS_PrevTex"), MotionBlur = Shader.PropertyToID("_QS_MotionBlur"),
                Flare = Shader.PropertyToID("_QS_Flare"), FlareTex = Shader.PropertyToID("_QS_FlareTex"),
                God = Shader.PropertyToID("_QS_God"), GodTex = Shader.PropertyToID("_QS_GodTex"), Sun = Shader.PropertyToID("_QS_Sun"),
                SunL = Shader.PropertyToID("_QS_SunL"), SunR = Shader.PropertyToID("_QS_SunR"),
                Dirt = Shader.PropertyToID("_QS_Dirt"), DirtTex = Shader.PropertyToID("_QS_DirtTex"),
                SS = Shader.PropertyToID("_QS_SS"), Overlay = Shader.PropertyToID("_QS_Overlay"), NoWorld = Shader.PropertyToID("_QS_NoWorld"), Hurt = Shader.PropertyToID("_QS_Hurt"),
                Live = Shader.PropertyToID("_QS_Live"), LiveDirt = Shader.PropertyToID("_QS_LiveDirt"), Grade2 = Shader.PropertyToID("_QS_Grade2");
            public static readonly int[] Stack = { LutParams, Tone, Vignette, VignetteColor, VignetteCenter, Sharpen, CA, Distort,
                Grain, Scan, Glitch, Noise, Posterize, Time, Curve, Hurt };
        }
    }
}
