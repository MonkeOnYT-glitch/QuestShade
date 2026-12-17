using System;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;
using InputDevice = UnityEngine.XR.InputDevice;

namespace QuestShade
{
    internal sealed partial class PhotoCamera
    {
        public bool Streaming => _rec.Streaming;
        public RtmpClient Stream => _rec.Stream;

        // Livestream: the same pipeline as recording, but the encoded picture goes to RTMP instead of a file.
        // reuse: a stream kept connected through a level change; its timestamps carry on so the site sees one stream.
        public bool StartStreaming(Config cfg, out string error, RtmpClient reuse = null)
        {
            error = null;
            if (Recording) { error = Streaming ? null : "Stop recording first"; return Streaming; }
            if (reuse == null && string.IsNullOrWhiteSpace(cfg.StreamKey)) { error = "Set up your stream first: Livestream > Patch here"; return false; }
            if (reuse != null) { reuse.Resume(); _rec.Stream = reuse; }
            else _rec.Stream = new RtmpClient(cfg.StreamServer, cfg.StreamKey);
            // Vertical streams render sideways exactly like vertical recordings (same preview, timestamp and framing);
            // the NV12 conversion turns the picture upright since RTMP can't carry a rotation flag.
            _rec.PortraitStream = cfg.StreamVertical;
            _orientOverride = cfg.StreamVertical ? 2 : 1;
            _vertical = cfg.StreamVertical;
            if (StartRecording(cfg, out error, true)) return true;
            if (reuse != null) reuse.Park(); // still connected: the caller tries again shortly
            else { try { _rec.Stream?.Dispose(); } catch { } }
            _rec.Stream = null; _rec.PortraitStream = false; _orientOverride = 0;
            return false;
        }

        // Level change while live: stop the encoders but hand back the open connection instead of hanging up.
        public RtmpClient DetachStream()
        {
            if (!Streaming) return null;
            var s = _rec.DetachStream();
            AfterRecording();
            return s;
        }

        public bool StartRecording(Config cfg, out string error) => StartRecording(cfg, out error, false);

        private int _recFps = 30;
        private float _recBaseSS = 1f, _recScale = 1f, _recScaleAt, _recCap = 1f;
        // 1080p videos are drawn at 720p and upscaled (much less work for the headset); the game being slow can still lower it.
        private float RecScale => Mathf.Min(_recCap, Perf.RecordScale);
        private Gsr2 _gsr; private bool _gsrOn;
        // Upscale after recording: the take is recorded at 720p and made _upW x _upH once it stops (0 = off).
        private int _upW, _upH, _upKbps;
        private void GsrFail(Exception e) { _gsrOn = false; try { _cam?.ResetProjectionMatrix(); } catch { } Mod.Log.Warning("GSR 2: stopped for this video, using the simple upscaler (" + e.Message + ")"); }
        private RenderTexture VideoSource()
        {
            if (!_gsrOn) return _rawRecRT;
            try { return _gsr.Upscale(_rawRecRT, _recRT.width, _recRT.height); } catch (Exception e) { GsrFail(e); return _rawRecRT; }
        }

        // The game got slower or faster during the take: draw the picture smaller or bigger. The video itself keeps its size.
        private void FitRecording()
        {
            if (!_recHQ || _rawRecRT == null || _recRT == null || Time.unscaledTime < _recScaleAt || RecScale == _recScale) return;
            _recScale = RecScale; _recScaleAt = Time.unscaledTime + 3f;
            int rw = Mathf.RoundToInt(_recRT.width * _recBaseSS * _recScale) & ~1, rh = Mathf.RoundToInt(_recRT.height * _recBaseSS * _recScale) & ~1;
            var next = MakeRaw(rw, rh, "QuestShade_RecordRaw"); var old = _rawRecRT;
            _rawRecRT = next; _cam.targetTexture = next; Free(ref old);
            _gsr?.Reset();
            Mod.Log.Msg($"Recording: the game runs {(_recScale < _recCap - 0.01f ? "slow, " : "well again, ")}drawing {rw}x{rh} for the {_recRT.width}x{_recRT.height} video");
        }

