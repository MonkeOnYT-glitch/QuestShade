using UnityEngine;

namespace QuestShade
{
    // Where the time of a whole game frame goes, not only QuestShade's part: physics, the game's scripts, drawing the headset, drawing the
    // in-game camera, and waiting. One line every ten seconds, so a player's log shows what is really slow. A few clock reads per frame.
    internal static class Frames
    {
        private const int Physics = 0, Scripts = 1, Late = 2, Head = 3, Lens = 4, Other = 5, Rest = 6;
        private static readonly double[] _sum = new double[7];
        private static readonly double ToMs = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        private static int _part = -1, _steps, _frames, _lensFrames; private static long _since; private static bool _lensNow;

        private static void Go(int part)
        {
            long now = Prof.Now;
            if (_part >= 0) _sum[_part] += (now - _since) * ToMs;
            _part = part; _since = now;
        }

        public static void Fixed() { _steps++; if (_part != Physics) Go(Physics); }
        public static void Update() { _frames++; if (_lensNow) { _lensNow = false; _lensFrames++; } Go(Scripts); }
        public static void LateUpdate() => Go(Late);
        public static void CameraStart(bool head, bool lens) { if (lens) _lensNow = true; Go(head ? Head : lens ? Lens : Other); }
        public static void CameraEnd() => Go(Rest);

        public static string Report()
        {
            if (_frames < 30) { Clear(); return null; }
            float n = _frames;
            string s = $"Perf: whole frame: physics {_sum[Physics] / n:0.0} ms ({_steps / n:0.0} steps at {1f / Mathf.Max(0.001f, Time.fixedDeltaTime / Mathf.Max(0.01f, Time.timeScale)):0} Hz), scripts {_sum[Scripts] / n:0.0}, animation + late scripts {_sum[Late] / n:0.0}, "
                     + $"drawing the headset {_sum[Head] / n:0.0}{(_lensFrames > 0 ? $", drawing the in-game camera {_sum[Lens] / n:0.0} (in {_lensFrames} of {_frames} frames)" : "")}{(_sum[Other] / n >= 0.1 ? $", other cameras {_sum[Other] / n:0.0}" : "")}, "
                     + $"finishing + waiting {_sum[Rest] / n:0.0}";
            Clear();
            return s;
        }

        private static void Clear() { System.Array.Clear(_sum, 0, _sum.Length); _steps = _frames = _lensFrames = 0; }
    }
}
