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

        private static int Kbps(Config cfg) => cfg.RecordFps > 30 ? Mathf.Min(Plat.PC ? 150000 : 60000, cfg.RecordBitrateKbps * (30 + cfg.RecordFps) / 60) : cfg.RecordBitrateKbps; // 60 fps: half as much again. Pictures that are closer together have less that is new in them
        // PC: the next video's encoder is made ready while the camera is out (PcEncoder.cs).
        private float _readyAt; private bool _gotReady;
        public void PcTick(Config cfg)
        {
            if (Time.unscaledTime < _readyAt) return; _readyAt = Time.unscaledTime + 1f;
            if (Open && !Recording) { _gotReady = true; VideoRecorder.GetReady(cfg, cfg.RecordWidth & ~15, cfg.RecordHeight & ~1, cfg.RecordFps, Kbps(cfg)); }
            else if (!Open && _gotReady) { _gotReady = false; PcEncoder.Forget(); }
        }

        public bool StartRecording(Config cfg, out string error) => StartRecording(cfg, out error, false);

        private int _recFps = 30;
        private bool StartRecording(Config cfg, out string error, bool stream)
        {
            error = null;
            if (!Open) { error = "Open the camera first"; return false; }
            if (Recording) return true;
            if (PhotoBusy) { error = "Wait for the photo to finish"; return false; }
            int w = (stream ? cfg.StreamWidth : cfg.RecordWidth) & ~15, h = (stream ? cfg.StreamHeight : cfg.RecordHeight) & ~1;
            _recFps = stream ? cfg.StreamFps : cfg.RecordFps;
            int kbps = stream ? cfg.StreamBitrateKbps : Kbps(cfg);
            // The picture is always rendered landscape; a vertical stream's encoder gets it turned upright (e.g. 1080x1920).
            bool portrait = stream && cfg.StreamVertical;
            int encW = portrait ? cfg.StreamHeight : w, encH = portrait ? cfg.StreamWidth : h;
            _recRT = new RenderTexture(w, h, Fx != null && Fx.CanPost ? 0 : 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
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
            float ss = Mathf.Max(1f, cfg.RecordSupersample); // drawn at the video's own size or bigger, never smaller and stretched
            int rw = Mathf.RoundToInt(w * ss) & ~1, rh = Mathf.RoundToInt(h * ss) & ~1;
            _recExtras = Fx != null && Fx.WantsHQ;
            _recHQ = Fx != null && Fx.CanPost; // always: that pass smooths the edges too
            _recSS = !_recHQ && ss > 1.01f;
            if (_recHQ || _recSS)
            {
                _rawRecRT = _recHQ ? MakeRaw(rw, rh, "QuestShade_RecordRaw", _recExtras && Fx.WantsDepth)
                                   : new RenderTexture(rw, rh, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "QuestShade_RecordBig", hideFlags = HideFlags.HideAndDontSave };
                _rawRecRT.Create();
                if (_recHQ) BeginHQ(_recExtras && Fx.WantsDepth);
                _cam.targetTexture = _rawRecRT;
            }
            else _cam.targetTexture = _recRT;
            Mod.Log.Msg($"Recording: rendering {(_recHQ || _recSS ? $"{rw}x{rh}" : $"{w}x{h}")} -> {w}x{h}{(_recExtras ? ", bloom / depth of field on" : "")}");
            VideoRecorder.Diag($"render {(_recHQ || _recSS ? $"{rw}x{rh}" : $"{w}x{h}")} -> {w}x{h}, effects chain {_recHQ}, extras {_recExtras}");
            _camData.renderShadows = Application.platform == RuntimePlatform.Android ? false : cfg.PhotoShadows;
            if (cfg.PreviewEnabled) _screenMat.mainTexture = _recRT;
            _bezelMat.color = BezelRec;
            ApplyHidden();
            _recAccum = 1f; _recRendered = false;
            if (!stream && cfg.Dlss) { SceneData.Bend = Fx != null ? Fx.LensBend : null; SceneData.Begin(_cam, _camData); }
            return true;
        }

        public string StopRecording()
        {
            if (!Recording) return null;
            Dlss5.Recorded(_rec.Seconds);
            var file = _rec.Stop(); SceneData.End(file);
            PhotoSaver.PublishVideo(file);
            AfterRecording();
            return file;
        }

        private void AfterRecording()
        {
            if (Plat.PC) PcScreenKeep();
            _rec.PortraitStream = false; _orientOverride = 0;
            if (_cam != null) { _cam.targetTexture = _previewRT; _cam.enabled = false; }
            if (_camData != null) _camData.renderShadows = Plat.PC;
            if (_screenMat != null) _screenMat.mainTexture = _previewOn ? _previewRT : Texture2D.blackTexture;
            if (_bezelMat != null) _bezelMat.color = BezelIdle;
            ApplyHidden();
            if (_recRT != null) { _recRT.Release(); UnityEngine.Object.Destroy(_recRT); _recRT = null; }
            if (_recHQ) { EndHQ(); _recHQ = false; }
            Fx?.EndRecording();
            _recSS = _recExtras = false;
            Free(ref _rawRecRT);
            Free(ref _gradeRT); Free(ref _recMid);
        }

        public bool RequestPhoto(Config cfg)
        {
            if (!Open || PhotoBusy || _cam == null || PhotoSaver.Busy || Recording) return false;
            if (!_photoRT.IsCreated()) _photoRT.Create();
            LeavePreviewHQ();
            _photoHQ = Fx != null && Fx.WantsHQ;
            if (_photoHQ)
            {
                _rawPhotoRT ??= MakeRaw(_photoRT.width, _photoRT.height, "QuestShade_PhotoRaw", Fx.WantsDepth);
                BeginHQ(Fx.WantsDepth);
                _cam.targetTexture = _rawPhotoRT;
            }
            else _cam.targetTexture = _photoRT;
            _camData.renderShadows = cfg.PhotoShadows;
            _cam.allowMSAA = cfg.PhotoMsaa > 1;
            SetFar(_fullFar);
            if (cfg.Dlss) { SceneData.Bend = Fx != null ? Fx.LensBend : null; SceneData.PhotoBegin(_cam, _camData); }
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
                bool fusePhoto = _photoHQ && cfg.MatchPreview && Fx != null;
                if (_photoHQ) { Fx.ProcessHQ(_rawPhotoRT, _photoRT, grade2: fusePhoto); Mod.Log.Msg("Photo: bloom / depth of field applied"); }
                Mod.Log.Msg($"Photo: reading back {w}x{h}");
                var shot = _photoRT;
                if (cfg.MatchPreview && Fx != null && !fusePhoto)
                {
                    _photoGraded = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                    if (Fx.GradeAgain(_photoRT, _photoGraded)) shot = _photoGraded; else { RenderTexture.ReleaseTemporary(_photoGraded); _photoGraded = null; }
                }
                if (Plat.PC) RealShade.Paint(shot, false);
                DrawStamp(shot); SceneData.PhotoShot(_vertical);
                _photoReq = AsyncGPUReadback.Request(shot, 0, (Il2CppSystem.Action<AsyncGPUReadbackRequest>)null);
                _photoW = w; _photoH = h; _photoVertical = _vertical; _photoReqTag = PhotoTag; _photoReading = true;
                PhotoTag = null;
            }
            catch (Exception e) { Mod.Log.Error("Photo capture failed: " + e); _photoReading = false; SceneData.Fine(); }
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
            SceneData.PhotoPoll(); bool done;
            try { done = _photoReq.done; } catch { done = true; }
            if (!done) return;
            _photoReading = false; SceneData.Fine();
            try
            {
                if (_photoReq.hasError) { Mod.Log.Error("Photo: GPU readback failed"); return; }
                int n = _photoW * _photoH * 4;
                if (_photoReq.layerDataSize < n) { Mod.Log.Error($"Photo: readback too small ({_photoReq.layerDataSize} < {n})"); return; }
                var rgba = new byte[n];
                Marshal.Copy(_photoReq.GetDataRaw(0), rgba, 0, n);
                Mod.Log.Msg("Photo: encoding PNG"); var scene = SceneData.PhotoTake();
                if (_photoVertical) { rgba = TurnLeft(rgba, _photoW, _photoH); PhotoSaver.SaveAsync(rgba, _photoH, _photoW, _photoReqTag, scene); }
                else PhotoSaver.SaveAsync(rgba, _photoW, _photoH, _photoReqTag, scene);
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
