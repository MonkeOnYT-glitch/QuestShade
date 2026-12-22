using System;
using System.IO;

namespace QuestShade
{
    // Guarded start, only on the hotfix build. A hard crash leaves nothing in the log, so the step QuestShade is at is kept in a small file until
    // the game has been running for a while. If that file is still there on the next launch, the log says where the last one ended.
    // Two launches in a row that ended in QuestShade's steps: it sits one launch out, and notes whether the game got through that one without it.
    internal static class StartGuard
    {
        public const string OtherMods = "other mods starting (QuestShade was done)", Waiting = "game loading (QuestShade was waiting)",
            Drawing = "effects on, drawing", NoEffects = "running, effects off",
            OutEnded = "QuestShade was off, the game ended within a minute", OutFine = "QuestShade was off, the game ran fine";
        private const float Settled = 20f, Quiet = 5f; // seconds with the player's own camera up

        private static string _file, _nowFile, _step;
        private static int _ours;
        private static float _since = -1f, _anySince = -1f; private static string _version;
        private static FileStream _now; private static char _at;

        public static bool On { get; private set; }
        public static bool SitOut { get; private set; } // this launch runs without QuestShade
        public static string Last { get; private set; } // where the last launch ended, null when it was fine
        public static char LastAt { get; private set; } // what QuestShade's code was doing at that moment: see In()
        // The first seconds in a level on the hotfix: only what has to run does. Measuring, menu highlights and NPC colours come right after.
        public static bool Calm { get; private set; } = true;

        // A step in which only QuestShade's own start-up code runs. While drawing, the game and every other mod run too.
        private static bool Own(string step) => !Shared(step) && !Elsewhere(step);
        private static bool Shared(string step) => step == Drawing || step == NoEffects;
        private static bool Elsewhere(string step) => step == OtherMods || step == Waiting || step == OutEnded || step == OutFine;

        public static string Verdict
        {
            get
            {
                if (Last == null) return null;
                if (Last == OutEnded) return "The game ended early WITHOUT QuestShade as well, so QuestShade isn't the cause (unless you closed the game yourself).";
                if (Last == OutFine) return "The game ran fine without QuestShade, so QuestShade is probably part of the crash. Please send this log on Discord.";
                if (Elsewhere(Last)) return "QuestShade wasn't doing anything then, so look at the other mods first.";
                if (Own(Last)) return "That is inside QuestShade, please send this log on Discord.";
                switch (LastAt)
                {
                    case '-': return "QuestShade's code was NOT running at that moment: it was the game, another mod, or the graphics driver.";
                    case '?': return "That can be QuestShade, the game or another mod. Please send this log on Discord.";
                    default: return $"QuestShade's code was running ({Part(LastAt)}). Please send this log on Discord.";
                }
            }
        }

        private static string Part(char c)
        {
            switch (c)
            {
                case 'U': return "its per-frame update";
                case 'e': return "finding the camera and setting up the effects";
                case 'n': return "nullbody glow";
                case 'v': return "blood, menu look and world effects";
                case 'i': return "controls";
                case 'm': return "menus and notifications";
                case 'L': return "its late update";
                case 'c': return "in-game camera";
                case 't': return "Timeline and menu highlights";
                case 'l': return "loading screen";
                case 'p': return "warming up the in-game camera";
                case 's': return "shadows";
                case 'd': return "measuring the frame rate";
                case 'C': return "preparing a camera to draw";
                default: return "part " + c;
            }
        }

        // Is there something from the last launch to look into?
        public static bool Unfinished(string folder) { try { return File.Exists(Path.Combine(folder, "starting.txt")); } catch { return false; } }

        // closed = Android says the last launch was closed by hand (or by the headset), so it doesn't count as a crash.
        public static void Begin(string folder, string version, bool closed)
        {
            _version = version; _anySince = -1f; Calm = true;
            On = true; SitOut = false; Last = null; LastAt = '?'; _step = null; _ours = 0; _since = -1f; _at = '?';
            _file = Path.Combine(folder, "starting.txt"); _nowFile = Path.Combine(folder, "starting-now.txt");
            CloseNow();
            try
            {
                if (File.Exists(_file))
                {
                    var t = File.ReadAllText(_file).Split('\n');
                    int.TryParse(t[0], out _ours);
                    if (t.Length < 3 || t[2].Trim() != version) _ours = 0; // crashes of an older QuestShade don't count against this one
                    Last = t.Length > 1 ? t[1].Trim() : "";
                    if (Last.Length == 0) Last = null;
                    if (Last != null && File.Exists(_nowFile)) { var n = File.ReadAllText(_nowFile); if (n.Length > 0) LastAt = n[0]; }
                    if (Last == OutFine) _ours = 1; // one more crash is enough to sit out again
                    else if (Last != null && !closed) _ours = Elsewhere(Last) ? 0 : _ours + 1;
                }
            }
            catch { }
            try { File.Delete(_nowFile); } catch { }
            if (_ours < 2) return;
            SitOut = true; On = false;
            Write(OutEnded);
        }

        public static void Step(string step)
        {
            if (!On || step == _step) return;
            _step = step; Write(step);
            if (!Shared(step)) { CloseNow(); return; }
            if (_now == null) { try { _now = new FileStream(_nowFile, FileMode.Create, FileAccess.Write, FileShare.Read, 1); _at = '?'; } catch { } }
        }

        // Which part of QuestShade is running: U = update, L = late update, C = preparing a camera, - = none of it. One byte, only during the start.
        public static char In(char part)
        {
            char was = _at == '?' ? '-' : _at;
            if (_now == null || part == _at) return was;
            _at = part;
            try { _now.Position = 0; _now.WriteByte((byte)part); _now.Flush(); } catch { CloseNow(); }
            return was;
        }

        // Once the player's own camera is up and nothing happened for a while, the start counts as fine. The loading room before the first
        // level has a camera too: that one doesn't count, unless nothing else comes for minutes.
        public static void Tick(bool cameraUp, bool playing, float now)
        {
            if (!On) return;
            if (!cameraUp) { _since = _anySince = -1f; Calm = false; return; }
            if (_anySince < 0f) _anySince = now;
            if (playing) { if (_since < 0f) _since = now; } else _since = -1f;
            Calm = playing && now - _since > Quiet;
            if (playing && now - _since > Settled || now - _anySince > 180f) Finish();
        }

        // For a launch without QuestShade: a minute and a quarter in, the game clearly started.
        public static void TickOut(float now) { if (SitOut && now > 75f) { SitOut = false; Write(OutFine); } }

        public static void Finish()
        {
            if (!On) return;
            On = false; Calm = true; CloseNow();
            try { File.Delete(_file); } catch { }
            try { File.Delete(_nowFile); } catch { }
        }

        private static void CloseNow() { try { _now?.Dispose(); } catch { } _now = null; }
        private static void Write(string step) { try { File.WriteAllText(_file, _ours + "\n" + step + "\n" + _version); } catch { } }
    }
}
