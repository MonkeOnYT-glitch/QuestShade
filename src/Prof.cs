using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using UnityEngine;

namespace QuestShade
{
    // Where QuestShade's CPU time goes: each big part of the frame is timed, and every 10 seconds the log gets the top
    // costs (average and worst ms per frame). Cheap enough to leave on: two timestamp reads per section.
    internal static class Prof
    {
        private sealed class Slot { public double Sum, Max; }
        private static readonly Dictionary<string, Slot> _slots = new Dictionary<string, Slot>();
        private static int _frames; private static float _next = 30f, _since = -1f;
        private static readonly double ToMs = 1000.0 / Stopwatch.Frequency;

        // The slowest part of this frame, for the line about a stutter.
        private static double _topMs; private static string _top;
        public static string Slowest => _topMs >= 3 ? $", mostly {_top} {_topMs:0.0}" : "";

        public static long Now => Stopwatch.GetTimestamp();

        public static void Add(string name, long start)
        {
            double ms = (Stopwatch.GetTimestamp() - start) * ToMs;
            if (!_slots.TryGetValue(name, out var s)) _slots[name] = s = new Slot();
            s.Sum += ms; if (ms > s.Max) s.Max = ms;
            if (ms > _topMs) { _topMs = ms; _top = name; }
        }

        public static void EndFrame()
        {
            _frames++; _topMs = 0; _top = null;
            float now = Time.unscaledTime;
            if (_since < 0f) { _since = now; _frames = 0; }
            if (now < _next) return;
            _next = now + 10f;
            if (_frames > 0 && _slots.Count > 0)
            {
                var list = new List<KeyValuePair<string, Slot>>(_slots);
                list.Sort((a, b) => b.Value.Sum.CompareTo(a.Value.Sum));
                var sb = new StringBuilder($"Perf: {_frames / Mathf.Max(0.001f, now - _since):0} fps. Perf breakdown (avg / worst ms per frame): ");
                for (int i = 0; i < list.Count && i < 8; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(list[i].Key).Append(' ').Append((list[i].Value.Sum / _frames).ToString("0.00")).Append(" / ").Append(list[i].Value.Max.ToString("0.0"));
                }
                Mod.Log.Msg(sb.ToString());
                var t = Timing.Report((now - _since) * 1000f / _frames); if (t != null) Mod.Log.Msg(t);
                var w = Frames.Report(); if (w != null) Mod.Log.Msg(w);
            }
            _slots.Clear(); _frames = 0; _since = now;
        }
    }
}
