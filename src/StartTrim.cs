using System;
using System.Threading;

namespace QuestShade
{
    // Where a video begins. The first picture the camera hands over is black, and the first good one comes a tenth of a second after the sound.
    // Phones and editors fill that hole with black. So: leave out the black ones, call the first good one 0, and cut the same bit off the sound.
    internal sealed class StartTrim
    {
        private const int MaxSkip = 12;      // a level that really is pitch black still gets recorded
        private int _seen;
        private long _shift, _cut = -1;
        private volatile bool _began;
        public bool Began => _began;
        public int Skipped { get; private set; }
        public long ShiftUs => _shift;

        // y: the brightness part of the NV12 picture. False = leave this one out.
        public unsafe bool Take(byte* y, long size, int stride, int width, int height, ref long pts)
        {
            if (!_began)
            {
                bool first = _seen++ == 0;
                if (first || (Skipped < MaxSkip && Black(y, size, stride, width, height))) { Skipped++; return false; }
                _shift = pts; _began = true;
            }
            pts = Math.Max(0L, pts - _shift);
            return true;
        }

        public static unsafe bool Black(byte* y, long size, int stride, int width, int height)
        {
            if (y == null || size < (long)stride * height) return false;
            for (int r = 4; r < height; r += 12) { byte* row = y + (long)r * stride; for (int c = 4; c < width; c += 12) if (row[c] > 20) return false; }
            return true;
        }

        // Sound that belongs to the part that was left out. len counts single values, two for each moment (left, right). False = the video hasn't begun, wait.
        public bool Sound(short[] pcm, ref int len, int rate, bool ending)
        {
            if (!_began) return ending;
            if (_cut < 0) _cut = _shift * rate / 1_000_000L * 2;
            if (_cut == 0 || len == 0) return true;
            int n = (int)Math.Min(_cut, len);
            Array.Copy(pcm, n, pcm, 0, len - n); len -= n; _cut -= n;
            return true;
        }
    }
}
