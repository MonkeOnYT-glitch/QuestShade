#nullable disable
using System;
using System.Collections.Generic;
using BoneLib.BoneMenu;
using MelonLoader;
using UnityEngine;

namespace TimelineGore
{
    // Blood, ragdolls and lasting wounds for Timeline's recorded actors.
    // Nothing is attached to an actor until it dies: hits are worked out from its bones at the moment of the shot or swing.
    // Used to be a mod of its own. Off until somebody turns it on in the menu.
    internal static class Mod
    {
        internal static readonly MelonLogger.Instance Log = new MelonLogger.Instance("Timeline_Gore");
        private static readonly Dictionary<string, int> _errors = new Dictionary<string, int>();

        private static bool _started, _lookedForOld;

        public static void Start(Page page)
        {
            Settings.Load();
            Try("the crash guard", () => Guard.Load(System.IO.Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "TimelineGore_running.txt"), Settings.TurnedOff));
            Settings.BuildMenu(page);

            // Not the scene callbacks: BONELAB loads and drops parts of a level while you play.
            BoneLib.Hooking.OnLevelUnloaded += () => Try("level change", () => { Stage.Forget(); Effects.Forget(); WoundLayer.Forget(); });
            BoneLib.Hooking.OnLevelLoaded += _ => { if (Settings.Enabled) GetReady(); };
            BoneLib.Hooking.OnPostFireGun += gun => Try("shot", () => Shooting.OnPlayerShot(gun));
            Timeline.WorldRecording.Recorders.GunRecorder.OnPlaybackGunFired += rec => Try("recorded shot", () => Shooting.OnRecordedShot(rec));

            var other = MelonPreferences.GetCategory("TimelineClones")?.GetEntry("Enabled");
            if (other != null && other.BoxedValue is bool on && on) Log.Warning("Timeline Colliders is also on. Turn it off, the two would fight over the same actors.");
            _started = true;
        }

        public static void GetReady() { Try("loading blood", Effects.Preload); Warm.Start(); }

        // TimelineGore.dll from before it was built in: everything would happen twice.
        private static void LookForOld()
        {
            _lookedForOld = true;
            foreach (var m in MelonBase.RegisteredMelons)
                if (m.Info?.Name == "Timeline Gore") { Settings.Enabled = false; Log.Warning("Remove TimelineGore.dll from the Mods folder, it is part of Timeline Overhaul now. The built-in one stays off until then."); }
        }


        public static void Update()
        {
            if (!_started) return;
            if (!_lookedForOld) Try("looking for the old mod", LookForOld);
            Guard.Tick();
            if (!Settings.Enabled) return;
            Try("timing", LongFrames.Tick);
            Try("preparing", Warm.Tick);
            Try("update", Stage.Tick);
        }

        public static void FixedUpdate()
        {
            if (Settings.Enabled && Stage.Actors.Count > 0) Try("reactions", Stage.FixedTick);
        }

        public static void LateUpdate()
        {
            if (Settings.Enabled && Stage.Actors.Count > 0) Try("flinching", Stage.LateTick);
        }

        // One bad hit must never stop the game or fill the log.
        private static int _depth;
        internal static void Try(string what, Action action)
        {
            long since = _depth++ == 0 ? Cost.Start : 0;
            try { action(); }
            catch (Exception e)
            {
                _errors.TryGetValue(what, out int n);
                _errors[what] = n + 1;
                if (n < 3) Log.Warning($"Error in {what}: {e}");
            }
            finally { if (--_depth == 0) LongFrames.Ours += Cost.Start - since; }
        }
    }

    internal static class Settings
    {
        public static bool Enabled, Blood, Wounds, SkinWounds, Ragdolls, Reactions, Melee, ActorsShoot, KeepHits;
        public static float Health, Amount; public static string TurnedOff;

        private static MelonPreferences_Category _cat;

        public static void Load()
        {
            _cat = MelonPreferences.CreateCategory("TimelineGore", "Timeline Gore");
            Enabled = Get("Enabled", false);
            Blood = Get("Blood", true);
            Wounds = Get("Wounds", true);
            Ragdolls = Get("Ragdolls", true);
            Reactions = Get("DeathReactions", true);
            SkinWounds = Get("WoundsInSkin", true);
            TurnedOff = Get("PartsOff", "");
            Melee = Get("Melee", true);
            ActorsShoot = Get("ActorsShootActors", true);
            KeepHits = Get("KeepHits", true);
            Health = Get("Health", 100f);
            Amount = Math.Clamp(Get("BloodAmount", 1f), 0.25f, 3f);
        }

        private static T Get<T>(string id, T def) => _cat.CreateEntry(id, def).Value;

        private static void Set<T>(string id, T value)
        {
            _cat.GetEntry<T>(id).Value = value;
            _cat.SaveToFile(false);
        }

        public static void SaveOff(string parts) { TurnedOff = parts; Set("PartsOff", parts); }

        public static void BuildMenu(Page page)
        {
            Color text = Timeline.Menu.MenuArt.Text;
            page.CreateBool("Enabled", text, Enabled, v => { Enabled = v; Set("Enabled", v); if (v) Mod.GetReady(); else Mod.Try("turning off", Stage.ResetAll); });
            page.CreateFunction("Heal Everyone", text, () => Mod.Try("healing", Stage.ClearHits));
            page.CreateBool("Blood", text, Blood, v => { Blood = v; Set("Blood", v); if (v) { Guard.Allow(Guard.Drops); Guard.Allow(Guard.Stains); } });
            page.CreateFloat("Blood Amount", text, Amount, 0.25f, 0.25f, 3f, v => { Amount = v; Set("BloodAmount", v); });
            page.CreateBool("Lasting Wounds", text, Wounds, v => { Wounds = v; Set("Wounds", v); });
            page.CreateBool("Ragdolls", text, Ragdolls, v => { Ragdolls = v; Set("Ragdolls", v); });
            page.CreateBool("Death Reactions", text, Reactions, v => { Reactions = v; Set("DeathReactions", v); if (v) Guard.Allow(Guard.Reflexes); });
            page.CreateBool("Wounds In The Skin", text, SkinWounds, v => { SkinWounds = v; Set("WoundsInSkin", v); if (v) { Guard.Allow(Guard.Layer); Mod.Try("loading blood", Effects.Preload); } });
            page.CreateBool("Melee Hits", text, Melee, v => { Melee = v; Set("Melee", v); });
            page.CreateBool("Actors Shoot Actors", text, ActorsShoot, v => { ActorsShoot = v; Set("ActorsShootActors", v); });
            page.CreateBool("Replay Your Hits", text, KeepHits, v => { KeepHits = v; Set("KeepHits", v); });
            page.CreateFloat("Actor Health", text, Health, 25f, 25f, 1000f, v => { Health = v; Set("Health", v); });
        }
    }
}
