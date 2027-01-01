using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using UnityEngine;
using UnityEngine.Rendering;

namespace QuestShade
{
    internal sealed partial class VideoRecorder
    {
        public bool Recording { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }
        public int Rotation;
        public string FilePath { get; private set; }
        public float Seconds => Recording ? Time.realtimeSinceStartup - _t0 : 0f;
        // Livestream: set before Start() and the encoded video/audio go to this RTMP client instead of an MP4 file.
        public RtmpClient Stream;
        public bool Streaming => Recording && Stream != null;
        private byte[] _scratch; // reused for every encoded frame sent to the stream
        public bool PortraitStream; // vertical stream: the sideways-rendered picture is turned upright during the NV12 conversion
        private int _stride, _slice;
        private bool _vCfg, _aCfg;

        private IntPtr _codec, _audio, _muxer;
        private FileStream _file;
        private long _vTrack = -1, _aTrack = -1;
        private bool _muxStarted, _vEos, _aEos, _aEosQueued;
        private int _step;
        private void Step(int bit, string msg) { if ((Interlocked.Or(ref _step, bit) & bit) != 0) return; Mod.Log.Msg("Recording step: " + msg); Diag(msg); }
        private float _nextBeat;

        internal static void Diag(string msg, bool fresh = false)
        {
            try
            {
                var f = Path.Combine(Config.Root, "recording_debug.txt");
                var line = $"[{DateTime.Now:HH:mm:ss.fff}] {msg}\n";
                if (fresh) File.WriteAllText(f, line); else File.AppendAllText(f, line);
            }
            catch { }
        }
        private float _t0;
        private int _frames, _dropped;

        private static string Marker => Path.Combine(Config.Root, "recording_in_progress.txt");
        private static void SetMarker(string file) { try { File.WriteAllText(Marker, file); } catch { } }
        private static void ClearMarker() { try { if (File.Exists(Marker)) File.Delete(Marker); } catch { } }

        public static string RecoverInterrupted()
        {
            try
            {
                if (!File.Exists(Marker)) return null;
                string file = File.ReadAllText(Marker).Trim();
                ClearMarker();
                if (file.Length == 0 || !File.Exists(file) || HasIndex(file)) return null;
                long size = new FileInfo(file).Length;
                if (size < 256 * 1024) { File.Delete(file); Mod.Log.Msg("Removed an unfinished recording (the game closed mid-take): " + file); return null; }
                string dir = Path.Combine(Config.Root, "Unfinished recordings");
                Directory.CreateDirectory(dir);
                string dst = Path.Combine(dir, Path.GetFileName(file));
                if (File.Exists(dst)) File.Delete(dst);
                File.Move(file, dst);
                Mod.Log.Warning($"The last recording was cut off when the game closed ({size / 1048576f:0.0} MB). It can't play as-is; moved to {dst}");
                return "Last recording was cut off when the game closed - moved out of your gallery (see the QuestShade folder)";
            }
            catch (Exception e) { Mod.Log.Warning("Unfinished recording check failed: " + e.Message); return null; }
        }

        private static bool HasIndex(string file)
        {
            using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var h = new byte[16];
            long pos = 0, len = f.Length;
            while (pos + 8 <= len)
            {
                f.Position = pos;
                if (f.Read(h, 0, 16) < 8) break;
                long size = (uint)(h[0] << 24 | h[1] << 16 | h[2] << 8 | h[3]);
                string type = System.Text.Encoding.ASCII.GetString(h, 4, 4);
                if (type == "moov") return true;
                if (size == 1) size = (long)((ulong)h[8] << 56 | (ulong)h[9] << 48 | (ulong)h[10] << 40 | (ulong)h[11] << 32 | (ulong)h[12] << 24 | (ulong)h[13] << 16 | (ulong)h[14] << 8 | h[15]);
                else if (size == 0) break;
                if (size < 8) break;
                pos += size;
            }
            return false;
        }

        private RenderTexture _yuv;
        private Material _yuvMat;
        private int _yuvPass;
        private bool _directReadback = true;
        private readonly Queue<(AsyncGPUReadbackRequest req, long pts, SceneData.Fly scene, IntPtr buf, int size)> _pending = new Queue<(AsyncGPUReadbackRequest, long, SceneData.Fly, IntPtr, int)>();

        private AudioCapture _cap;
        private short[] _pcm = new short[48000];
        private int _pcmLen;
        private long _aFrames;
        private long _lastPts = -1; private int _fps = 30;
        private StartTrim _trim = new StartTrim();
        private readonly List<(bool video, byte[] data, BufferInfo info)> _early = new List<(bool, byte[], BufferInfo)>();

        private const int COLOR_FormatYUV420SemiPlanar = 21;
        private const uint FLAG_KEY_FRAME = 1, FLAG_CODEC_CONFIG = 2, FLAG_END_OF_STREAM = 4;

        private static byte[] Csd(IntPtr fmt, string name)
        {
            if (fmt == IntPtr.Zero || !Ndk.AMediaFormat_getBuffer(fmt, name, out var p, out var n) || p == IntPtr.Zero || (long)n <= 0) return null;
            var b = new byte[(int)(long)n]; Marshal.Copy(p, b, 0, b.Length); return b;
        }
        private const long INFO_TRY_AGAIN_LATER = -1, INFO_OUTPUT_FORMAT_CHANGED = -2;

