using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace QuestShade
{
    // 1080p videos are recorded at 720p while you play (much less work for the headset) and made 1080p here, after you stop.
    // One background thread, low priority: decode the 720p file, upscale every frame (Snapdragon GSR 1), encode it again at
    // 1080p and copy the sound across. Anything goes wrong and the 720p video is saved instead, so a take is never lost.
    internal static class VideoUpscaler
    {
        private readonly struct Job
        {
            public readonly string File; public readonly int W, H, Kbps, Fps;
            public Job(string f, int w, int h, int kbps, int fps) { File = f; W = w; H = h; Kbps = kbps; Fps = fps; }
        }

        private static readonly ConcurrentQueue<Job> _jobs = new ConcurrentQueue<Job>();
        private static int _running;
        // Set while the camera records or streams: the upscale waits so it never competes with a live take.
        public static volatile bool Hold;
        public static bool Busy => Volatile.Read(ref _running) > 0 || !_jobs.IsEmpty;
        public const string PartExt = ".upscaling";

        public static void Queue(string file, int w, int h, int kbps, int fps)
        {
            if (string.IsNullOrEmpty(file)) return;
            _jobs.Enqueue(new Job(file, w & ~15, h & ~1, kbps, Math.Max(1, fps)));
            if (Interlocked.CompareExchange(ref _running, 1, 0) != 0) return;
            new Thread(Run) { IsBackground = true, Name = "QuestShade upscale", Priority = ThreadPriority.BelowNormal }.Start();
        }

        private static void Run()
        {
            try
            {
                while (_jobs.TryDequeue(out var job))
                {
                    string done = job.File;
                    try { done = Process(job) ?? job.File; }
                    catch (Exception e) { Mod.Log.Warning("Upscale failed, saving the 720p video instead (" + e.Message + ")"); }
                    PhotoSaver.PublishVideo(done);
                }
            }
            finally
            {
                Volatile.Write(ref _running, 0);
                if (!_jobs.IsEmpty && Interlocked.CompareExchange(ref _running, 1, 0) == 0)
                    new Thread(Run) { IsBackground = true, Name = "QuestShade upscale", Priority = ThreadPriority.BelowNormal }.Start();
            }
        }

        private const int COLOR_NV12 = 21, COLOR_I420 = 19, COLOR_QCOM_NV12 = 0x7FA30C04;
        private const uint FLAG_KEY = 1, FLAG_CONFIG = 2, FLAG_EOS = 4;
        private const long TRY_LATER = -1, FORMAT_CHANGED = -2;

        // Returns the upscaled file, or null to keep the original.
        private static unsafe string Process(Job job)
        {
            var t0 = DateTime.UtcNow;
            string src = job.File, part = job.File + PartExt;
            IntPtr aFmt = IntPtr.Zero, vEx = IntPtr.Zero, aEx = IntPtr.Zero, dec = IntPtr.Zero, enc = IntPtr.Zero, mux = IntPtr.Zero, aBuf = IntPtr.Zero;
            FileStream inV = null, inA = null, outF = null;
            bool ok = false, muxStarted = false;
            int frames = 0;
            try
            {
                inV = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                vEx = N.AMediaExtractor_new();
                if (N.AMediaExtractor_setDataSourceFd(vEx, (int)inV.SafeFileHandle.DangerousGetHandle(), 0, inV.Length) != 0) throw new Exception("can't read the video");
                int vTrack = -1, aTrack = -1, rotation = 0, sw = 0, sh = 0;
                string vMime = null;
                long tracks = (long)N.AMediaExtractor_getTrackCount(vEx);
                for (int i = 0; i < tracks; i++)
                {
                    var f = N.AMediaExtractor_getTrackFormat(vEx, (UIntPtr)i);
                    string mime = Str(f, "mime") ?? "";
                    if (vTrack < 0 && mime.StartsWith("video/"))
                    {
                        vTrack = i; vMime = mime;
                        N.AMediaFormat_getInt32(f, "width", out sw); N.AMediaFormat_getInt32(f, "height", out sh);
                        N.AMediaFormat_getInt32(f, "rotation-degrees", out rotation);
                        N.AMediaFormat_delete(f);
                    }
                    else if (aTrack < 0 && mime.StartsWith("audio/")) { aTrack = i; aFmt = f; }
                    else N.AMediaFormat_delete(f);
                }
                if (vTrack < 0 || sw <= 0 || sh <= 0) throw new Exception("no video track");
                if (sw >= job.W - 1) return null; // already big enough
                N.AMediaExtractor_selectTrack(vEx, (UIntPtr)vTrack);
                Mod.Log.Msg($"Upscale: {Path.GetFileName(src)} {sw}x{sh} -> {job.W}x{job.H} started in the background");

                // Decoder: ask for plain NV12 so the frames can be read directly.
                var dFmt = N.AMediaExtractor_getTrackFormat(vEx, (UIntPtr)vTrack);
                N.AMediaFormat_setInt32(dFmt, "color-format", COLOR_NV12);
                dec = N.AMediaCodec_createDecoderByType(vMime);
                if (dec == IntPtr.Zero) { N.AMediaFormat_delete(dFmt); throw new Exception("no decoder for " + vMime); }
                int st = N.AMediaCodec_configure(dec, dFmt, IntPtr.Zero, IntPtr.Zero, 0);
                N.AMediaFormat_delete(dFmt);
                if (st != 0 || N.AMediaCodec_start(dec) != 0) throw new Exception("decoder start failed (" + st + ")");

                enc = CreateEncoder(job.W, job.H, job.Kbps * 1000, job.Fps);
                if (enc == IntPtr.Zero) throw new Exception("no encoder");
                int eStride = 0, eSlice = 0;
                var inFmt = N.AMediaCodec_getInputFormat(enc);
                if (inFmt != IntPtr.Zero) { N.AMediaFormat_getInt32(inFmt, "stride", out eStride); N.AMediaFormat_getInt32(inFmt, "slice-height", out eSlice); N.AMediaFormat_delete(inFmt); }
                if (eStride < job.W) eStride = (job.W + 127) & ~127;
                if (eSlice < job.H) eSlice = (job.H + 31) & ~31;

                outF = new FileStream(part, FileMode.Create, FileAccess.ReadWrite, FileShare.Read);
                mux = N.AMediaMuxer_new((int)outF.SafeFileHandle.DangerousGetHandle(), 0);
                if (mux == IntPtr.Zero) throw new Exception("muxer create failed");
                if (rotation != 0) N.AMediaMuxer_setOrientationHint(mux, rotation);

                if (aTrack >= 0)
                {
                    inA = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    aEx = N.AMediaExtractor_new();
                    if (N.AMediaExtractor_setDataSourceFd(aEx, (int)inA.SafeFileHandle.DangerousGetHandle(), 0, inA.Length) != 0) { N.AMediaExtractor_delete(aEx); aEx = IntPtr.Zero; }
                    else { N.AMediaExtractor_selectTrack(aEx, (UIntPtr)aTrack); aBuf = Marshal.AllocHGlobal(256 * 1024); }
                }
                long muxV = -1, muxA = -1;
                bool aDone = aEx == IntPtr.Zero;

                // Source frame layout, known once the decoder says so.
                int color = -1, sStride = 0, sSlice = 0, cl = 0, ct = 0, fw = sw, fh = sh;
                Taps tcx = null, tcy = null; GsrMap gx = null, gy = null;
                short[] tmp = null;

                bool inEos = false, decEos = false, encEos = false;
                var lastProgress = DateTime.UtcNow;

                void WriteAudioUpTo(long pts)
                {
                    while (!aDone && muxStarted)
                    {
                        long t = N.AMediaExtractor_getSampleTime(aEx);
                        if (t < 0) { aDone = true; return; }
                        if (pts >= 0 && t > pts) return;
                        long n = (long)N.AMediaExtractor_readSampleData(aEx, aBuf, (UIntPtr)(256 * 1024));
                        if (n < 0) { aDone = true; return; }
                        var info = new BufferInfo { offset = 0, size = (int)n, presentationTimeUs = t, flags = FLAG_KEY };
                        N.AMediaMuxer_writeSampleData(mux, (UIntPtr)muxA, aBuf, ref info);
                        if (!N.AMediaExtractor_advance(aEx)) aDone = true;
                    }
                }

                void DrainEncoder(long timeoutUs)
                {
                    for (int g = 0; g < 64; g++)
                    {
                        long o = (long)N.AMediaCodec_dequeueOutputBuffer(enc, out var info, timeoutUs);
                        if (o == TRY_LATER) return;
                        if (o == FORMAT_CHANGED)
                        {
                            var f = N.AMediaCodec_getOutputFormat(enc);
                            muxV = (long)N.AMediaMuxer_addTrack(mux, f);
                            N.AMediaFormat_delete(f);
                            if (muxV < 0) throw new Exception("muxer video track failed");
                            if (!aDone) { muxA = (long)N.AMediaMuxer_addTrack(mux, aFmt); if (muxA < 0) aDone = true; }
                            if (N.AMediaMuxer_start(mux) != 0) throw new Exception("muxer start failed");
                            muxStarted = true;
                            continue;
                        }
                        if (o < 0) continue;
                        if ((info.flags & FLAG_CONFIG) == 0 && info.size > 0 && muxStarted)
                        {
                            var buf = N.AMediaCodec_getOutputBuffer(enc, (UIntPtr)o, out _);
                            if (buf != IntPtr.Zero)
                            {
                                WriteAudioUpTo(info.presentationTimeUs);
                                N.AMediaMuxer_writeSampleData(mux, (UIntPtr)muxV, buf, ref info);
                                lastProgress = DateTime.UtcNow;
                            }
                        }
                        N.AMediaCodec_releaseOutputBuffer(enc, (UIntPtr)o, false);
                        if ((info.flags & FLAG_EOS) != 0) { encEos = true; return; }
                    }
                }

                while (!encEos)
                {
                    if (Hold) { while (Hold) Thread.Sleep(250); lastProgress = DateTime.UtcNow; } // a new recording or stream is running: wait for it
                    if ((DateTime.UtcNow - lastProgress).TotalSeconds > 20) throw new Exception("stalled");
                    if ((DateTime.UtcNow - t0).TotalMinutes > 30) throw new Exception("took too long");

                    if (!inEos)
                    {
                        long idx = (long)N.AMediaCodec_dequeueInputBuffer(dec, 5000);
                        if (idx >= 0)
                        {
                            var ib = N.AMediaCodec_getInputBuffer(dec, (UIntPtr)idx, out var icap);
                            long n = ib == IntPtr.Zero ? -1 : (long)N.AMediaExtractor_readSampleData(vEx, ib, icap);
                            if (n < 0) { N.AMediaCodec_queueInputBuffer(dec, (UIntPtr)idx, 0, UIntPtr.Zero, 0, FLAG_EOS); inEos = true; }
                            else
                            {
                                long t = N.AMediaExtractor_getSampleTime(vEx);
                                N.AMediaCodec_queueInputBuffer(dec, (UIntPtr)idx, 0, (UIntPtr)n, (ulong)Math.Max(0, t), 0);
                                N.AMediaExtractor_advance(vEx);
                            }
                        }
                    }

                    if (!decEos)
                    {
                        long o = (long)N.AMediaCodec_dequeueOutputBuffer(dec, out var info, 5000);
                        if (o == FORMAT_CHANGED)
                        {
                            var f = N.AMediaCodec_getOutputFormat(dec);
                            N.AMediaFormat_getInt32(f, "color-format", out color);
                            N.AMediaFormat_getInt32(f, "width", out var w); N.AMediaFormat_getInt32(f, "height", out var h);
                            if (!N.AMediaFormat_getInt32(f, "stride", out sStride) || sStride < w) sStride = w;
                            if (!N.AMediaFormat_getInt32(f, "slice-height", out sSlice) || sSlice < h) sSlice = color == COLOR_QCOM_NV12 ? (h + 31) & ~31 : h;
                            cl = ct = 0; fw = w; fh = h;
                            if (N.AMediaFormat_getInt32(f, "crop-left", out var l) && N.AMediaFormat_getInt32(f, "crop-right", out var r) && r >= l) { cl = l; fw = r - l + 1; }
                            if (N.AMediaFormat_getInt32(f, "crop-top", out var tp) && N.AMediaFormat_getInt32(f, "crop-bottom", out var b) && b >= tp) { ct = tp; fh = b - tp + 1; }
                            N.AMediaFormat_delete(f);
                            Mod.Log.Msg($"Upscale: decoder gives colour format 0x{color:X} {w}x{h} (stride {sStride}, rows {sSlice}, picture {fw}x{fh})");
                            if (color != COLOR_NV12 && color != COLOR_QCOM_NV12 && color != COLOR_I420) throw new Exception($"unknown frame layout 0x{color:X}");
                            fw &= ~1; fh &= ~1;
                            gx = new GsrMap(fw, job.W); gy = new GsrMap(fh, job.H); tcx = new Taps(fw / 2, job.W / 2); tcy = new Taps(fh / 2, job.H / 2);
                            tmp = new short[(fh / 2) * (job.W / 2)];
                        }
                        else if (o >= 0)
                        {
                            if (info.size > 0 && gx != null)
                            {
                                var sb = N.AMediaCodec_getOutputBuffer(dec, (UIntPtr)o, out var sCapU);
                                long sCap = (long)sCapU;
                                long ySize = (long)sStride * sSlice;
                                long need = color == COLOR_I420 ? ySize + 2L * (sStride / 2) * (sSlice / 2) : ySize + (long)sStride * (sSlice / 2);
                                if (sb == IntPtr.Zero || sCap < need - sStride) throw new Exception($"frame buffer too small ({sCap} < {need})");
                                byte* s = (byte*)sb + info.offset;

                                long ei = -1;
                                for (int g = 0; g < 200 && ei < 0; g++) { ei = (long)N.AMediaCodec_dequeueInputBuffer(enc, 10000); if (ei < 0) DrainEncoder(0); }
                                if (ei < 0) throw new Exception("encoder stuck");
                                var db = N.AMediaCodec_getInputBuffer(enc, (UIntPtr)ei, out var dCapU);
                                long dNeed = (long)eStride * eSlice + (long)eStride * (job.H / 2);
                                if (db == IntPtr.Zero || (long)dCapU < dNeed - eStride) throw new Exception($"encoder buffer too small ({(long)dCapU} < {dNeed})");
                                byte* d = (byte*)db;
                                fixed (short* tp = tmp)
                                {
                                    // Y: Snapdragon GSR 1. Colour (UV): sharp Catmull-Rom (GSR 1 leaves colour at its plain sample).
                                    Gsr1(s + (long)ct * sStride + cl, sStride, gx, gy, d, eStride);
                                    byte* dUV = d + (long)eStride * eSlice;
                                    if (color == COLOR_I420)
                                    {
                                        int cs = sStride / 2;
                                        byte* u = s + ySize + (long)(ct / 2) * cs + cl / 2;
                                        byte* v = s + ySize + (long)cs * (sSlice / 2) + (long)(ct / 2) * cs + cl / 2;
                                        Plane(u, cs, 1, fh / 2, tcx, tcy, dUV, eStride, 2, job.H / 2, tp);
                                        Plane(v, cs, 1, fh / 2, tcx, tcy, dUV + 1, eStride, 2, job.H / 2, tp);
                                    }
                                    else
                                    {
                                        byte* uv = s + ySize + (long)(ct / 2) * sStride + (cl & ~1);
                                        Plane(uv, sStride, 2, fh / 2, tcx, tcy, dUV, eStride, 2, job.H / 2, tp);
                                        Plane(uv + 1, sStride, 2, fh / 2, tcx, tcy, dUV + 1, eStride, 2, job.H / 2, tp);
                                    }
                                }
                                int size = (int)Math.Min((long)dCapU, dNeed);
                                N.AMediaCodec_queueInputBuffer(enc, (UIntPtr)ei, 0, (UIntPtr)size, (ulong)Math.Max(0, info.presentationTimeUs), 0);
                                frames++; lastProgress = DateTime.UtcNow;
                            }
                            N.AMediaCodec_releaseOutputBuffer(dec, (UIntPtr)o, false);
                            if ((info.flags & FLAG_EOS) != 0)
                            {
                                decEos = true;
                                long ei = -1;
                                for (int g = 0; g < 200 && ei < 0; g++) { ei = (long)N.AMediaCodec_dequeueInputBuffer(enc, 10000); if (ei < 0) DrainEncoder(0); }
                                if (ei >= 0) N.AMediaCodec_queueInputBuffer(enc, (UIntPtr)ei, 0, UIntPtr.Zero, 0, FLAG_EOS);
                                else throw new Exception("encoder stuck at the end");
                            }
                        }
                    }
                    DrainEncoder(decEos ? 10000 : 0);
                }
                WriteAudioUpTo(-1);
                if (!muxStarted || frames == 0) throw new Exception("no frames came out");
                if (N.AMediaMuxer_stop(mux) != 0) throw new Exception("muxer stop failed");
                ok = true;
                Mod.Log.Msg($"Upscale: done, {frames} frames in {(DateTime.UtcNow - t0).TotalSeconds:0}s");
            }
            finally
            {
                try { if (mux != IntPtr.Zero) N.AMediaMuxer_delete(mux); } catch { }
                try { if (dec != IntPtr.Zero) { N.AMediaCodec_stop(dec); N.AMediaCodec_delete(dec); } } catch { }
                try { if (enc != IntPtr.Zero) { N.AMediaCodec_stop(enc); N.AMediaCodec_delete(enc); } } catch { }
                try { if (vEx != IntPtr.Zero) N.AMediaExtractor_delete(vEx); } catch { }
                try { if (aFmt != IntPtr.Zero) N.AMediaFormat_delete(aFmt); } catch { }
                try { if (aEx != IntPtr.Zero) N.AMediaExtractor_delete(aEx); } catch { }
                if (aBuf != IntPtr.Zero) Marshal.FreeHGlobal(aBuf);
                try { inV?.Dispose(); } catch { }
                try { inA?.Dispose(); } catch { }
                try { outF?.Dispose(); } catch { }
                if (!ok) try { if (File.Exists(part)) File.Delete(part); } catch { }
            }
            // Swap the files: the 1080p one takes the original's name.
            try { File.Delete(src); File.Move(part, src); return src; }
            catch (Exception e) { Mod.Log.Warning("Upscale: couldn't replace the 720p file (" + e.Message + ")"); return File.Exists(src) ? src : part; }
        }

        private static IntPtr CreateEncoder(int w, int h, int bitrate, int fps)
        {
            foreach (var (mime, br) in new[] { ("video/hevc", bitrate), ("video/avc", (int)(bitrate * 1.6f)) })
            {
                IntPtr fmt = N.AMediaFormat_new();
                try
                {
                    N.AMediaFormat_setString(fmt, "mime", mime);
                    N.AMediaFormat_setInt32(fmt, "width", w);
                    N.AMediaFormat_setInt32(fmt, "height", h);
                    N.AMediaFormat_setInt32(fmt, "color-format", COLOR_NV12);
                    N.AMediaFormat_setInt32(fmt, "bitrate", br);
                    N.AMediaFormat_setInt32(fmt, "frame-rate", fps);
                    N.AMediaFormat_setInt32(fmt, "i-frame-interval", 2);
                    N.AMediaFormat_setInt32(fmt, "color-standard", 2);
                    N.AMediaFormat_setInt32(fmt, "color-range", 2);
                    N.AMediaFormat_setInt32(fmt, "color-transfer", 3);
                    if (mime == "video/hevc") N.AMediaFormat_setInt32(fmt, "profile", 1);
                    var codec = N.AMediaCodec_createEncoderByType(mime);
                    if (codec == IntPtr.Zero) continue;
                    if (N.AMediaCodec_configure(codec, fmt, IntPtr.Zero, IntPtr.Zero, 1) != 0 || N.AMediaCodec_start(codec) != 0) { N.AMediaCodec_delete(codec); continue; }
                    return codec;
                }
                finally { N.AMediaFormat_delete(fmt); }
            }
            return IntPtr.Zero;
        }

        // ---- Snapdragon Game Super Resolution 1 ----
        // Ported from Qualcomm's sgsr1_shader_mobile_edge_direction.frag (UseEdgeDirection on, EdgeThreshold 8/255,
        // EdgeSharpness 2): https://github.com/SnapdragonStudios/snapdragon-gsr
        // Copyright (c) 2025, Qualcomm Innovation Center, Inc. All rights reserved. SPDX-License-Identifier: BSD-3-Clause.
        // Run on the brightness plane (the shader's "RGBY" mode): GSR 1 adds the same change to R, G and B, which is a change to Y only.
        internal sealed class GsrMap
        {
            public readonly int Dst;
            public readonly int[] A0, A1, A2, A3; // source pixels a-1, a, a+1, a+2 (clamped)
            public readonly float[] F;           // how far past pixel a the output pixel sits
            public GsrMap(int n, int m)
            {
                Dst = m; A0 = new int[m]; A1 = new int[m]; A2 = new int[m]; A3 = new int[m]; F = new float[m];
                for (int d = 0; d < m; d++)
                {
                    double p = (d + 0.5) * n / m - 0.5;
                    int a = (int)Math.Floor(p); F[d] = (float)(p - a);
                    A0[d] = Math.Clamp(a - 1, 0, n - 1); A1[d] = Math.Clamp(a, 0, n - 1); A2[d] = Math.Clamp(a + 1, 0, n - 1); A3[d] = Math.Clamp(a + 2, 0, n - 1);
                }
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static void Wy(float dx, float dy, float c, float std, float dirX, float dirY, ref float sw, ref float swc)
        {
            float edgeDis = dx * dirY + dy * dirX;
            float x = (dx * dx + dy * dy) + edgeDis * edgeDis * (Math.Clamp(c * c * std, 0f, 1f) * 0.7f - 1f);
            float wA = x - 4f, wB = x * wA - wA; wA *= wA;
            float w = wB * wA; // fastLanczos2
            sw += w; swc += w * c;
        }

        // Two halves at once (top on a helper thread, bottom here): GSR 1 does real work on every edge pixel.
        internal static unsafe void Gsr1(byte* src, int sStride, GsrMap mx, GsrMap my, byte* dst, int dStride)
        {
            int half = my.Dst / 2;
            IntPtr s = (IntPtr)src, d = (IntPtr)dst;
            var top = System.Threading.Tasks.Task.Run(() => Gsr1Rows((byte*)s, sStride, mx, my, (byte*)d, dStride, 0, half));
            Gsr1Rows(src, sStride, mx, my, dst, dStride, half, my.Dst);
            top.Wait();
        }

        private static unsafe void Gsr1Rows(byte* src, int sStride, GsrMap mx, GsrMap my, byte* dst, int dStride, int y0, int y1)
        {
            const float k = 1f / 255f, thr = 8f / 255f, lim = 23f / 255f;
            int[] xa0 = mx.A0, xa1 = mx.A1, xa2 = mx.A2, xa3 = mx.A3; float[] xf = mx.F;
            for (int y = y0; y < y1; y++)
            {
                byte* R0 = src + (long)my.A0[y] * sStride, R1 = src + (long)my.A1[y] * sStride, R2 = src + (long)my.A2[y] * sStride, R3 = src + (long)my.A3[y] * sStride;
                float fy = my.F[y];
                byte* o = dst + (long)y * dStride;
                for (int x = 0; x < mx.Dst; x++)
                {
                    int c0 = xa0[x], c1 = xa1[x], c2 = xa2[x], c3 = xa3[x]; float fx = xf[x];
                    // the four nearest pixels; the shader's own bilinear sample is the starting colour
                    float lz = R1[c1] * k, rw = R1[c2] * k, ly = R2[c1] * k, rx = R2[c2] * k;
                    float top = lz + (rw - lz) * fx, bot = ly + (rx - ly) * fx, c = top + (bot - top) * fy;
                    float outv = c;
                    if (Math.Abs(lz - ly) + Math.Abs(c - ly) + Math.Abs(c - lz) > thr)
                    {
                        float lx = R2[c0] * k, lw = R1[c0] * k, ry = R2[c3] * k, rz = R1[c3] * k;
                        float ux = R0[c1] * k, uy = R0[c2] * k, uz = R3[c2] * k, uw = R3[c1] * k;
                        float mean = (ly + lz + rx + rw) * 0.25f;
                        lx -= mean; ly -= mean; lz -= mean; lw -= mean; rx -= mean; ry -= mean; rz -= mean; rw -= mean;
                        ux -= mean; uy -= mean; uz -= mean; uw -= mean;
                        float cw = c - mean;
                        float sum = Math.Abs(lx) + Math.Abs(ly) + Math.Abs(lz) + Math.Abs(lw) + Math.Abs(rx) + Math.Abs(ry) + Math.Abs(rz) + Math.Abs(rw)
                                  + Math.Abs(ux) + Math.Abs(uy) + Math.Abs(uz) + Math.Abs(uw);
                        float sm = 10.14185f / Math.Max(sum, 1e-6f), std = sm * sm;
                        float RxLz = rx - lz, RwLy = rw - ly, ddx = RxLz + RwLy, ddy = RxLz - RwLy;
                        float inv = 1f / MathF.Sqrt(ddx * ddx + 3.075740e-05f + ddy * ddy), dirX = ddx * inv, dirY = ddy * inv;
                        float sw = 0f, swc = 0f;
                        Wy(fx, fy + 1f, ux, std, dirX, dirY, ref sw, ref swc);
                        Wy(fx - 1f, fy + 1f, uy, std, dirX, dirY, ref sw, ref swc);
                        Wy(fx - 1f, fy - 2f, uz, std, dirX, dirY, ref sw, ref swc);
                        Wy(fx, fy - 2f, uw, std, dirX, dirY, ref sw, ref swc);
                        Wy(fx + 1f, fy - 1f, lx, std, dirX, dirY, ref sw, ref swc);
                        Wy(fx, fy - 1f, ly, std, dirX, dirY, ref sw, ref swc);
                        Wy(fx, fy, lz, std, dirX, dirY, ref sw, ref swc);
                        Wy(fx + 1f, fy, lw, std, dirX, dirY, ref sw, ref swc);
                        Wy(fx - 1f, fy - 1f, rx, std, dirX, dirY, ref sw, ref swc);
                        Wy(fx - 2f, fy - 1f, ry, std, dirX, dirY, ref sw, ref swc);
                        Wy(fx - 2f, fy, rz, std, dirX, dirY, ref sw, ref swc);
                        Wy(fx - 1f, fy, rw, std, dirX, dirY, ref sw, ref swc);
                        float finalY = Math.Abs(sw) > 1e-9f ? swc / sw : 0f;
                        float maxY = Math.Max(Math.Max(ly, lz), Math.Max(rx, rw)), minY = Math.Min(Math.Min(ly, lz), Math.Min(rx, rw));
                        float delta = Math.Clamp(Math.Clamp(2f * finalY, minY, maxY) - cw, -lim, lim);
                        if (!float.IsNaN(delta)) outv = c + delta;
                    }
                    int v = (int)(outv * 255f + 0.5f);
                    o[x] = (byte)(v < 0 ? 0 : v > 255 ? 255 : v);
                }
            }
        }

        // Catmull-Rom weights for scaling n source pixels to m: 4 taps per output pixel, in 1/1024ths.
        internal sealed class Taps
        {
            public readonly int Src, Dst;
            public readonly int[] I, W;
            public Taps(int n, int m)
            {
                Src = n; Dst = m; I = new int[m * 4]; W = new int[m * 4];
                for (int d = 0; d < m; d++)
                {
                    double p = (d + 0.5) * n / m - 0.5;
                    int i = (int)Math.Floor(p); double t = p - i;
                    double w0 = 0.5 * (-t * t * t + 2 * t * t - t), w1 = 0.5 * (3 * t * t * t - 5 * t * t + 2), w2 = 0.5 * (-3 * t * t * t + 4 * t * t + t), w3 = 0.5 * (t * t * t - t * t);
                    int a = (int)Math.Round(w0 * 1024), b = (int)Math.Round(w2 * 1024), c = (int)Math.Round(w3 * 1024);
                    W[d * 4] = a; W[d * 4 + 1] = 1024 - a - b - c; W[d * 4 + 2] = b; W[d * 4 + 3] = c;
                    for (int k = 0; k < 4; k++) I[d * 4 + k] = Math.Clamp(i - 1 + k, 0, n - 1);
                }
            }
        }

        // One plane (or one channel of interleaved UV): across into tmp, then down into the destination.
        internal static unsafe void Plane(byte* src, int sStride, int sStep, int sRows, Taps tx, Taps ty, byte* dst, int dStride, int dStep, int dRows, short* tmp)
        {
            int dw = tx.Dst;
            fixed (int* xi = tx.I, xw = tx.W, yi = ty.I, yw = ty.W)
            {
                for (int y = 0; y < sRows; y++)
                {
                    byte* row = src + (long)y * sStride; short* o = tmp + (long)y * dw;
                    for (int x = 0; x < dw; x++)
                    {
                        int k = x * 4;
                        int v = row[xi[k] * sStep] * xw[k] + row[xi[k + 1] * sStep] * xw[k + 1] + row[xi[k + 2] * sStep] * xw[k + 2] + row[xi[k + 3] * sStep] * xw[k + 3];
                        o[x] = (short)(v >> 4); // 255 * 64 at most, plus a little overshoot
                    }
                }
                for (int y = 0; y < dRows && y < ty.Dst; y++)
                {
                    int k = y * 4;
                    short* r0 = tmp + (long)yi[k] * dw, r1 = tmp + (long)yi[k + 1] * dw, r2 = tmp + (long)yi[k + 2] * dw, r3 = tmp + (long)yi[k + 3] * dw;
                    int w0 = yw[k], w1 = yw[k + 1], w2 = yw[k + 2], w3 = yw[k + 3];
                    byte* o = dst + (long)y * dStride;
                    for (int x = 0; x < dw; x++)
                    {
                        int v = (r0[x] * w0 + r1[x] * w1 + r2[x] * w2 + r3[x] * w3 + 32768) >> 16;
                        o[x * dStep] = (byte)(v < 0 ? 0 : v > 255 ? 255 : v);
                    }
                }
            }
        }

        private static string Str(IntPtr fmt, string name) => N.AMediaFormat_getString(fmt, name, out var p) && p != IntPtr.Zero ? Marshal.PtrToStringAnsi(p) : null;

        [StructLayout(LayoutKind.Sequential)]
        private struct BufferInfo { public int offset; public int size; public long presentationTimeUs; public uint flags; }

        private static class N
        {
            private const string Lib = "libmediandk.so";
            [DllImport(Lib)] public static extern IntPtr AMediaFormat_new();
            [DllImport(Lib)] public static extern int AMediaFormat_delete(IntPtr fmt);
            [DllImport(Lib)] public static extern void AMediaFormat_setInt32(IntPtr fmt, [MarshalAs(UnmanagedType.LPStr)] string name, int value);
            [DllImport(Lib)] public static extern void AMediaFormat_setString(IntPtr fmt, [MarshalAs(UnmanagedType.LPStr)] string name, [MarshalAs(UnmanagedType.LPStr)] string value);
            [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool AMediaFormat_getInt32(IntPtr fmt, [MarshalAs(UnmanagedType.LPStr)] string name, out int value);
            [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool AMediaFormat_getString(IntPtr fmt, [MarshalAs(UnmanagedType.LPStr)] string name, out IntPtr value);

            [DllImport(Lib)] public static extern IntPtr AMediaExtractor_new();
            [DllImport(Lib)] public static extern int AMediaExtractor_delete(IntPtr ex);
            [DllImport(Lib)] public static extern int AMediaExtractor_setDataSourceFd(IntPtr ex, int fd, long offset, long length);
            [DllImport(Lib)] public static extern UIntPtr AMediaExtractor_getTrackCount(IntPtr ex);
            [DllImport(Lib)] public static extern IntPtr AMediaExtractor_getTrackFormat(IntPtr ex, UIntPtr idx);
            [DllImport(Lib)] public static extern int AMediaExtractor_selectTrack(IntPtr ex, UIntPtr idx);
            [DllImport(Lib)] public static extern IntPtr AMediaExtractor_readSampleData(IntPtr ex, IntPtr buffer, UIntPtr capacity);
            [DllImport(Lib)] public static extern long AMediaExtractor_getSampleTime(IntPtr ex);
            [DllImport(Lib)] [return: MarshalAs(UnmanagedType.U1)] public static extern bool AMediaExtractor_advance(IntPtr ex);

            [DllImport(Lib)] public static extern IntPtr AMediaCodec_createEncoderByType([MarshalAs(UnmanagedType.LPStr)] string mime);
            [DllImport(Lib)] public static extern IntPtr AMediaCodec_createDecoderByType([MarshalAs(UnmanagedType.LPStr)] string mime);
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