        private bool StartRecording(Config cfg, out string error, bool stream)
        {
            error = null;
            if (!Open) { error = "Open the camera first"; return false; }
            if (Recording) return true;
            if (PhotoBusy) { error = "Wait for the photo to finish"; return false; }
            int w = (stream ? cfg.StreamWidth : cfg.RecordWidth) & ~15, h = (stream ? cfg.StreamHeight : cfg.RecordHeight) & ~1;
            _recFps = stream ? cfg.StreamFps : cfg.RecordFps;
            int kbps = stream ? cfg.StreamBitrateKbps : cfg.RecordBitrateKbps;
            if (!stream && _recFps > 30) kbps = Mathf.Min(60000, kbps * _recFps / 30); // more frames need more data to stay sharp
            // The picture is always rendered landscape; a vertical stream's encoder gets it turned upright (e.g. 1080x1920).
            bool portrait = stream && cfg.StreamVertical;
            int encW = portrait ? cfg.StreamHeight : w, encH = portrait ? cfg.StreamWidth : h;
            // 1080p takes: record 720p now (no GSR 2, a third of the pixels to convert and encode) and upscale after you stop.
            _upW = _upH = 0; _upKbps = kbps;
            if (!stream && cfg.Gsr2 && !cfg.Gsr2Live && h >= 1000 && cfg.RecordSupersample <= 1.01f && Fx != null && Fx.CanPost)
            {
                _upW = w; _upH = h;
                w = encW = Mathf.RoundToInt(w * 0.6667f) & ~15; h = encH = Mathf.RoundToInt(h * 0.6667f) & ~1;
            }
            _recRT = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            { name = "QuestShade_Record", antiAliasing = 1, useMipMap = false, hideFlags = HideFlags.HideAndDontSave };
            _recRT.Create();
            _rec.Rotation = _vertical ? 270 : 0;
            if (!_rec.Start(encW, encH, _recFps, kbps * 1000, PhotoSaver.RecordFolder, cfg))
            {
                _recRT.Release(); UnityEngine.Object.Destroy(_recRT); _recRT = null;
                error = stream ? "Stream failed to start (see log)" : "Recording failed to start (see log)";
                return false;
            }
            LeavePreviewHQ();
            float ss = cfg.RecordSupersample;
            _recCap = !stream && h >= 1000 && ss <= 1.01f && _upW == 0 ? 0.6667f : 1f;
            _recBaseSS = ss; _recScale = RecScale; _recScaleAt = Time.unscaledTime + 3f;
            if (Fx != null && Fx.CanPost) ss *= _recScale;
            int rw = Mathf.RoundToInt(w * ss) & ~1, rh = Mathf.RoundToInt(h * ss) & ~1;
            _recExtras = Fx != null && Fx.WantsHQ;
            _recHQ = Fx != null && Fx.CanPost; // always: that pass smooths the edges too
            _recSS = !_recHQ && ss > 1.01f;
            _gsrOn = _recHQ && !stream && cfg.Gsr2 && cfg.Gsr2Live && rw < w - 1 && ShaderPack.Post != null && SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RFloat);
            if (_gsrOn) { _gsr ??= new Gsr2(ShaderPack.Post); _gsr.Reset(); }
            if (_recHQ || _recSS)
            {
                _rawRecRT = _recHQ ? MakeRaw(rw, rh, "QuestShade_RecordRaw")
                                   : new RenderTexture(rw, rh, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "QuestShade_RecordBig", hideFlags = HideFlags.HideAndDontSave };
                _rawRecRT.Create();
                if (_recHQ) BeginHQ((_recExtras && Fx.WantsDepth) || _gsrOn);
                _cam.targetTexture = _rawRecRT;
            }
            else _cam.targetTexture = _recRT;
            Mod.Log.Msg($"Recording: rendering {(_recHQ || _recSS ? $"{rw}x{rh}" : $"{w}x{h}")} -> {w}x{h}{(_recExtras ? ", bloom / depth of field on" : "")}{(_gsrOn ? ", GSR 2 upscaling" : "")}{(_upW > 0 ? $", upscaled to {_upW}x{_upH} with GSR 1 after you stop" : "")}");
            VideoRecorder.Diag($"render {(_recHQ || _recSS ? $"{rw}x{rh}" : $"{w}x{h}")} -> {w}x{h}, effects chain {_recHQ}, extras {_recExtras}");
            _camData.renderShadows = Application.platform == RuntimePlatform.Android ? false : cfg.PhotoShadows;
            if (cfg.PreviewEnabled) _screenMat.mainTexture = _recRT;
            _bezelMat.color = BezelRec;
            ApplyHidden();
            _recAccum = 1f; _recRendered = false;
            VideoUpscaler.Hold = true;
            return true;
        }

        public string StopRecording()
        {
            if (!Recording) return null;
            var file = _rec.Stop();
            if (file != null && _upW > 0) { VideoUpscaler.Queue(file, _upW, _upH, _upKbps, _recFps); PhotoSaver.Toast("Making it 1080p in the background..."); }
            else PhotoSaver.PublishVideo(file);
            _upW = 0;
            AfterRecording();
            return file;
        }

        private void AfterRecording()
        {
            _rec.PortraitStream = false; _orientOverride = 0;
            VideoUpscaler.Hold = false;
            if (_cam != null) { _cam.targetTexture = _previewRT; _cam.enabled = false; }
            if (_camData != null) _camData.renderShadows = false;
            if (_screenMat != null) _screenMat.mainTexture = _previewOn ? _previewRT : Texture2D.blackTexture;
            if (_bezelMat != null) _bezelMat.color = BezelIdle;
            ApplyHidden();
            if (_recRT != null) { _recRT.Release(); UnityEngine.Object.Destroy(_recRT); _recRT = null; }
            if (_recHQ) { EndHQ(); _recHQ = false; }
            if (_gsr != null) { _gsr.Stop(_cam); _gsrOn = false; }
            _recSS = _recExtras = false;
            Free(ref _rawRecRT);
            Free(ref _gradeRT);
        }

