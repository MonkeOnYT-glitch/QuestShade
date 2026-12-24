using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;

namespace QuestShade
{
    // The file with a clip's 3D data. Packed and written on its own thread, plain .NET only: no Unity or game calls in here.
    // It starts with the header of an empty MP4 part ("free", up to the end of the file), so it can be sent stuck to the end of the clip.
    internal sealed class SceneFile
    {
        public const int W = 320, H = 180, Raw = W * H * 2;
        public const float Steps = 256f;        // 1 step = 1/256 per metre. Half a step is under a tenth of a dot of motion, even when you run
        public const int CamFloats = 16, ThingFloats = 7;

        internal sealed class Shot
        {
            public long Pts = -1; public readonly float[] Cam = new float[CamFloats];
            public int N; public ushort[] Ids = new ushort[64]; public float[] Pose = new float[64 * ThingFloats];
            public readonly byte[] Depth = new byte[Raw]; public bool HasDepth;
            public void Room(int n) { if (Ids.Length < n) { Array.Resize(ref Ids, n * 2); Array.Resize(ref Pose, n * 2 * ThingFloats); } }
        }

        public readonly string Path;
        private readonly Stream _out; private readonly Thread _thread; private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly Queue<object> _todo = new Queue<object>(); private readonly Stack<Shot> _free = new Stack<Shot>();
        private volatile bool _quit; public volatile Exception Error; public int Frames { get; private set; } public double PackMs { get; private set; }
        public long Size { get; private set; }

        public SceneFile(string path, bool turned = false) : this(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 16), turned)
        {
            Path = path; _thread = new Thread(Work) { IsBackground = true, Name = "QuestShade 3D data", Priority = ThreadPriority.BelowNormal }; _thread.Start();
        }

        private SceneFile(Stream o, bool turned)
        {
            _out = o; var h = new byte[24]; h[4] = (byte)'f'; h[5] = (byte)'r'; h[6] = (byte)'e'; h[7] = (byte)'e';
            h[8] = (byte)'Q'; h[9] = (byte)'S'; h[10] = (byte)'3'; h[11] = (byte)'D';
            Put(h, 12, 1); Put(h, 14, W); Put(h, 16, H); Put(h, 18, turned ? 1 : 0); Buffer.BlockCopy(new[] { Steps }, 0, h, 20, 4); _out.Write(h, 0, h.Length);
        }

        // A photo is only one picture: no file, no thread.
        public static byte[] One(Shot s, bool turned) { using var m = new MemoryStream(); new SceneFile(m, turned).Write(s); return m.ToArray(); }

        public Shot Get() { lock (_todo) if (_free.Count > 0) { var s = _free.Pop(); s.Pts = -1; s.N = 0; s.HasDepth = false; return s; } return new Shot(); }
        public void Drop(Shot s) { if (s != null) lock (_todo) _free.Push(s); }
        public void Add(Shot s) { lock (_todo) { if (_todo.Count > 90) { _free.Push(s); return; } _todo.Enqueue(s); } _wake.Set(); }
        public void Things(byte[] t) { lock (_todo) _todo.Enqueue(t); _wake.Set(); }

        // True once everything is in the file. Then nobody touches it any more.
        public bool Finish(int ms) { _quit = true; _wake.Set(); return _thread == null || _thread.Join(ms); }

        private void Work()
        {
            try
            {
                while (true)
                {
                    bool last = _quit; if (!last) _wake.WaitOne(200);
                    while (true)
                    {
                        object o; lock (_todo) { if (_todo.Count == 0) break; o = _todo.Dequeue(); }
                        if (o is byte[] t) Chunk('T', t, t.Length);
                        else { var s = (Shot)o; Write(s); lock (_todo) _free.Push(s); }
                    }
                    if (last) break;
                }
                Size = _out.Length;
            }
            catch (Exception e) { Error = e; }
            finally { try { _out.Dispose(); } catch { } }
        }

        private static void Put(byte[] b, int at, int v) { b[at] = (byte)v; b[at + 1] = (byte)(v >> 8); }
        private static void Put4(byte[] b, int at, int v) { Put(b, at, v); Put(b, at + 2, v >> 16); }
        private void Chunk(char kind, byte[] b, int n) { var h = new byte[5]; h[0] = (byte)kind; Put4(h, 1, n); _out.Write(h, 0, 5); _out.Write(b, 0, n); }

        private byte[] _body = new byte[4096]; private readonly byte[] _left = new byte[Raw]; private readonly int[] _above = new int[W]; private MemoryStream _small;
        private void Write(Shot s)
        {
            long began = System.Diagnostics.Stopwatch.GetTimestamp(); int head = 8 + CamFloats * 4 + 2, n = head + s.N * 22; if (_body.Length < n) _body = new byte[n * 2];
            Put4(_body, 0, (int)s.Pts); Put4(_body, 4, (int)(s.Pts >> 32)); Buffer.BlockCopy(s.Cam, 0, _body, 8, CamFloats * 4); Put(_body, head - 2, s.N);
            for (int i = 0, at = head; i < s.N; i++, at += 22)
            {
                Put(_body, at, s.Ids[i]); Buffer.BlockCopy(s.Pose, i * ThingFloats * 4, _body, at + 2, 12);
                for (int k = 0; k < 4; k++) Put(_body, at + 14 + k * 2, (int)Math.Round(Math.Max(-1f, Math.Min(1f, s.Pose[i * ThingFloats + 3 + k])) * 32767f));
            }
            _small ??= new MemoryStream(1 << 15); _small.SetLength(0);
            if (s.HasDepth) { Pack(s.Depth); using var z = new DeflateStream(_small, CompressionLevel.Fastest, true); z.Write(_left, 0, Raw); }
            var h = new byte[5]; h[0] = (byte)'F'; Put4(h, 1, n + (int)_small.Length); _out.Write(h, 0, 5); _out.Write(_body, 0, n); _small.WriteTo(_out); Frames++; PackMs += (System.Diagnostics.Stopwatch.GetTimestamp() - began) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        }

        // What is left once "this carries on like its neighbours do" is taken off: nearly all zeros on anything flat.
        private void Pack(byte[] d)
        {
            Array.Clear(_above, 0, W); const int half = W * H;
            for (int y = 0, i = 0; y < H; y++)
            {
                int left = 0, corner = 0;
                for (int x = 0; x < W; x++, i++)
                {
                    int v = d[i] << 8 | d[i + half], up = _above[x], guess = left + up - corner, r = v - guess, z = (r << 1) ^ (r >> 31);
                    _left[i] = (byte)(z >> 8); _left[i + half] = (byte)z; corner = up; _above[x] = left = v;
                }
            }
        }
    }
}