        public bool Start(int w, int h, int fps, int bitrate, string folder, Config cfg)
        {
            if (Recording) return true;
            if (_stuck) { Mod.Log.Error("Recording: the video encoder is stuck since an earlier recording, restart the game"); return false; }
            if (ShaderPack.Yuv == null) { Mod.Log.Error("Recording: YUV shader unavailable on this GPU"); return false; }
            bool stream = Stream != null;
            Width = stream ? w & ~7 : w & ~15; Height = h & ~1; // streams keep 1080-wide portrait frames (1080 isn't a multiple of 16)
            try
            {
                if (stream) { FilePath = null; Rotation = 0; } // RTMP has no rotation flag: streams are always landscape
                else
                {
                    Directory.CreateDirectory(folder);
                    FilePath = Path.Combine(folder, MediaScan.QuestName("mp4", DateTime.Now));
                }

                Diag($"{(stream ? "stream" : "start")} {Width}x{Height}@{fps} {bitrate / 1000} kbps on {Device.Name}", true);
                Mod.Log.Msg(stream ? "Stream: creating encoder" : "Recording: creating encoder");
                _fps = fps; _lastPts = -1; _clock = double.NaN; _vCfg = _aCfg = false;
                if (Plat.PC) { StartPc(w, h, fps, bitrate, cfg); return true; }
                _codec = CreateVideoEncoder(fps, bitrate, stream);
                if (_codec == IntPtr.Zero) throw new Exception(stream ? "no H.264 encoder" : "no video encoder (HEVC / H.264)");

                int stride = 0, slice = 0;
                var inFmt = Ndk.AMediaCodec_getInputFormat(_codec);
                if (inFmt != IntPtr.Zero)
                {
                    Ndk.AMediaFormat_getInt32(inFmt, "stride", out stride);
                    Ndk.AMediaFormat_getInt32(inFmt, "slice-height", out slice);
                    Ndk.AMediaFormat_delete(inFmt);
                }
                if (stride < Width) stride = (Width + 127) & ~127;
                if (slice < Height) slice = (Height + 31) & ~31;

                if (cfg.RecordGameAudio || cfg.RecordMic)
                {
                    _cap = new AudioCapture();
                    if (_cap.Start(cfg))
                    {
                        _audio = CreateAudioEncoder(_cap.Rate, cfg.AudioBitrateKbps * 1000);
                        if (_audio == IntPtr.Zero) { Mod.Log.Warning("Recording: no AAC encoder, video only"); _cap.Stop(); _cap = null; }
                        else Mod.Log.Msg($"Recording audio: {_cap.Status}, {_cap.Rate} Hz stereo AAC {cfg.AudioBitrateKbps} kbps");
                    }
                    else { _cap.Stop(); _cap = null; Mod.Log.Msg("Recording: no audio source available, video only"); }
                }

                if (!stream)
                {
                    Mod.Log.Msg("Recording: creating muxer");
                    _file = new FileStream(FilePath, FileMode.Create, FileAccess.ReadWrite, FileShare.Read);
                    int fd = (int)_file.SafeFileHandle.DangerousGetHandle();
                    _muxer = Ndk.AMediaMuxer_new(fd, 0 );
                    if (_muxer == IntPtr.Zero) throw new Exception("muxer create failed");
                    if (Rotation != 0) { int hint = Ndk.AMediaMuxer_setOrientationHint(_muxer, Rotation); Mod.Log.Msg($"Recording: portrait video (rotation {Rotation}, status {hint})"); }
                }
                Pictures(stride, slice, stream);
                Begin();
                if (stream)
                {
                    Stream.Configure(Width, Height, fps, bitrate / 1000, cfg.AudioBitrateKbps, _cap?.Rate ?? 48000);
                    Stream.Start();
                    StartWorker();
                    Diag($"streaming: audio={(_audio != IntPtr.Zero ? _cap.Status : "none")}");
                    Mod.Log.Msg($"Stream {Width}x{Height}@{fps} {bitrate / 1000} kbps H.264{(_audio != IntPtr.Zero ? " + audio" : "")}");
                    return true;
                }
                SetMarker(FilePath);
                StartWorker();
                Diag($"recording: audio={(_audio != IntPtr.Zero ? _cap.Status : "none")}");
                Mod.Log.Msg($"Recording {Width}x{Height}@{fps} {bitrate / 1000} kbps (NV12 {stride}x{slice}){(_audio != IntPtr.Zero ? " + audio" : "")} -> {FilePath}");
                return true;
            }
            catch (Exception e)
            {
                Mod.Log.Error((stream ? "Stream" : "Recording") + " failed to start: " + e.Message);
                Release();
                try { if (FilePath != null && File.Exists(FilePath)) File.Delete(FilePath); } catch { }
                return false;
            }
        }

