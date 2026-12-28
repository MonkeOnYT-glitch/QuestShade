using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using MelonLoader;
using MelonLoader.Utils;

namespace QuestShade
{
    // Timeline comes with QuestShade: Timeline Overhaul by d3adlight, based on Timeline by notnotnotswipez (see timeline/).
    // It is a normal Timeline.dll inside this one. If you have a Timeline mod of your own, that one is used and this stays asleep.
    internal static class TimelineHost
    {
        public const string Site = "https://d3adlight.github.io/Timeline-Overhaul/";
        private const string Resource = "QuestShade.Timeline.dll";

        public static bool BuiltIn { get; private set; }
        public static string OwnVersion { get; private set; } // set when your own Timeline mod is used
        private static string _ownFile;
        private static MelonAssembly _loaded; // the built-in one, loaded but not started yet
        public static string Why { get; private set; } // why there is no Timeline this time, for the menu

        private static bool IsHere(string name) => AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == name);
        private static string Guard => Path.Combine(MelonEnvironment.UserDataDirectory, "QuestShade", "timeline.try");
        private static int Tries()
        {
            string was = File.Exists(Guard) ? File.ReadAllText(Guard).Trim() : "", me = Mod.BuildVersion + " ";
            return was.StartsWith(me) && int.TryParse(was.Substring(me.Length), out int n) ? n : 0;
        }

        // All mods are loaded, none has started. Right after this MelonLoader looks through every mod's classes. A mod that builds on Timeline
        // (Timeline Colliders) and doesn't find it then never finds it: .NET remembers that for as long as the game runs. So it's loaded here and
        // started in Start(). The game itself isn't ready yet: nothing of Unity may be used here.
        public static void Prepare()
        {
            if (OperatingSystem.IsWindows()) return; // Quest only
            try { if (IsHere("BoneLib") && !IsHere("Timeline") && Tries() < 2) _loaded = Load(); }
            catch (Exception e) { Mod.Log.Warning("Timeline: couldn't load the built-in one early: " + (e.InnerException ?? e)); }
        }

        public static void Start(bool boneLib)
        {
            if (!boneLib) { Why = "Timeline needs BoneLib"; Mod.Log.Msg("Timeline: needs BoneLib, not started"); return; }
            string guard = Guard;
            try
            {
                if (_loaded == null && IsHere("Timeline")) { Own(); return; }
                // The game closed while it was starting: twice with the same version, and it stays off until the next one.
                int tries = Tries();
                if (tries >= 2) { Why = "Timeline is off: the game closed twice while it was starting"; Mod.Log.Warning($"Timeline: the game closed twice while it was starting, so it stays off. To try again delete {guard}"); return; }
                File.WriteAllText(guard, $"{Mod.BuildVersion} {tries + 1}");
                var sw = System.Diagnostics.Stopwatch.StartNew();
                bool early = _loaded != null;
                Begin(_loaded ??= Load());
                File.Delete(guard);
                Mod.Log.Msg($"Timeline: the built-in one is {(BuiltIn ? "on" : "NOT on")} ({sw.ElapsedMilliseconds} ms{(early ? "" : ", loaded late: add-ons for Timeline may not work this time")}). Timeline Overhaul by d3adlight, based on Timeline by notnotnotswipez");
            }
            catch (Exception e)
            {
                Why = "Timeline didn't start (see the log)"; Mod.Log.Warning("Timeline: the built-in one didn't start: " + (e.InnerException ?? e));
                try { File.Delete(guard); } catch { }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static MelonAssembly Load()
        {
            byte[] dll;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(Resource))
            {
                if (s == null) throw new FileNotFoundException("it's missing from QuestShade.dll");
                using var m = new MemoryStream((int)s.Length); s.CopyTo(m); dll = m.ToArray();
            }
            var asm = MelonAssembly.LoadRawMelonAssembly("Timeline.dll", dll);
            return asm ?? throw new InvalidOperationException("MelonLoader couldn't load it (see above)");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Begin(MelonAssembly asm)
        {
            foreach (var melon in asm.LoadedMelons.ToArray())
            {
                if (!melon.Register()) continue;
                // MelonLoader is in the middle of starting everybody. A mod that joins now gets every later call, but not this first one.
                melon.OnInitializeMelon();
                BuiltIn = true;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Own()
        {
            OwnVersion = "?";
            foreach (var a in MelonAssembly.LoadedAssemblies)
            {
                if (a.Assembly.GetName().Name != "Timeline") continue;
                _ownFile = a.Location;
                if (a.LoadedMelons.Count > 0) OwnVersion = a.LoadedMelons[0].Info.Version;
            }
            if (string.IsNullOrEmpty(_ownFile) || !File.Exists(_ownFile)) _ownFile = Path.Combine(MelonEnvironment.ModsDirectory, "Timeline.dll");
            Mod.Log.Msg($"Timeline: using your own Timeline mod ({OwnVersion}), the built-in one stays off");
        }

        // Puts your own Timeline mod to sleep by giving its file another name. Nothing is deleted.
        public static string UseBuiltIn()
        {
            try
            {
                if (_ownFile == null || !File.Exists(_ownFile)) return "Couldn't find your Timeline.dll. Take it out of the Mods folder yourself";
                string to = _ownFile + ".off"; for (int i = 2; File.Exists(to); i++) to = _ownFile + ".off" + i;
                File.Move(_ownFile, to);
                Mod.Log.Msg($"Timeline: {_ownFile} is now {Path.GetFileName(to)}, the built-in one starts with the next launch");
                _ownFile = null;
                return "Done. Restart BONELAB to get the built-in Timeline. Your old file is still there as " + Path.GetFileName(to);
            }
            catch (Exception e) { Mod.Log.Warning("Timeline: couldn't put your own one to sleep: " + e.Message); return "That didn't work: " + e.Message; }
        }
    }
}
