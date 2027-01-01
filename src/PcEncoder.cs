using System;
using System.IO;
using System.Runtime.InteropServices;

namespace QuestShade
{
    // Making an MP4 on PC, with what is part of Windows (Media Foundation): your graphics card's own video encoder where there is one, a normal
    // program otherwise. The Quest has Android's encoder for this (VideoRecorder.cs). Nothing in here runs on a Quest.
    // Only a handful of calls are needed, so they are made straight through each object's table of functions.
    internal sealed unsafe class PcEncoder
    {
        [DllImport("mfplat.dll")] private static extern int MFStartup(uint version, uint flags);
        [DllImport("mfplat.dll")] private static extern int MFCreateMediaType(out IntPtr type);
        [DllImport("mfplat.dll")] private static extern int MFCreateAttributes(out IntPtr attributes, uint size);
        [DllImport("mfplat.dll")] private static extern int MFCreateSample(out IntPtr sample);
        [DllImport("mfplat.dll")] private static extern int MFCreateMemoryBuffer(uint size, out IntPtr buffer);
        [DllImport("mfreadwrite.dll")] private static extern int MFCreateSinkWriterFromURL([MarshalAs(UnmanagedType.LPWStr)] string file, IntPtr stream, IntPtr attributes, out IntPtr writer);