        // The picture the encoder wants is made on the graphics chip: brightness and colour apart (NV12), stride wide and slice high.
        private void Pictures(int stride, int slice, bool stream)
        {
            _stride = stride; _slice = slice;
            _yuvMat = new Material(ShaderPack.Yuv) { hideFlags = HideFlags.HideAndDontSave };
            bool pack4 = (stride & 3) == 0 && _yuvMat.passCount > 1;
            _yuvPass = pack4 ? 1 : 0;
            _yuv = new RenderTexture(pack4 ? stride / 4 : stride, slice * 3 / 2, 0, pack4 ? RenderTextureFormat.ARGB32 : RenderTextureFormat.R8, RenderTextureReadWrite.Linear)
            { name = "QuestShade_NV12", useMipMap = false, filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave };
            _yuv.Create();
            _yuvMat.SetVector("_QS_YUVSize", new Vector4(Width, Height, slice * 1.5f, 1));
            _yuvMat.SetVector("_QS_YUVLayout", new Vector4(slice, stride, stream && PortraitStream ? 1 : 0, 0));
            _directReadback = true;
        }
        private void Begin()
        {
            _vTrack = _aTrack = -1; _muxStarted = _vEos = _aEos = _aEosQueued = false; _step = 0; _frames = 0; _dropped = 0;
            _pcmLen = 0; _aFrames = 0; _early.Clear(); _trim = new StartTrim();
            _t0 = Time.realtimeSinceStartup; _nextBeat = 1f;
            Recording = true;
        }

        // ---- PC: Windows makes the file (PcEncoder.cs), everything before that is the same as on Quest
        private PcEncoder _pc;
        private void StartPc(int w, int h, int fps, int bitrate, Config cfg)
        {
            int rate = PcRate(cfg); PcEncoder.Keep = Same(cfg); _pc = PcEncoder.Take(FilePath, Width, Height, fps, bitrate, rate, cfg.AudioBitrateKbps * 1000);
            if (rate > 0)
            {
                _cap = new AudioCapture();
                if (!_cap.Start(cfg)) _cap = null; else if (_cap.Rate != rate) { _cap.Stop(); _cap = null; }
                if (_cap == null) { _pc.Drop(); _pc = PcEncoder.Take(FilePath, Width, Height, fps, bitrate, 0, 0); }
            }
            Codec = _pc.Codec; _audio = _cap != null ? (IntPtr)1 : IntPtr.Zero; // only says that there is sound
            Pictures(Width, Height, false);
            Begin(); _muxStarted = true;
            SetMarker(FilePath); StartWorker();
            Diag($"recording: audio={(_cap != null ? _cap.Status : "none")}");
            Mod.Log.Msg($"Recording {Width}x{Height}@{fps} {(_pc.Small ? "same quality" : bitrate / 1000 + " kbps")} {Codec}{(_cap != null ? " + audio" : "")} -> {FilePath}");
        }
        private static int PcRate(Config cfg)
        {
            if (!cfg.RecordGameAudio && !cfg.RecordMic) return 0;
            int r = UnityEngine.AudioSettings.outputSampleRate; if (PcEncoder.Fits(r, out _) > 0) return r;
            Mod.Log.Warning($"Recording: no sound, this PC plays it at {r} Hz (set it to 48000 Hz in Windows)"); return 0;
        }
        private static int Same(Config cfg) => cfg.SmallVideos && !cfg.OwnBitrate ? 92 : 0; // measured: moving pictures as good as before at the same size, still ones 6 times smaller
        public static void GetReady(Config cfg, int w, int h, int fps, int kbps) { PcEncoder.Keep = Same(cfg); PcEncoder.Prepare(PhotoSaver.RecordFolder, w, h, fps, kbps * 1000, PcRate(cfg), PcRate(cfg) > 0 ? cfg.AudioBitrateKbps * 1000 : 0); }
        private void SoundPc(bool eos)
        {
            if (!_trim.Sound(_pcm, ref _pcmLen, _cap.Rate, eos)) return;
            int n = _pcmLen - _pcmLen % (2 * _pc.Every); if (n < 2 || (!eos && n < _cap.Rate / 50)) return; // at least 10 ms at a time
            _pc.Pieces(_pcm, n, _aFrames);
            Array.Copy(_pcm, n, _pcm, 0, _pcmLen - n); _pcmLen -= n; _aFrames += n / 2;
        }

        public string Codec { get; private set; } = "";

