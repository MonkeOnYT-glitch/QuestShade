using System;
using System.IO;

namespace QuestShade
{
    // Guarded start, only on the hotfix build. A hard crash leaves nothing in the log, so the step QuestShade is at is kept in a small file until
    // the game has been running for a while. If that file is still there on the next launch, the log says where the last one ended, and when that
    // was inside QuestShade twice in a row, QuestShade sits one launch out so the game can be played.
    internal static class StartGuard
    {
        public const string OtherMods = "other mods starting (QuestShade was done)", Waiting = "game loading (QuestShade was waiting)";
        private const float Settled = 20f; // seconds with the headset camera up

        private static string _file, _step;
        private static int _ours;
        private static float _since = -1f;

        public static bool On { get; private set; }
        public static bool SitOut { get; private set; } // this launch runs without QuestShade
        public static string Last { get; private set; } // where the last launch ended, null when it was fine
        public static bool LastWasOurs { get; private set; }

        private static bool IsOurs(string step) => step != OtherMods && step != Waiting;

        public static void Begin(string folder)
        {
            On = true; SitOut = false; Last = null; LastWasOurs = false; _step = null; _ours = 0; _since = -1f;
            _file = Path.Combine(folder, "starting.txt");
            try
            {
                if (File.Exists(_file))
                {
                    var t = File.ReadAllText(_file).Split('\n');
                    if (t.Length > 0) int.TryParse(t[0], out _ours);
                    Last = t.Length > 1 ? t[1].Trim() : "";
                    if (Last.Length == 0) Last = null;
                    if (Last != null) { LastWasOurs = IsOurs(Last); _ours = LastWasOurs ? _ours + 1 : 0; }
                }
            }
            catch { }
            if (_ours < 2) return;
            // One launch without QuestShade, then it tries again (one more crash is enough to sit out again).
            SitOut = true; On = false; _ours = 1;
            Write("");
        }

        public static void Step(string step)
        {
            if (!On || step == _step) return;
            _step = step; Write(step);
        }

        // Once the headset camera is up and nothing happened for a while, the start counts as fine.
        public static void Tick(bool cameraUp, float now)
        {
            if (!On) return;
            if (!cameraUp) { _since = -1f; return; }
            if (_since < 0f) _since = now;
            else if (now - _since > Settled) Finish();
        }

        public static void Finish()
        {
            if (!On) return;
            On = false;
            try { File.Delete(_file); } catch { }
        }

        private static void Write(string step) { try { File.WriteAllText(_file, _ours + "\n" + step); } catch { } }
    }
}
