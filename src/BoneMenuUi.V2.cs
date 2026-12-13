using System;
using System.Runtime.CompilerServices;
using BoneLib.BoneMenu;
using UnityEngine;

namespace QuestShade
{
    // Menu pages added in 2.0: performance modes, hand lock and blood.
    internal static class MenuV2
    {
        private static readonly Color Info = new Color(1f, 0.75f, 0.35f);
        private static readonly FunctionElement[] _perf = new FunctionElement[4], _lock = new FunctionElement[3];
        private static Page _blood;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Performance(Page root, Mod mod, Config cfg)
        {
            var perf = root.CreatePage("Performance (more fps)", Color.white, 8, true);
            string[] names = { "Custom (your own settings)", "Max FPS", "Balanced", "Best looking" };
            for (int i = 0; i < 4; i++)
            {
                int m = i;
                _perf[i] = perf.CreateFunction(names[i], Color.white, () =>
                {
                    cfg.ApplyPerfMode((PerfMode)m); mod.RefreshCamera(); mod.ReapplyEffects(); Lighting.Reapply(); Mark(_perf, m);
                    BoneMenuUi.Notify(m == 0 ? "Nothing changed: your settings are yours" : names[m] + " is on. Switches in the other pages may still show their old state until you restart.", 4f);
                });
            }
            Mark(_perf, (int)cfg.Perf);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void LockHand(Page lk, Config cfg)
        {
            lk.CreateFunction("What's this?", Info, () => BoneMenuUi.Notify("The camera stays on that hand until you turn this off. If that hand holds a gun, its trigger only shoots the gun.", 6f));
            string[] hands = { "Off", "Left hand", "Right hand" };
            for (int i = 0; i < 3; i++) { int h = i; _lock[i] = lk.CreateFunction(hands[i], Color.white, () => { cfg.LockHand = h; cfg.SaveMenuSettings(); Mark(_lock, h); }); }
            Mark(_lock, cfg.LockHand);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void BloodPage(Page world, Config cfg)
        {
            _blood = world.CreatePage("Blood", new Color(1f, 0.4f, 0.4f), 8, true);
            Blood(cfg);
        }

        private static void Mark(FunctionElement[] list, int on)
        {
            for (int i = 0; i < list.Length; i++) if (list[i] != null) list[i].ElementColor = i == on ? Color.green : Color.white;
        }

        private static readonly (string, Color)[] Colours =
        {
            ("Red", new Color(0.8f, 0.02f, 0.02f)), ("Cyan", new Color(0.15f, 0.9f, 1f)), ("Blue", new Color(0.1f, 0.25f, 1f)), ("Green", new Color(0.15f, 0.9f, 0.2f)),
            ("Purple", new Color(0.6f, 0.15f, 1f)), ("Pink", new Color(1f, 0.35f, 0.75f)), ("Orange", new Color(1f, 0.45f, 0.05f)), ("Yellow", new Color(1f, 0.85f, 0.1f)), ("White", Color.white), ("Black", new Color(0.02f, 0.02f, 0.02f)),
        };

        private static void Blood(Config cfg)
        {
            void Save() => cfg.SaveMenuSettings();
            _blood.CreateBool("Custom blood", Color.white, cfg.BloodOn, v => { cfg.BloodOn = v; Save(); });
            _blood.CreateFloat("Glow", Color.white, cfg.BloodGlow, 0.25f, 0f, 5f, v => { cfg.BloodGlow = v; Save(); });
            _blood.CreateString("Colour code", Color.white, Config.Hex(cfg.BloodColor), v =>
            {
                var t = (v ?? "").Trim(); if (t.Length == 6) t = "#" + t;
                if (ColorUtility.TryParseHtmlString(t, out var c)) { cfg.BloodColor = c; cfg.BloodOn = true; Save(); }
                else BoneMenuUi.Notify("Type a colour like #26E6FF", 3f);
            });
            var pick = _blood.CreatePage("Pick a colour", Color.white, 8, true);
            foreach (var (name, col) in Colours)
            {
                var c = col; var n = name;
                pick.CreateFunction(n, n == "Black" ? Color.gray : c, () => { cfg.BloodColor = c; cfg.BloodOn = true; Save(); BoneMenuUi.Notify("Blood: " + n, 1.5f); });
            }
            var tex = _blood.CreatePage("Your own texture", Color.white, 8, true);
            tex.CreateFunction("How to add one", Info, () => BoneMenuUi.Notify("Put .png files in UserData/QuestShade/Blood, then restart the game. They show up here.", 6f));
            tex.CreateFunction("None (the game's shapes)", Color.white, () => { cfg.BloodTexture = ""; Save(); });
            foreach (var f in QuestShade.Blood.Files()) { var file = f; tex.CreateFunction(file, Color.cyan, () => { cfg.BloodTexture = file; cfg.BloodOn = true; Save(); BoneMenuUi.Notify("Blood texture: " + file, 2f); }); }
        }
    }
}