        private IntPtr CreateVideoEncoder(int fps, int bitrate, bool stream)
        {
            // Streams: H.264 only (what Twitch / YouTube / Kick take over RTMP), constant bitrate, the bitrate as set.
            var choices = stream ? new[] { ("video/avc", "H.264", bitrate) }
                                 : new[] { ("video/hevc", "HEVC", bitrate), ("video/avc", "H.264", (int)(bitrate * 1.6f)) };
            foreach (var (mime, name, br) in choices)
            {
                IntPtr fmt = Ndk.AMediaFormat_new(), codec = IntPtr.Zero;
                try
                {
                    Ndk.AMediaFormat_setString(fmt, "mime", mime);
                    Ndk.AMediaFormat_setInt32(fmt, "width", Width);
                    Ndk.AMediaFormat_setInt32(fmt, "height", Height);
                    Ndk.AMediaFormat_setInt32(fmt, "color-format", COLOR_FormatYUV420SemiPlanar);
                    Ndk.AMediaFormat_setInt32(fmt, "bitrate", br);
                    Ndk.AMediaFormat_setInt32(fmt, "frame-rate", fps);
                    Ndk.AMediaFormat_setInt32(fmt, "i-frame-interval", 2);
                    Ndk.AMediaFormat_setInt32(fmt, "color-standard", 2);
                    Ndk.AMediaFormat_setInt32(fmt, "color-range", 2);
                    Ndk.AMediaFormat_setInt32(fmt, "color-transfer", 3);
                    if (mime == "video/hevc") Ndk.AMediaFormat_setInt32(fmt, "profile", 1);
                    if (stream) Ndk.AMediaFormat_setInt32(fmt, "bitrate-mode", 2); // CBR: steady upload, what streaming sites expect
                    codec = Ndk.AMediaCodec_createEncoderByType(mime);
                    if (codec == IntPtr.Zero) continue;
                    if (Ndk.AMediaCodec_configure(codec, fmt, IntPtr.Zero, IntPtr.Zero, 1) != 0 || Ndk.AMediaCodec_start(codec) != 0)
                    {
                        Ndk.AMediaCodec_delete(codec);
                        Mod.Log.Msg($"Recording: {name} encoder unavailable, trying the next");
                        continue;
                    }
                    Codec = name;
                    Mod.Log.Msg($"Recording: {name} {Width}x{Height} @ {br / 1000} kbps, key frame every 2 s");
                    return codec;
                }
                finally { Ndk.AMediaFormat_delete(fmt); }
            }
            return IntPtr.Zero;
        }
        private static IntPtr CreateAudioEncoder(int rate, int bitrate)
        {
            IntPtr fmt = Ndk.AMediaFormat_new();
            try
            {
                Ndk.AMediaFormat_setString(fmt, "mime", "audio/mp4a-latm");
                Ndk.AMediaFormat_setInt32(fmt, "sample-rate", rate);
                Ndk.AMediaFormat_setInt32(fmt, "channel-count", 2);
                Ndk.AMediaFormat_setInt32(fmt, "bitrate", bitrate);
                Ndk.AMediaFormat_setInt32(fmt, "aac-profile", 2);
                Ndk.AMediaFormat_setInt32(fmt, "max-input-size", 16384);
                var codec = Ndk.AMediaCodec_createEncoderByType("audio/mp4a-latm");
                if (codec == IntPtr.Zero) return IntPtr.Zero;
                if (Ndk.AMediaCodec_configure(codec, fmt, IntPtr.Zero, IntPtr.Zero, 1) != 0 || Ndk.AMediaCodec_start(codec) != 0)
                {
                    Ndk.AMediaCodec_delete(codec);
                    return IntPtr.Zero;
                }
                return codec;
            }
            finally { Ndk.AMediaFormat_delete(fmt); }
        }

        // shotAt: when the frame's picture was taken (Time.unscaledTime). Every frame keeps its own time: rounded to thirtieths of a second,
        // like it was, half of them came too early or too late, and everything that moved stuttered.
        private double _clock = double.NaN;
        public unsafe void SubmitFrame(RenderTexture src, float shotAt, SceneData.Fly scene = null)
        {
            if (!Recording || src == null) { SceneData.Drop(scene); return; }
            if (_pending.Count >= (Plat.PC && _fps > 60 ? 12 : Stream == null && _fps > 30 ? 6 : 4)) { Interlocked.Increment(ref _dropped); SceneData.Drop(scene); return; }
            int frameBytes = _stride * _slice * 3 / 2;
            IntPtr buf = IntPtr.Zero;
            if (_worker != null && _directReadback)
            {
                buf = TakeBuffer(frameBytes, false);
                if (buf == IntPtr.Zero) { Interlocked.Increment(ref _dropped); SceneData.Drop(scene); return; }
            }
            Step(1, _yuvPass == 1 ? "first frame -> NV12 (4x packed)" : "first frame -> NV12");
            Graphics.Blit(src, _yuv, _yuvMat, _yuvPass);
            AsyncGPUReadbackRequest req;
            if (buf != IntPtr.Zero)
            {
                try
                {
                    var native = new AsyncRequestNativeArrayData { nativeArrayBuffer = buf, lengthInBytes = frameBytes };
                    req = AsyncGPUReadback.Request_Internal_Texture_1(_yuv, 0, &native);
                }
                catch (Exception e)
                {
                    ReturnBuffer(buf); buf = IntPtr.Zero; _directReadback = false;
                    Mod.Log.Warning("Recording: direct readback unavailable, using copy path: " + e.Message);
                    req = AsyncGPUReadback.Request(_yuv, 0, (Il2CppSystem.Action<AsyncGPUReadbackRequest>)null);
                }
            }
            else req = AsyncGPUReadback.Request(_yuv, 0, (Il2CppSystem.Action<AsyncGPUReadbackRequest>)null);
            long frameUs = 1_000_000L / Math.Max(1, _fps);
            long pts;
            if (Stream != null) { pts = (long)Math.Round((Time.realtimeSinceStartup - _t0) * 1_000_000.0 / frameUs) * frameUs; if (pts <= _lastPts) pts = _lastPts + frameUs; }
            else
            {
                double off = (double)Time.realtimeSinceStartup - Time.unscaledTime;
                if (double.IsNaN(_clock) || Math.Abs(off - _clock) > 0.5) _clock = off;
                pts = Math.Max(0L, (long)((shotAt + _clock - _t0) * 1_000_000.0));
                if (pts < _lastPts + 5000) pts = _lastPts + 5000;
            }
            _lastPts = pts;
            _pending.Enqueue((req, pts, scene, buf, buf != IntPtr.Zero ? frameBytes : 0));
        }

