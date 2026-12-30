using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace QuestShade
{
    // How long the headset's processor and graphics chip work on one frame, from the headset itself, for the log. Which one is the
    // slower of the two says what to cut when the game is laggy: effects and sharpness cost graphics, shadows and scripts cost processor.
    internal static class Timing
    {
        private static bool _off, _started, _told; private static float _startAt = -1f; private static int _tries;
        private static double _gpu, _cpu; private static int _n, _gpuN, _cpuN;
        private static string _levels = "";
        public static float Graphics { get; private set; } // the last reading, in ms (0 = the headset doesn't say)

        public static void Tick()
        {
            if (_off || Application.platform != RuntimePlatform.Android) return;
            float now = Time.unscaledTime;
            if (_startAt < 0f) _startAt = now + 25f; // well after the headset's part of the game is up
            if (now < _startAt || (Time.frameCount & 7) != 0) return;
            try
            {
                if (!_started) { _started = true; Start(); }
                Read();
            }
            catch (Exception e) { if (_tries++ < 12) { _started = false; _startAt = now + 10f; return; } _off = true; Mod.Log.Msg("Perf: this headset doesn't tell its processor / graphics times (" + e.GetType().Name + ")"); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Start() { Unity.XR.Oculus.Stats.PerfMetrics.EnablePerfMetrics(true); }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Read()
        {
            _n++;
            float g = Ms(Unity.XR.Oculus.Stats.PerfMetrics.AppGPUTime);
            if (g <= 0f) g = Ms(Unity.XR.Oculus.Stats.AdaptivePerformance.GPUAppTime);
            Graphics = g;
            if (g > 0f) { _gpu += g; _gpuN++; }
            float c = Ms(Unity.XR.Oculus.Stats.PerfMetrics.AppCPUTime);
            if (c > 0f) { _cpu += c; _cpuN++; }
            if (_n == 1) { int cl = Unity.XR.Oculus.Stats.AdaptivePerformance.CPULevel, gl = Unity.XR.Oculus.Stats.AdaptivePerformance.GPULevel; _levels = cl > 0 || gl > 0 ? $", speed levels {cl} / {gl}" : ""; }
        }

        private static float Ms(float v) => float.IsNaN(v) || v <= 0f ? 0f : v < 1f ? v * 1000f : v; // it counts in seconds

        // One line every ten seconds, next to the one with QuestShade's own times.
        public static string Report(float frameMs)
        {
            if (_n == 0) return null;
            string s = null;
            if (_gpuN > 0 || _cpuN > 0)
            {
                double g = _gpuN > 0 ? _gpu / _gpuN : 0, c = _cpuN > 0 ? _cpu / _cpuN : 0;
                s = $"Perf: one frame takes {frameMs:0.0} ms, processor {(c > 0 ? c.ToString("0.0") + " ms" : "?")}, graphics {(g > 0 ? g.ToString("0.0") + " ms" : "?")}{_levels}"
                    + (g > 0 && c > 0 ? g > c * 1.15 ? " - graphics is the slow one" : c > g * 1.15 ? " - the processor is the slow one" : " - both about the same" : "");
            }
            else if (!_told) { _told = true; s = "Perf: the headset gives no processor / graphics times here"; }
            _gpu = _cpu = 0; _n = _gpuN = _cpuN = 0;
            return s;
        }
    }
}
