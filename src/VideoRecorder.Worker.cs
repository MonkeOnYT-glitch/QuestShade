using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace QuestShade
{
    // Encoding a video on its own thread. Handing a picture to the encoder, collecting what comes out and writing or sending it took 3 to 5 ms
    // of every game frame (up to 34) while the game stood still. The game now only copies the finished picture and goes on.
    // Nothing in here may touch Unity or the game: this thread isn't known to them.
    internal sealed partial class VideoRecorder
    {
        public static bool OwnThread = true; // ini only
        private int MaxBuffers => Plat.PC && _fps > 60 ? 20 : Stream == null && _fps > 30 ? 10 : 8; // covers in-flight zero-copy GPU readbacks + queued worker frames
        private static bool _stuck; // the encoder never came back: its handles can't be touched again until the game restarts
        private readonly object _jobLock = new object(), _pcmLock = new object();
        private readonly Queue<(IntPtr buf, int size, long pts)> _jobs = new Queue<(IntPtr, int, long)>();
        private readonly Stack<IntPtr> _free = new Stack<IntPtr>();
        private readonly List<IntPtr> _buffers = new List<IntPtr>();
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private int _bufSize;
        private Thread _worker;
        private volatile bool _quit;
        private volatile Exception _workerError;

        private void StartWorker()
        {
            _workerError = null; _quit = false;
            if (!OwnThread) return;
            try
            {
                var t = new Thread(Work) { IsBackground = true, Name = "QuestShade encoder" };
                t.Start();
                _worker = t;
            }
            catch (Exception e) { _worker = null; Mod.Log.Warning("Recording: no thread for the encoder, using the game's: " + e.Message); }
        }

        private IntPtr TakeBuffer(int size, bool wait)
        {
            if (size <= 0) return IntPtr.Zero;
            int cap = MaxBuffers;
            IntPtr b = IntPtr.Zero;
            for (int tries = wait ? 100 : 1; tries > 0 && _workerError == null; tries--)
            {
                lock (_jobLock)
                {
                    if (_buffers.Count == 0) _bufSize = size;
                    if (size > _bufSize) break;
                    if (_free.Count > 0) b = _free.Pop();
                    else if (_buffers.Count < cap) { b = Marshal.AllocHGlobal(_bufSize); _buffers.Add(b); }
                }
                if (b != IntPtr.Zero || tries == 1) break;
                Thread.Sleep(2);
            }
            return b;
        }

        private void ReturnBuffer(IntPtr b)
        {
            if (b == IntPtr.Zero) return;
            lock (_jobLock) _free.Push(b);
        }

        // Zero-copy handoff: AsyncGPUReadback already filled this unmanaged buffer directly.
        private void HandDirect(IntPtr b, int size, long pts)
        {
            if (_worker == null) { try { Feed(b, size, pts, 0); } finally { ReturnBuffer(b); } return; }
            lock (_jobLock) _jobs.Enqueue((b, size, pts));
            _wake.Set();
        }

        // Fallback when direct readback isn't used: the readback data is only valid during this frame, so copy it.
        private unsafe void Hand(IntPtr data, int size, long pts, bool wait)
        {
            if (_worker == null) { Feed(data, size, pts, 0); return; }
            if (data == IntPtr.Zero || size <= 0) return;
            IntPtr b = TakeBuffer(size, wait);
            if (b == IntPtr.Zero) { Interlocked.Increment(ref _dropped); return; }
            Buffer.MemoryCopy((void*)data, (void*)b, _bufSize, size);
            lock (_jobLock) _jobs.Enqueue((b, size, pts));
            _wake.Set();
        }

        private void Work()
        {
            try
            {
                while (true)
                {
                    bool last = _quit; // read first: everything handed over before the stop still gets encoded
                    if (!last) _wake.WaitOne(5);
                    while (true)
                    {
                        (IntPtr buf, int size, long pts) j;
                        lock (_jobLock) { if (_jobs.Count == 0) break; j = _jobs.Dequeue(); }
                        try { Feed(j.buf, j.size, j.pts, 0); }
                        finally { lock (_jobLock) _free.Push(j.buf); }
                        Drain(_codec, true, false);
                    }
                    Drain(_codec, true, false);
                    if (_audio != IntPtr.Zero)
                    {
                        lock (_pcmLock) { _cap?.Blend(ref _pcm, ref _pcmLen); FeedAudio(false); }
                        Drain(_audio, false, false);
                    }
                    if (last) return;
                }
            }
            catch (Exception e) { _workerError = e; }
        }

        // Always before the encoder, the file or the stream is touched from the game's thread again.
        private bool StopWorker()
        {
            var t = _worker;
            if (t == null) return !_stuck;
            _quit = true; _wake.Set();
            bool ok = t.Join(4000);
            _worker = null;
            lock (_jobLock)
            {
                _jobs.Clear(); _free.Clear();
                if (ok) foreach (var b in _buffers) Marshal.FreeHGlobal(b);
                _buffers.Clear(); _bufSize = 0;
            }
            if (ok) return true;
            // Freeing something that is still being used would take the whole game down. Leave it alone.
            _stuck = true;
            _codec = _audio = _muxer = IntPtr.Zero; _file = null; _pc = null;
            Mod.Log.Error("Recording: the video encoder stopped answering. Restart the game to record again.");
            return false;
        }
    }
}