        // A stream runs already when it starts, only a video file has a first picture.
        private unsafe void Give(AsyncGPUReadbackRequest req, long pts, bool wait, SceneData.Fly scene, IntPtr buf, int bufBytes)
        {
            if (buf != IntPtr.Zero)
            {
                int size = req.layerDataSize > 0 ? Math.Min(req.layerDataSize, bufBytes) : bufBytes;
                if (Stream == null)
                {
                    bool began = _trim.Began;
                    if (!_trim.Take((byte*)buf, size, _stride, Width, Height, ref pts)) { ReturnBuffer(buf); SceneData.Drop(scene); return; }
                    if (!began) Mod.Log.Msg($"Recording: starts at the first good picture ({_trim.Skipped} left out, {_trim.ShiftUs / 1000} ms)");
                }
                SceneData.Time_(scene, pts);
                HandDirect(buf, size, pts);
                return;
            }
            IntPtr data = req.GetDataRaw(0); int rsize = req.layerDataSize;
            if (Stream == null)
            {
                bool began = _trim.Began;
                if (!_trim.Take((byte*)data, rsize, _stride, Width, Height, ref pts)) { SceneData.Drop(scene); return; }
                if (!began) Mod.Log.Msg($"Recording: starts at the first good picture ({_trim.Skipped} left out, {_trim.ShiftUs / 1000} ms)");
            }
            SceneData.Time_(scene, pts);
            Hand(data, rsize, pts, wait);
        }

        public void Tick()
        {
            if (!Recording) return;
            float tNow = Time.realtimeSinceStartup - _t0;
            if (tNow >= _nextBeat && _nextBeat <= 10f) { _nextBeat += 1f; Diag($"t={tNow:0.0}s frames={_frames} dropped={_dropped} pending={_pending.Count} audio={_aFrames} muxer={(_muxStarted ? "on" : "waiting")}"); }
            try
            {
                if (_workerError != null) throw _workerError;
                while (_pending.Count > 0)
                {
                    var (req, pts, scene, buf, bufBytes) = _pending.Peek();
                    if (!req.done) break;
                    _pending.Dequeue();
                    if (req.hasError)
                    {
                        ReturnBuffer(buf);
                        if (buf != IntPtr.Zero && _frames == 0 && _directReadback) { _directReadback = false; Mod.Log.Warning("Recording: direct readback errored, falling back to copy path"); }
                        Interlocked.Increment(ref _dropped); SceneData.Drop(scene); continue;
                    }
                    Step(2, $"first readback ({(buf != IntPtr.Zero ? bufBytes : req.layerDataSize)} bytes{(buf != IntPtr.Zero ? ", zero-copy" : "")}) -> encoder");
                    Give(req, pts, false, scene, buf, bufBytes);
                }
                if (_worker != null)
                {
                    if (_audio == IntPtr.Zero) return;
                    Step(16, "audio: mixing game sound + mic");
                    // Never wait for the other thread here: a turn that is skipped is made up for by the next one.
                    if (Monitor.TryEnter(_pcmLock)) try { _cap.Listen(); } finally { Monitor.Exit(_pcmLock); }
                    return; // the encoder's own thread does the rest, mixing included
                }
                Drain(_codec, true, false);
                if (_audio != IntPtr.Zero)
                {
                    Step(16, "audio: mixing game sound + mic");
                    _cap.Mix(ref _pcm, ref _pcmLen);
                    if (_pcmLen > 0) Step(4, $"first audio mixed ({_pcmLen / 2} frames)");
                    if (_pcmLen > 0) Step(32, "audio: feeding the AAC encoder");
                    FeedAudio(false);
                    Drain(_audio, false, false);
                    Step(128, "audio: first pump done");
                    if (_pcmLen >= 0 && (_step & 32) != 0) Step(64, "audio: encoder ok");
                }
            }
            catch (Exception e) { Mod.Log.Error("Recording error, stopping: " + e.Message); Diag("error: " + e); Stop(); }
        }

        private unsafe void Feed(IntPtr data, int size, long pts, uint flags)
        {
            if (_pc != null) { if (size > 0 && data != IntPtr.Zero) { _pc.Frame(data, size, Math.Max(0, pts)); _frames++; } return; }
            long idx = (long)Ndk.AMediaCodec_dequeueInputBuffer(_codec, flags == FLAG_END_OF_STREAM ? 50_000L : _worker != null ? 10_000L : 0L);
            if (idx < 0) { Interlocked.Increment(ref _dropped); return; }
            if (size > 0 && data != IntPtr.Zero)
            {
                var dst = Ndk.AMediaCodec_getInputBuffer(_codec, (UIntPtr)idx, out UIntPtr capU);
                long cap = (long)capU;
                if (dst == IntPtr.Zero || cap <= 0) { Ndk.AMediaCodec_queueInputBuffer(_codec, (UIntPtr)idx, 0, UIntPtr.Zero, (ulong)Math.Max(0, pts), 0); Interlocked.Increment(ref _dropped); return; }
                int n = (int)Math.Min(size, cap);
                Buffer.MemoryCopy((void*)data, (void*)dst, cap, n);
                if (Stream != null) StreamWatermark.Apply((byte*)dst, n, Width, Height, _stride, _slice);
                size = n;
                _frames++;
            }
            else size = 0;
            Ok(Ndk.AMediaCodec_queueInputBuffer(_codec, (UIntPtr)idx, 0, (UIntPtr)size, (ulong)Math.Max(0, pts), flags), "queueInputBuffer");
        }

