using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace QuestShade
{
    // Where QuestShade and QS Extras meet. Extras is its own mod (extras/ in the repository): blood, Nullbodies, slow-mo, hiding your body and more.
    // It finds this class by its name while the game runs, so both mods work without the other one, and people can have different versions of them.
    // That's why names and types in here must stay as they are: add, never change.
    // Clouds, wet floors, hurt effects, the flashlight boost and what slow-mo does to the picture are still drawn by QuestShade (they're part of its
    // final pass), but they are off until Extras says otherwise.
    public static class ExtrasLink
    {
        // ---------- QuestShade tells Extras ----------
        public static bool Ready;                         // QuestShade is running
        public static bool Banned;                        // banned from the whole mod: Extras stays off too
        public static Func<int> HeadsetLayer, LensLayer;  // layers only your eyes / only the in-game camera see, -1 = none
        public static Func<bool> NpcsKnown;               // is Npcs kept up to date (it comes from the shadows)
        public static List<Transform> Npcs => Shadows.Npcs;
        public static int PerfPicks; public static bool PerfMax; // counts up when somebody picks a performance mode
        public static Action<string, string, float> Say;  // title, message, seconds

        // ---------- Extras tells QuestShade ----------
        public static bool Here;                          // Extras runs
        public static object MenuRoot;                    // its BoneMenu page gets the same look
        public static Action<bool> BeginCamera;           // before a camera draws (true = the headset)

        // Settings of the things QuestShade draws. They live in Extras.ini, not in QuestShade.ini.
        public static void Set(string name, float v)
        {
            var c = Cfg; if (c == null) return;
            switch (name)
            {
                case "Wet": c.Wet = Mathf.Clamp01(v); break;
                case "Clouds": c.Clouds = Mathf.Clamp01(v); break;
                case "CloudSpeed": c.CloudSpeed = Mathf.Clamp(v, 0f, 5f); break;
                case "HeadsetHurt": c.HeadsetHurt = v > 0.5f; break;
                case "FlashlightBoost": c.FlashlightBoost = Mathf.Clamp(v, 0f, 2f); break;
                case "SlowMoZoom": c.SlowMoZoom = v > 0.5f; break;
                case "SlowFx": c.SlowFx = v > 0.5f; Changed?.Invoke(); break;
                case "SlowFxFringe": c.SlowFxFringe = Mathf.Clamp01(v); Changed?.Invoke(); break;
                case "SlowFxSaturation": c.SlowFxSaturation = Mathf.Clamp(v, -1f, 1f); Changed?.Invoke(); break;
                case "SlowFxGrain": c.SlowFxGrain = Mathf.Clamp01(v); Changed?.Invoke(); break;
                case "SlowFxVignette": c.SlowFxVignette = Mathf.Clamp01(v); Changed?.Invoke(); break;
            }
        }

        // ---------- QuestShade's own side ----------
        internal static Config Cfg; internal static Action Changed;

        internal static void Camera(bool head)
        {
            if (BeginCamera == null) return;
            try { BeginCamera(head); } catch (Exception e) { BeginCamera = null; Mod.Log.Warning("QS Extras, before a camera draws: " + e.Message); }
        }

        private const string Dll = "QuestShadeExtras.dll";
        internal static bool Installed
        {
            get
            {
                if (Here) return true;
                try { if (File.Exists(Path.Combine(MelonLoader.Utils.MelonEnvironment.ModsDirectory, Dll))) return true; } catch { }
                return AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "QuestShadeExtras");
            }
        }

#if !THUNDERSTORE
        // People who had QuestShade before 2.1.0 got the update without Extras. Told once where their blood and Nullbodies went.
        internal static string MovedNote()
        {
            try
            {
                if (Installed) return null;
                var seen = Path.Combine(Config.Root, "extras-note.txt");
                if (File.Exists(seen) || !File.ReadAllText(Config.MainIniPath).Contains("NullbodyGlow")) return null; // the old settings say somebody had them
                File.WriteAllText(seen, "Told that blood, Nullbodies and slow-mo moved to QS Extras.");
                return "Blood, Nullbodies, slow-mo and more are their own mod now. Want them? QuestShade menu, Download QS Extras";
            }
            catch { return null; }
        }
#endif
    }
}
