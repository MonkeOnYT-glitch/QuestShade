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
        private const float Settled = 20f; // seconds with the headset camera up

        private static string _file, _nowFile, _step;
        private static int _ours;
        private static float _since = -1f;
        private static FileStream _now; private static char _at;

        public static bool On { get; private set; }
        public static bool SitOut { get; private set; } // this launch runs without QuestShade
        public static string Last { get; private set; } // where the last launch ended, null when it was fine
        public static char LastAt { get; private set; } // what QuestShade's code was doing at that moment: see In()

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
                    case 'U': return "QuestShade's code was running (its per-frame update). Please send this log on Discord.";
                    case 'L': return "QuestShade's code was running (camera and shadows). Please send this log on Discord.";
                    case 'C': return "QuestShade's code was running (preparing a camera to draw). Please send this log on Discord.";
                    case '-': return "QuestShade's code was NOT running at that moment: it was the game, another mod, or the graphics driver.";
                    default: return "That can be QuestShade, the game or another mod. Please send this log on Discord.";
                }
            }
        }

        public static void Begin(string folder)
        {
            On = true; SitOut = false; Last = null; LastAt = '?'; _step = null; _ours = 0; _since = -1f; _at = '?';
            _file = Path.Combine(folder, "starting.txt"); _nowFile = Path.Combine(folder, "starting-now.txt");
            CloseNow();
            try
            {
                if (File.Exists(_file))
                {
                    var t = File.ReadAllText(_file).Split('\n');
                    int.TryParse(t[0], out _ours);
                    Last = t.Length > 1 ? t[1].Trim() : "";
                    if (Last.Length == 0) Last = null;
                    if (Last != null && File.Exists(_nowFile)) { var n = File.ReadAllText(_nowFile); if (n.Length > 0) LastAt = n[0]; }
                    if (Last == OutFine) _ours = 1; // one more crash is enough to sit out again
                    else if (Last != null) _ours = Elsewhere(Last) ? 0 : _ours + 1;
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

        // Once the headset camera is up and nothing happened for a while, the start counts as fine.
        public static void Tick(bool cameraUp, float now)
        {
            if (!On) return;
            if (!cameraUp) { _since = -1f; return; }
            if (_since < 0f) _since = now;
            else if (now - _since > Settled) Finish();
        }

        // For a launch without QuestShade: a minute and a quarter in, the game clearly started.
        public static void TickOut(float now) { if (SitOut && now > 75f) { SitOut = false; Write(OutFine); } }

        public static void Finish()
        {
            if (!On) return;
            On = false; CloseNow();
            try { File.Delete(_file); } catch { }
            try { File.Delete(_nowFile); } catch { }
        }

        private static void CloseNow() { try { _now?.Dispose(); } catch { } _now = null; }
        private static void Write(string step) { try { File.WriteAllText(_file, _ours + "\n" + step); } catch { } }
    }
}