        private unsafe void FeedAudio(bool eos)
        {
            if (_aEosQueued) return;
            if (_pc != null) { SoundPc(eos); if (eos) _aEosQueued = _aEos = true; return; }
            int rate = _cap.Rate;
            if (Stream == null && !_trim.Sound(_pcm, ref _pcmLen, rate, eos)) return;
            for (int guard = 0; guard < 16 && (_pcmLen > 0 || eos); guard++)
            {
                long idx = (long)Ndk.AMediaCodec_dequeueInputBuffer(_audio, eos ? 50_000L : 0L);
                if (idx < 0) return;
                var dst = Ndk.AMediaCodec_getInputBuffer(_audio, (UIntPtr)idx, out UIntPtr capU);
                int capShorts = (int)Math.Min((long)capU / 2, int.MaxValue) & ~1;
                int n = Math.Min(_pcmLen, capShorts);
                ulong pts = (ulong)(_aFrames * 1_000_000L / rate);
                bool last = eos && n == _pcmLen;
                if (n > 0 && dst != IntPtr.Zero)
                {
                    fixed (short* src = _pcm) Buffer.MemoryCopy(src, (void*)dst, (long)capU, n * 2L);
                    Array.Copy(_pcm, n, _pcm, 0, _pcmLen - n);
                    _pcmLen -= n;
                    _aFrames += n / 2;
                }
                Ok(Ndk.AMediaCodec_queueInputBuffer(_audio, (UIntPtr)idx, 0, (UIntPtr)(n * 2), pts, last ? FLAG_END_OF_STREAM : 0), "audio queueInputBuffer");
                if (last) { _aEosQueued = true; return; }
            }
        }

        private void Drain(IntPtr codec, bool video, bool untilEos)
        {
            if (_pc != null) return; // Windows does this part by itself
            for (int guard = 0; guard < (untilEos ? 300 : 32); guard++)
            {
                long o = (long)Ndk.AMediaCodec_dequeueOutputBuffer(codec, out var info, untilEos ? 10_000L : 0L);
                if (o == INFO_TRY_AGAIN_LATER) { if (untilEos) continue; return; }
                if (o == INFO_OUTPUT_FORMAT_CHANGED && Stream != null)
                {
                    // Codec config can arrive here (csd-0 / csd-1) instead of as a codec-config buffer.
                    var f = Ndk.AMediaCodec_getOutputFormat(codec);
                    try
                    {
                        if (video && !_vCfg)
                        {
                            var a = Csd(f, "csd-0"); var b = Csd(f, "csd-1");
                            if (a != null && b != null) { var all = new byte[a.Length + b.Length]; Buffer.BlockCopy(a, 0, all, 0, a.Length); Buffer.BlockCopy(b, 0, all, a.Length, b.Length); Stream.VideoConfig(all); _vCfg = true; }
                        }
                        else if (!video && !_aCfg) { var a = Csd(f, "csd-0"); if (a != null) { Stream.AudioConfig(a); _aCfg = true; } }
                    }
                    finally { Ndk.AMediaFormat_delete(f); }
                    continue;
                }
                if (o == INFO_OUTPUT_FORMAT_CHANGED)
                {
                    var f = Ndk.AMediaCodec_getOutputFormat(codec);
                    long t = (long)Ndk.AMediaMuxer_addTrack(_muxer, f);
                    Ndk.AMediaFormat_delete(f);
                    if (t < 0) throw new Exception("muxer addTrack failed");
                    if (video) _vTrack = t; else _aTrack = t;
                    TryStartMuxer();
                    continue;
                }
                if (o < 0) continue;
                if (Stream != null)
                {
                    if (info.size > 0)
                    {
                        var buf = Ndk.AMediaCodec_getOutputBuffer(codec, (UIntPtr)o, out _);
                        if (buf != IntPtr.Zero)
                        {
                            if ((info.flags & FLAG_CODEC_CONFIG) != 0)
                            {
                                var cfgBytes = new byte[info.size]; // rare: once per encoder start
                                Marshal.Copy(IntPtr.Add(buf, info.offset), cfgBytes, 0, info.size);
                                if (video) { Stream.VideoConfig(cfgBytes); _vCfg = true; } else { Stream.AudioConfig(cfgBytes); _aCfg = true; }
                            }
                            else
                            {
                                // One reusable scratch buffer; the stream copies what it needs into pooled packets.
                                if (_scratch == null || _scratch.Length < info.size) _scratch = new byte[Math.Max(info.size, 64 * 1024) * 2];
                                Marshal.Copy(IntPtr.Add(buf, info.offset), _scratch, 0, info.size);
                                if (video) Stream.Video(_scratch, info.size, info.presentationTimeUs, (info.flags & FLAG_KEY_FRAME) != 0);
                                else Stream.Audio(_scratch, info.size, info.presentationTimeUs);
                            }
                        }
                    }
                }
                else if ((info.flags & FLAG_CODEC_CONFIG) == 0 && info.size > 0)
                {
                    var buf = Ndk.AMediaCodec_getOutputBuffer(codec, (UIntPtr)o, out _);
                    if (buf != IntPtr.Zero) Write(video, buf, info);
                }
                Ndk.AMediaCodec_releaseOutputBuffer(codec, (UIntPtr)o, false);
                if ((info.flags & FLAG_END_OF_STREAM) != 0) { if (video) _vEos = true; else _aEos = true; return; }
            }
        }

