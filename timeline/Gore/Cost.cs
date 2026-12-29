#nullable disable
using System;
using System.Diagnostics;

namespace TimelineGore
{
    // How long every part takes, written to the log now and then while there is something to do.
    internal static class Cost
    {
        public const int Actors = 0, Flying = 1, Drawing = 2, Stains = 3, Shots = 4, Reactions = 5;
        private static readonly string[] _names = { "actors", "drops flying", "drops drawn", "stains", "shots", "reactions" };
        private static readonly long[] _spent = new long[6], _worst = new long[6];
        private static int _frames, _mostDrops; private static long _next;

        public static long Start => Stopwatch.GetTimestamp();
        public static void Add(int part, long since) { long d = Stopwatch.GetTimestamp() - since; _spent[part] += d; if (d > _worst[part]) _worst[part] = d; }

        // Which part of a slow shot was slow.
        private static readonly (string name, long at)[] _marks = new (string, long)[24]; private static int _marked;
        public static void Mark(string name) { if (_marked < _marks.Length) _marks[_marked++] = (name, Stopwatch.GetTimestamp()); }
        public static void Shot(long since)
        {
            double ms = 1000.0 / Stopwatch.Frequency, all = (Stopwatch.GetTimestamp() - since) * ms;
            if (all > 12) { string text = ""; long last = since; for (int i = 0; i < _marked; i++) { text += $"{(i > 0 ? ", " : "")}{_marks[i].name} {(_marks[i].at - last) * ms:0.0}"; last = _marks[i].at; } Mod.Log.Msg($"Slow shot: {all:0} ms ({text})"); }
            _marked = 0;
        }

        public static void Tick(int drops)
        {
            _frames++; if (drops > _mostDrops) _mostDrops = drops;
            long now = Environment.TickCount64;
            if (now < _next) return;
            if (_next != 0 && _frames > 0)
            {
                double ms = 1000.0 / Stopwatch.Frequency, all = 0; string text = "";
                for (int i = 0; i < _spent.Length; i++) { all += _spent[i] * ms / _frames; text += $"{(i > 0 ? ", " : "")}{_names[i]} {_spent[i] * ms / _frames:0.00} / {_worst[i] * ms:0.0}"; }
                if (all > 0.1) Mod.Log.Msg($"Time: {all:0.00} ms per frame (average / worst: {text}), up to {_mostDrops} drops");
            }
            _next = now + 10000; _frames = 0; _mostDrops = 0; Array.Clear(_spent); Array.Clear(_worst);
        }
    }
}