        private static readonly Guid Major = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), Sub = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"),
            Bitrate = new Guid("20332624-fb0d-4d9e-bd0d-cbf6786c102e"), Interlace = new Guid("e2724bb8-e676-4806-b4b2-a8d6efb44ccd"),
            Size = new Guid("1652c33d-d6b2-4012-b834-72030849a37d"), Rate = new Guid("c459a2e8-3d2c-4e44-b132-fee5156c7bb0"), Aspect = new Guid("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6"),
            Stride = new Guid("644b4e48-1e02-4516-b0eb-c01ca9d49ac6"), Matrix = new Guid("3e23d450-2c75-4d25-a00e-b91670d12327"), Range = new Guid("c21b8ee5-b956-4071-8daf-325edf5cab11"),
            Primaries = new Guid("dbfbe4d7-0740-4ee0-8192-850ab0e21935"), Transfer = new Guid("5fb0fce9-be5c-4935-a811-ec838f8eed93"), KeyEvery = new Guid("c16eb52b-73a1-476f-8d62-839d6a020652"),
            Independent = new Guid("c9173739-5e56-461c-b713-46fb995cb95f"),
            Channels = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a"), PerSecond = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba"), Bits = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669"),
            Block = new Guid("322de230-9eeb-43bd-ab7a-ff412251541d"), Bytes = new Guid("1aab75c8-cfef-451c-ab95-ac034b8e1731"),
            Hardware = new Guid("a634a91c-822b-41b9-a494-4de4643612b0"), NoWait = new Guid("08b845d8-2b74-4afe-9d53-be16d2d5ae4f"),
            Video = new Guid("73646976-0000-0010-8000-00aa00389b71"), Audio = new Guid("73647561-0000-0010-8000-00aa00389b71"),
            Nv12 = Code("NV12"), Hevc = Code("HEVC"), H264 = Code("H264"), Aac = new Guid("00001610-0000-0010-8000-00aa00389b71"), Pcm = new Guid("00000001-0000-0010-8000-00aa00389b71");
        private static Guid Code(string four) => new Guid((uint)(four[0] | four[1] << 8 | four[2] << 16 | four[3] << 24), 0, 0x10, 0x80, 0, 0, 0xaa, 0, 0x38, 0x9b, 0x71);

        private static void* Fn(IntPtr o, int n) => (*(void***)o)[n];
        private static void Ok(int r, string what) { if (r < 0) throw new Exception($"{what} failed (0x{r:X8})"); }
        private static void Num(IntPtr o, Guid k, uint v) => Ok(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, uint, int>)Fn(o, 21))(o, &k, v), "setting");
        private static void Two(IntPtr o, Guid k, uint a, uint b) => Ok(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, ulong, int>)Fn(o, 22))(o, &k, (ulong)a << 32 | b), "setting");
        private static void Id(IntPtr o, Guid k, Guid v) => Ok(((delegate* unmanaged[Stdcall]<IntPtr, Guid*, Guid*, int>)Fn(o, 24))(o, &k, &v), "setting");
        private static void Free(ref IntPtr o) { if (o != IntPtr.Zero) Marshal.Release(o); o = IntPtr.Zero; }

        // Small files: the encoder keeps the picture quality the same instead of the size, so a still scene takes almost nothing. 0 = a fixed size per second.
        internal static int Keep = 0;
        private static readonly Guid Way = new Guid("1c0608e9-370c-4710-8a58-cb6181c42423"), Good = new Guid("fcbf57a3-7ea5-4b0c-9644-69b40c39c391"), Most = new Guid("9651eae4-39b9-4ebf-85ef-d7f444ec7465");
        public bool Small { get; private set; }

        private IntPtr _writer; private uint _video, _audio; private bool _sound, _begun; private int _every = 1; private readonly int _w, _h; private readonly long _frame;
        private readonly object _gate = new object(); private string _file;
        private short[] _less;

        // Getting an encoder takes one to three seconds, and the game would stand still for that. So one is always made ready beforehand, off to the side, as
        // soon as the camera is out. It writes to a hidden file that gets its real name at the end.
        private static readonly object Next = new object(); private static System.Threading.Tasks.Task<PcEncoder> _next; private static string _nextFor;
        private string _final;
        public static void Prepare(string folder, int w, int h, int fps, int bitrate, int rate, int soundBitrate)
        {
            string key = $"{Keep}|{folder}|{w}|{h}|{fps}|{bitrate}|{rate}|{soundBitrate}";
            lock (Next)
            {
                if (_nextFor == key && _next != null && !_next.IsFaulted) return;
                Forget(); _nextFor = key;
                _next = System.Threading.Tasks.Task.Run(() =>
                {
                    foreach (var old in Directory.GetFiles(folder, ".questshade-next-*.mp4")) try { File.Delete(old); } catch { }
                    string f = Path.Combine(folder, ".questshade-next-" + Environment.TickCount64 + ".mp4"); var e = new PcEncoder(f, w, h, fps, bitrate, rate, soundBitrate);
                    try { File.SetAttributes(f, File.GetAttributes(f) | FileAttributes.Hidden); } catch { }
                    return e;
                });
            }
        }
        public static PcEncoder Take(string file, int w, int h, int fps, int bitrate, int rate, int soundBitrate)
        {
            Prepare(Path.GetDirectoryName(file), w, h, fps, bitrate, rate, soundBitrate);
            System.Threading.Tasks.Task<PcEncoder> t; lock (Next) { t = _next; _next = null; _nextFor = null; }
            try { var e = t.GetAwaiter().GetResult(); e._final = file; return e; }
            catch (Exception x) { throw new Exception(x.Message); }
        }
        public static void Forget()
        {
            lock (Next)
            {
                var t = _next; _next = null; _nextFor = null;
                t?.ContinueWith(d => { if (d.Status == System.Threading.Tasks.TaskStatus.RanToCompletion) d.Result.Drop(); else _ = d.Exception; });
            }
        }

        public string Codec { get; private set; }
        public int SoundRate { get; private set; } // 44.1 or 48 thousand, more isn't possible in an MP4 here

        // Sound that runs at 96 or 192 thousand on some PCs is brought down to 48.
        public static int Fits(int rate, out int every)
        {
            every = 1;
            foreach (int r in new[] { 48000, 44100 }) if (rate >= r && rate % r == 0) { every = rate / r; return r; }
            return 0;
        }

        public PcEncoder(string file, int w, int h, int fps, int bitrate, int rate, int soundBitrate)
        {
            _file = file; _w = w; _h = h; _frame = 10_000_000L / Math.Max(1, fps);
            Ok(MFStartup(0x20070, 1), "Media Foundation");
            Exception why = null;
            foreach (var (code, name, br) in new[] { (Hevc, "HEVC", bitrate), (H264, "H.264", (int)(bitrate * 1.6f)) })
            {
                try { Open(code, br, fps, rate, soundBitrate); Codec = name; return; }
                catch (Exception e) { why = e; Free(ref _writer); try { File.Delete(file); } catch { } Mod.Log.Msg($"Recording: {name} isn't possible on this PC ({e.Message})"); }
            }
            throw new Exception("no video encoder: " + why?.Message);
        }

        private void Open(Guid code, int bitrate, int fps, int rate, int soundBitrate)
        {
            IntPtr set = IntPtr.Zero, o = IntPtr.Zero, i = IntPtr.Zero;
            try
            {
                Ok(MFCreateAttributes(out set, 2), "settings"); Num(set, Hardware, 1); Num(set, NoWait, 1);
                Ok(MFCreateSinkWriterFromURL(_file, IntPtr.Zero, set, out _writer), "opening the file");
                Ok(MFCreateMediaType(out o), "format"); Picture(o, code, fps); Num(o, Bitrate, (uint)bitrate); Num(o, KeyEvery, (uint)(fps * 2));
                fixed (uint* n = &_video) Ok(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint*, int>)Fn(_writer, 3))(_writer, o, n), "video track");
                Ok(MFCreateMediaType(out i), "format"); Picture(i, Nv12, fps); Num(i, Stride, (uint)_w); Num(i, Independent, 1);
                if (Keep > 0)
                {
                    IntPtr how = IntPtr.Zero;
                    try { Ok(MFCreateAttributes(out how, 3), "settings"); Num(how, Way, 3); Num(how, Good, (uint)Keep); Num(how, Most, (uint)bitrate); Small = Input(_video, i, how) >= 0; }
                    finally { Free(ref how); }
                }
                if (!Small) Ok(Input(_video, i), "video encoder");
                Free(ref o); Free(ref i);
                SoundRate = rate > 0 ? Fits(rate, out _every) : 0;
                if (SoundRate > 0)
                {
                    // Windows only knows these four qualities.
                    uint kb = soundBitrate >= 176000 ? 24000u : soundBitrate >= 144000 ? 20000u : soundBitrate >= 112000 ? 16000u : 12000u;
                    Ok(MFCreateMediaType(out o), "format"); Sound(o, Aac, kb);
                    fixed (uint* n = &_audio) Ok(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint*, int>)Fn(_writer, 3))(_writer, o, n), "sound track");
                    Ok(MFCreateMediaType(out i), "format"); Sound(i, Pcm, (uint)SoundRate * 4); Num(i, Block, 4);
                    Ok(Input(_audio, i), "sound encoder"); _sound = true;
                }
                Ok(((delegate* unmanaged[Stdcall]<IntPtr, int>)Fn(_writer, 5))(_writer), "starting"); _begun = true;
            }
            finally { Free(ref set); Free(ref o); Free(ref i); }
        }
        private int Input(uint track, IntPtr type, IntPtr how = default) => ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, int>)Fn(_writer, 4))(_writer, track, type, how);

        private void Picture(IntPtr t, Guid code, int fps)
        {
            Id(t, Major, Video); Id(t, Sub, code); Two(t, Size, (uint)_w, (uint)_h); Two(t, Rate, (uint)fps, 1); Two(t, Aspect, 1, 1); Num(t, Interlace, 2);
            Num(t, Matrix, 1); Num(t, Primaries, 2); Num(t, Transfer, 5); Num(t, Range, 2); // BT.709, 16 to 235: what the shader makes
        }
        private void Sound(IntPtr t, Guid code, uint bytes)
        {
            Id(t, Major, Audio); Id(t, Sub, code); Num(t, Channels, 2); Num(t, PerSecond, (uint)SoundRate); Num(t, Bits, 16); Num(t, Bytes, bytes);
        }

        private void Write(uint track, void* data, int size, long at, long length)
        {
            IntPtr b = IntPtr.Zero, s = IntPtr.Zero;
            try
            {
                Ok(MFCreateMemoryBuffer((uint)size, out b), "buffer");
                byte* p; Ok(((delegate* unmanaged[Stdcall]<IntPtr, byte**, uint*, uint*, int>)Fn(b, 3))(b, &p, null, null), "buffer");
                Buffer.MemoryCopy(data, p, size, size);
                ((delegate* unmanaged[Stdcall]<IntPtr, int>)Fn(b, 4))(b);
                Ok(((delegate* unmanaged[Stdcall]<IntPtr, uint, int>)Fn(b, 6))(b, (uint)size), "buffer");
                Ok(MFCreateSample(out s), "sample");
                Ok(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Fn(s, 42))(s, b), "sample");
                Ok(((delegate* unmanaged[Stdcall]<IntPtr, long, int>)Fn(s, 36))(s, at), "sample"); Ok(((delegate* unmanaged[Stdcall]<IntPtr, long, int>)Fn(s, 38))(s, length), "sample");
                lock (_gate) if (_writer != IntPtr.Zero) Ok(((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, int>)Fn(_writer, 6))(_writer, track, s), track == _video ? "encoding the picture" : "encoding the sound");
            }
            finally { Free(ref s); Free(ref b); }
        }

        public void Frame(IntPtr nv12, int size, long us)
        {
            int need = _w * _h * 3 / 2;
            if (size < need) throw new Exception($"a picture came back too small ({size} of {need})");
            Write(_video, (void*)nv12, need, us * 10, _frame);
        }

        // both ears, 16 bits; at = how many of them came before
        public void Pieces(short[] pcm, int n, long at)
        {
            if (!_sound || n <= 0) return;
            int frames = n / 2; var use = pcm;
            if (_every > 1)
            {
                int few = frames / _every; if (_less == null || _less.Length < few * 2) _less = new short[few * 2];
                for (int f = 0; f < few; f++) for (int c = 0; c < 2; c++) { int sum = 0; for (int k = 0; k < _every; k++) sum += pcm[(f * _every + k) * 2 + c]; _less[f * 2 + c] = (short)(sum / _every); }
                use = _less; frames = few; at /= _every;
            }
            if (frames == 0) return;
            fixed (short* p = use) Write(_audio, p, frames * 4, at * 10_000_000L / SoundRate, frames * 10_000_000L / SoundRate);
        }
        public int Every => _every;

        // True: the file is complete.
        public bool Finish(int turn)
        {
            lock (_gate)
            {
                if (_writer == IntPtr.Zero) return false;
                try { if (!_begun) return false; Ok(((delegate* unmanaged[Stdcall]<IntPtr, int>)Fn(_writer, 11))(_writer), "finishing the file"); }
                finally { Free(ref _writer); }
            }
            if (turn != 0) Turn(_file, turn);
            if (_final != null) { try { File.SetAttributes(_file, FileAttributes.Normal); } catch { } File.Move(_file, _final, true); }
            return true;
        }
        public void Drop() { lock (_gate) { if (_writer == IntPtr.Zero) return; Free(ref _writer); } try { File.Delete(_file); } catch { } }

        // Upright videos are drawn lying down, with a note in the file to turn them, the same as on Quest. The note is nine numbers in the picture track's header.
        internal static void Turn(string file, int degrees)
        {
            using var f = new FileStream(file, FileMode.Open, FileAccess.ReadWrite); var h = new byte[16];
            bool Look(long at, long end, bool track)
            {
                while (at + 8 <= end)
                {
                    f.Position = at; if (f.Read(h, 0, 16) < 8) return false;
                    long size = (uint)(h[0] << 24 | h[1] << 16 | h[2] << 8 | h[3]); string type = System.Text.Encoding.ASCII.GetString(h, 4, 4); int head = 8;
                    if (size == 1) { size = 0; for (int k = 8; k < 16; k++) size = size << 8 | h[k]; head = 16; } else if (size == 0) size = end - at;
                    if (size < 8) return false;
                    if (type == "moov" || type == "trak") { if (Look(at + head, at + size, type == "trak")) return true; }
                    else if (type == "tkhd" && track)
                    {
                        var b = new byte[size]; f.Position = at; f.Read(b, 0, b.Length); int m = b[8] == 1 ? 60 : 48;
                        if (b.Length < m + 44) return false;
                        int w = b[m + 36] << 8 | b[m + 37], tall = b[m + 40] << 8 | b[m + 41]; if (w == 0) return false; // the sound's track has no size
                        var t = degrees switch { 90 => new[] { 0, 1, -1, 0, tall, 0 }, 180 => new[] { -1, 0, 0, -1, w, tall }, _ => new[] { 0, -1, 1, 0, 0, w } };
                        var nine = new[] { t[0] << 16, t[1] << 16, 0, t[2] << 16, t[3] << 16, 0, t[4] << 16, t[5] << 16, 1 << 30 };
                        for (int k = 0; k < 9; k++) { b[m + k * 4] = (byte)(nine[k] >> 24); b[m + k * 4 + 1] = (byte)(nine[k] >> 16); b[m + k * 4 + 2] = (byte)(nine[k] >> 8); b[m + k * 4 + 3] = (byte)nine[k]; }
                        f.Position = at; f.Write(b, 0, b.Length); return true;
                    }
                    at += size;
                }
                return false;
            }
            if (!Look(0, f.Length, false)) Mod.Log.Warning("Recording: couldn't note that this video is upright");
        }
    }
}