        private void TryStartMuxer()
        {
            if (_pc != null || _muxer == IntPtr.Zero || _muxStarted || _vTrack < 0 || (_audio != IntPtr.Zero && _aTrack < 0)) return;
            Ok(Ndk.AMediaMuxer_start(_muxer), "muxer start");
            _muxStarted = true;
            Step(8, "muxer started");
            foreach (var (video, data, info) in _early) WriteBytes(video, data, info);
            _early.Clear();
        }

        private unsafe void Write(bool video, IntPtr buf, BufferInfo info)
        {
            if (_muxStarted) { Ndk.AMediaMuxer_writeSampleData(_muxer, (UIntPtr)(video ? _vTrack : _aTrack), buf, ref info); return; }
            if (_early.Count > 600) return;
            var data = new byte[info.size];
            Marshal.Copy(IntPtr.Add(buf, info.offset), data, 0, info.size);
            info.offset = 0;
            _early.Add((video, data, info));
        }

        private unsafe void WriteBytes(bool video, byte[] data, BufferInfo info)
        {
            fixed (byte* p = data) Ndk.AMediaMuxer_writeSampleData(_muxer, (UIntPtr)(video ? _vTrack : _aTrack), (IntPtr)p, ref info);
        }

        // Level change while live: stop and free the encoders, but keep the stream connection open and hand it back.
        public RtmpClient DetachStream()
        {
            if (!Recording || Stream == null) return null;
            if (_pending.Count > 0) { try { AsyncGPUReadback.WaitAllRequests(); } catch { } _pending.Clear(); }
            StopWorker();
            var s = Stream;
            Stream = null; // so Release() doesn't hang up
            Recording = false;
            s.Park();
            Mod.Log.Msg($"Stream: encoders stopped for the level change ({_frames} frames so far), connection kept open");
            Release();
            return s;
        }

        public string Stop()
        {
            if (!Recording) return null;
            if (Stream != null)
            {
                // Livestream: nothing to save; just stop the encoders and hang up.
                Recording = false;
                var st = Stream;
                Mod.Log.Msg($"Stream stopped ({_frames} frames, {_dropped} dropped here, {st.Dropped} dropped for bandwidth, {st.BytesSent / 1048576f:0.0} MB sent)");
                Diag("stream stopped");
                Release();
                return null;
            }
            Recording = false;
            string file = FilePath;
            try
            {
                AsyncGPUReadback.WaitAllRequests();
                while (_pending.Count > 0)
                {
                    var (req, pts, scene, buf, bufBytes) = _pending.Dequeue();
                    if (req.done && !req.hasError) Give(req, pts, true, scene, buf, bufBytes); else { ReturnBuffer(buf); SceneData.Drop(scene); }
                }
                if (!StopWorker()) throw new Exception("the encoder stopped answering");
                long end = Math.Max(0L, (long)((Time.realtimeSinceStartup - _t0) * 1_000_000.0) - _trim.ShiftUs);
                Feed(IntPtr.Zero, 0, end, FLAG_END_OF_STREAM);
                if (_audio != IntPtr.Zero)
                {
                    _cap.Mix(ref _pcm, ref _pcmLen);
                    _cap.Stop();
                    for (int i = 0; i < 20 && !_aEos; i++) { FeedAudio(true); Drain(_audio, false, false); if (_pcmLen == 0) break; }
                    FeedAudio(true);
                }
                Drain(_codec, true, true);
                if (_audio != IntPtr.Zero) Drain(_audio, false, true);
                TryStartMuxer();
                if (_pc != null) { if (_frames == 0) { _pc.Drop(); file = null; } else if (!_pc.Finish(Rotation)) file = null; }
                else if (_muxStarted) Ok(Ndk.AMediaMuxer_stop(_muxer), "muxer stop");
                else file = null;
                Mod.Log.Msg(file != null ? $"Saved video {file} ({_frames} frames, {_dropped} dropped{(_audio != IntPtr.Zero ? $", {_aFrames / (float)Math.Max(1, _cap?.Rate ?? 1):0.0}s audio" : "")})" : "Recording produced no frames");
            }
            catch (Exception e) { Mod.Log.Error("Recording stop error: " + e.Message); file = null; }
            Diag(file != null ? $"saved {_frames} frames" : "stopped without a file");
            Release();
            ClearMarker();
            if (file == null) try { if (File.Exists(FilePath)) File.Delete(FilePath); } catch { }
            return file;
        }