        public bool RequestPhoto(Config cfg)
        {
            if (!Open || PhotoBusy || _cam == null || PhotoSaver.Busy || Recording) return false;
            if (!_photoRT.IsCreated()) _photoRT.Create();
            LeavePreviewHQ();
            _photoHQ = Fx != null && Fx.WantsHQ;
            if (_photoHQ)
            {
                _rawPhotoRT ??= MakeRaw(_photoRT.width, _photoRT.height, "QuestShade_PhotoRaw");
                BeginHQ(Fx.WantsDepth);
                _cam.targetTexture = _rawPhotoRT;
            }
            else _cam.targetTexture = _photoRT;
            _camData.renderShadows = cfg.PhotoShadows;
            _cam.allowMSAA = cfg.PhotoMsaa > 1;
            SetFar(_fullFar);
            _cam.enabled = true;
            _captureWait = 2;
            return true;
        }

        private AsyncGPUReadbackRequest _photoReq;
        private bool _photoReading;
        private int _photoW, _photoH;
        private string _photoReqTag;
        public bool PhotoBusy => _captureWait >= 0 || _photoReading;

        private void FinishCapture(Config cfg)
        {
            try
            {
                int w = _photoRT.width, h = _photoRT.height;
                if (_photoHQ) { Fx.ProcessHQ(_rawPhotoRT, _photoRT); Mod.Log.Msg("Photo: bloom / depth of field applied"); }
                Mod.Log.Msg($"Photo: reading back {w}x{h}");
                var shot = _photoRT;
                if (cfg.MatchPreview && Fx != null)
                {
                    _photoGraded = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                    if (Fx.GradeAgain(_photoRT, _photoGraded)) shot = _photoGraded; else { RenderTexture.ReleaseTemporary(_photoGraded); _photoGraded = null; }
                }
                DrawStamp(shot);
                _photoReq = AsyncGPUReadback.Request(shot, 0, (Il2CppSystem.Action<AsyncGPUReadbackRequest>)null);
                _photoW = w; _photoH = h; _photoVertical = _vertical; _photoReqTag = PhotoTag; _photoReading = true;
                PhotoTag = null;
            }
            catch (Exception e) { Mod.Log.Error("Photo capture failed: " + e); _photoReading = false; }
            finally
            {
                _cam.targetTexture = _previewRT;
                _camData.renderShadows = cfg.PreviewShadows;
                _cam.allowMSAA = false;
                _cam.enabled = false;
                _captureWait = -1;
                if (_photoHQ) { EndHQ(); _photoHQ = false; }
                Free(ref _rawPhotoRT);
                if (!_photoReading && _photoRT != null && _photoRT.IsCreated()) _photoRT.Release();
            }
        }

        public void PollPhoto()
        {
            if (!_photoReading) return;
            bool done;
            try { done = _photoReq.done; } catch { done = true; }
            if (!done) return;
            _photoReading = false;
            try
            {
                if (_photoReq.hasError) { Mod.Log.Error("Photo: GPU readback failed"); return; }
                int n = _photoW * _photoH * 4;
                if (_photoReq.layerDataSize < n) { Mod.Log.Error($"Photo: readback too small ({_photoReq.layerDataSize} < {n})"); return; }
                var rgba = new byte[n];
                Marshal.Copy(_photoReq.GetDataRaw(0), rgba, 0, n);
                Mod.Log.Msg("Photo: encoding PNG");
                if (_photoVertical) { rgba = TurnLeft(rgba, _photoW, _photoH); PhotoSaver.SaveAsync(rgba, _photoH, _photoW, _photoReqTag); }
                else PhotoSaver.SaveAsync(rgba, _photoW, _photoH, _photoReqTag);
            }
            catch (Exception e) { Mod.Log.Error("Photo readback failed: " + e.Message); }
            finally
            {
                _photoReqTag = null;
                if (_photoGraded != null) { RenderTexture.ReleaseTemporary(_photoGraded); _photoGraded = null; }
                if (_photoRT != null && _photoRT.IsCreated()) _photoRT.Release();
            }
        }

        private void DestroyRTs()
        {
            if (_cam != null) _cam.targetTexture = null;
            LeavePreviewHQ();
            if (_previewRT != null) { _previewRT.Release(); UnityEngine.Object.Destroy(_previewRT); _previewRT = null; }
            if (_photoRT != null) { _photoRT.Release(); UnityEngine.Object.Destroy(_photoRT); _photoRT = null; }
        }

        private static byte[] TurnLeft(byte[] src, int w, int h)
        {
            var dst = new byte[src.Length];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    int s = (y * w + x) * 4;
                    int d = (x * h + (h - 1 - y)) * 4;
                    dst[d] = src[s];
                    dst[d + 1] = src[s + 1];
                    dst[d + 2] = src[s + 2];
                    dst[d + 3] = src[s + 3];
                }
            }
            return dst;
        }
    }
}
