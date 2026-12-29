#nullable disable
using System;
using System.Collections.Generic;
using System.IO;

namespace TimelineGore
{
    // A crash of the whole game can't be caught. So the first time a new part runs, a small file says what it is doing, and it is
    // emptied once that went well. If the file still says something at the next start, that part stays off until it's turned on by hand.
    internal static class Guard
    {
        public const string Layer = "blood layer", Drops = "flying drops", Stains = "stains", Reflexes = "reactions";

        private static readonly List<(string part, string step, long until)> _open = new List<(string, string, long)>();
        private static readonly HashSet<string> _proven = new HashSet<string>(), _off = new HashSet<string>();
        private static string _file;

        public static bool Off(string part) => _off.Contains(part);

        public static void Load(string file, string off)
        {
            _file = file;
            foreach (var p in off.Split(';')) if (p.Length > 0) _off.Add(p);
            if (!File.Exists(file)) return;
            var lines = File.ReadAllLines(file);
            File.Delete(file);
            if (lines.Length == 0) return;
            var last = lines[lines.Length - 1].Split('|'); // the one that did something last
            _off.Add(last[0]);
            Settings.SaveOff(string.Join(";", _off));
            Mod.Log.Warning($"The game closed last time during: {last[0]}, {(last.Length > 1 ? last[1] : "?")}. That part is off now.");
        }

        public static void Allow(string part) { if (_off.Remove(part)) Settings.SaveOff(string.Join(";", _off)); }

        public static void Step(string part, string step)
        {
            if (_proven.Contains(part)) return;
            foreach (var o in _open) if (o.part == part && (o.until != 0 || o.step == step)) return; // it got through once, or nothing new
            Mod.Log.Msg($"  {part}: {step}");
            _open.RemoveAll(o => o.part == part);
            _open.Add((part, step, 0));
            Write();
        }

        // Prepared but not used yet: quitting now is no crash, and nothing is proven either.
        // What is already waiting to be proven keeps waiting, unless it was only a rehearsal.
        public static void Pause(string part, bool rehearsal = false) { if (_open.RemoveAll(o => o.part == part && (rehearsal || o.until == 0)) > 0) Write(); }

        // Some of it only shows when the next pictures are drawn, so it has to last a little.
        public static void Done(string part)
        {
            int i = _open.FindIndex(o => o.part == part);
            if (i >= 0 && _open[i].until == 0) _open[i] = (part, _open[i].step, Environment.TickCount64 + 2000);
        }

        public static void Tick()
        {
            if (_open.Count == 0) return;
            long now = Environment.TickCount64;
            for (int i = _open.Count - 1; i >= 0; i--)
            {
                if (_open[i].until == 0 || now < _open[i].until) continue;
                _proven.Add(_open[i].part);
                Mod.Log.Msg($"  {_open[i].part}: works");
                _open.RemoveAt(i);
                Write();
            }
        }

        private static void Write()
        {
            if (_file == null) return;
            try { if (_open.Count == 0) File.Delete(_file); else File.WriteAllLines(_file, _open.ConvertAll(o => o.part + "|" + o.step)); }
            catch (Exception e) { Mod.Log.Warning("The crash guard can't write its file: " + e.Message); _file = null; }
        }
    }
}