        private void Release()
        {
            Recording = false;
            if (_pending.Count > 0) { try { AsyncGPUReadback.WaitAllRequests(); } catch { } }
            _pending.Clear();
            StopWorker();
            _early.Clear();
            try { Stream?.Dispose(); } catch { }
            Stream = null;
            try { _cap?.Stop(); } catch { }
            _cap = null;
            if (_pc != null) { _pc.Drop(); _pc = null; _audio = IntPtr.Zero; }
            try { if (_muxer != IntPtr.Zero) Ndk.AMediaMuxer_delete(_muxer); } catch { }
            try { if (_codec != IntPtr.Zero) { Ndk.AMediaCodec_stop(_codec); Ndk.AMediaCodec_delete(_codec); } } catch { }
            try { if (_audio != IntPtr.Zero) { Ndk.AMediaCodec_stop(_audio); Ndk.AMediaCodec_delete(_audio); } } catch { }
            _muxer = _codec = _audio = IntPtr.Zero;
            try { _file?.Dispose(); } catch { }
            _file = null;
            if (_yuv != null) { _yuv.Release(); UnityEngine.Object.Destroy(_yuv); _yuv = null; }
            if (_yuvMat != null) { UnityEngine.Object.Destroy(_yuvMat); _yuvMat = null; }
        }

        private static void Ok(int status, string where)
        {
            if (status != 0) throw new Exception($"{where} failed ({status})");
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BufferInfo { public int offset; public int size; public long presentationTimeUs; public uint flags; }

        private static class Ndk
        {
            private const string Lib = "libmediandk.so";
            [DllImport(Lib)] public static extern IntPtr AMediaFormat_new();
            [DllImport(Lib)] public static extern int AMediaFormat_delete(IntPtr fmt);
            [DllImport(Lib)] public static extern void AMediaFormat_setInt32(IntPtr fmt, [MarshalAs(UnmanagedType.LPStr)] string name, int value);
            [DllImport(Lib)] public static extern void AMediaFormat_setString(IntPtr fmt, [MarshalAs(UnmanagedType.LPStr)] string name, [MarshalAs(UnmanagedType.LPStr)] string value);
            [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool AMediaFormat_getInt32(IntPtr fmt, [MarshalAs(UnmanagedType.LPStr)] string name, out int value);
            [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool AMediaFormat_getBuffer(IntPtr fmt, [MarshalAs(UnmanagedType.LPStr)] string name, out IntPtr data, out UIntPtr size);

            [DllImport(Lib)] public static extern IntPtr AMediaCodec_createEncoderByType([MarshalAs(UnmanagedType.LPStr)] string mime);
            [DllImport(Lib)] public static extern int AMediaCodec_configure(IntPtr codec, IntPtr format, IntPtr surface, IntPtr crypto, uint flags);
            [DllImport(Lib)] public static extern int AMediaCodec_start(IntPtr codec);
            [DllImport(Lib)] public static extern int AMediaCodec_stop(IntPtr codec);
            [DllImport(Lib)] public static extern int AMediaCodec_delete(IntPtr codec);
            [DllImport(Lib)] public static extern IntPtr AMediaCodec_dequeueInputBuffer(IntPtr codec, long timeoutUs);
            [DllImport(Lib)] public static extern IntPtr AMediaCodec_getInputBuffer(IntPtr codec, UIntPtr idx, out UIntPtr outSize);
            [DllImport(Lib)] public static extern int AMediaCodec_queueInputBuffer(IntPtr codec, UIntPtr idx, long offset, UIntPtr size, ulong timeUs, uint flags);
            [DllImport(Lib)] public static extern IntPtr AMediaCodec_dequeueOutputBuffer(IntPtr codec, out BufferInfo info, long timeoutUs);
            [DllImport(Lib)] public static extern IntPtr AMediaCodec_getOutputBuffer(IntPtr codec, UIntPtr idx, out UIntPtr outSize);
            [DllImport(Lib)] public static extern IntPtr AMediaCodec_getOutputFormat(IntPtr codec);
            [DllImport(Lib)] public static extern IntPtr AMediaCodec_getInputFormat(IntPtr codec);
            [DllImport(Lib)] public static extern int AMediaCodec_releaseOutputBuffer(IntPtr codec, UIntPtr idx, [MarshalAs(UnmanagedType.U1)] bool render);

            [DllImport(Lib)] public static extern IntPtr AMediaMuxer_new(int fd, int format);
            [DllImport(Lib)] public static extern int AMediaMuxer_delete(IntPtr muxer);
            [DllImport(Lib)] public static extern IntPtr AMediaMuxer_addTrack(IntPtr muxer, IntPtr format);
            [DllImport(Lib)] public static extern int AMediaMuxer_start(IntPtr muxer);
            [DllImport(Lib)] public static extern int AMediaMuxer_setOrientationHint(IntPtr muxer, int degrees);
            [DllImport(Lib)] public static extern int AMediaMuxer_stop(IntPtr muxer);
            [DllImport(Lib)] public static extern int AMediaMuxer_writeSampleData(IntPtr muxer, UIntPtr trackIdx, IntPtr data, ref BufferInfo info);
        }
    }
}
