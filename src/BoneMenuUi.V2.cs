using System;
using System.Runtime.CompilerServices;
using BoneLib.BoneMenu;
using UnityEngine;

namespace QuestShade
{
    // Menu pages added in 2.0: performance modes and blood.
    internal static class MenuV2
    {
        private static readonly Color Info = new Color(1f, 0.75f, 0.35f);
        private static readonly FunctionElement[] _perf = new FunctionElement[4];
        private static Page _blood;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Performance(Page root, Mod mod, Config cfg)
        {
            var perf = root.CreatePage("Performance", Color.white, 0, true);
            string[] names = { "", "Max FPS", "Balanced", "Best looking" };
            for (int i = 1; i < 4; i++)
            {
                int m = i;
                _perf[i] = perf.CreateFunction(names[i], Color.white, () =>
                {
                    cfg.ApplyPerfMode((PerfMode)m); mod.RefreshCamera(); mod.ReapplyEffects(); Lighting.Reapply(); Mark(_perf, m);
                    BoneMenuUi.Notify(names[m] + " is on. Switches in the other pages may still show their old state until you restart.", 4f);
                });
            }
            Mark(_perf, (int)cfg.Perf);
            perf.CreateBool("Dynamic performance", Color.white, cfg.DynamicPerf, v => { cfg.DynamicPerf = v; cfg.SaveMenuSettings(); });
            perf.CreateBool("Smooth head turning (72 Hz when slow)", Color.white, cfg.SmoothTurning, v => { cfg.SmoothTurning = v; cfg.SaveMenuSettings(); });
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void BloodPage(Page world, Config cfg)
        {
            _blood = world.CreatePage("Blood", new Color(1f, 0.4f, 0.4f), 0, true);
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

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void NullbodyPage(Page world, Config cfg)
        {
            void Save() => cfg.SaveMenuSettings();
            var page = world.CreatePage("Nullbodies", new Color(0.72f, 0.32f, 1f), 0, true);
            page.CreateBool("Glowing Nullbodies", Color.white, cfg.NullbodyGlow, v => { cfg.NullbodyGlow = v; Save(); });
            page.CreateString("Colour code", Color.white, Config.Hex(cfg.NullbodyColor), v =>
            {
                var t = (v ?? "").Trim(); if (t.Length == 6) t = "#" + t;
                if (ColorUtility.TryParseHtmlString(t, out var c)) { cfg.NullbodyColor = c; cfg.NullbodyGlow = true; Save(); }
                else BoneMenuUi.Notify("Type a colour like #26E6FF", 3f);
            });
            foreach (var (name, col) in Colours)
            {
                if (name == "Black") continue; // can't glow
                var c = name == "Purple" ? new Color(0.72f, 0.32f, 1f) : col; var n = name;
                page.CreateFunction(n, c, () => { cfg.NullbodyColor = c; cfg.NullbodyGlow = true; Save(); BoneMenuUi.Notify("Nullbodies: " + n, 1.5f); });
            }
        }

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
            var pick = _blood.CreatePage("Pick a colour", Color.white, 0, true);
            foreach (var (name, col) in Colours)
            {
                var c = col; var n = name;
                pick.CreateFunction(n, n == "Black" ? Color.gray : c, () => { cfg.BloodColor = c; cfg.BloodOn = true; Save(); BoneMenuUi.Notify("Blood: " + n, 1.5f); });
            }
            var tex = _blood.CreatePage("Your own texture", Color.white, 0, true);
            tex.CreateFunction("How to add one", Info, () => BoneMenuUi.Notify("Put .png files in UserData/QuestShade/Blood, then restart the game. They show up here.", 6f));
            tex.CreateFunction("None (the game's shapes)", Color.white, () => { cfg.BloodTexture = ""; Save(); });
            foreach (var f in QuestShade.Blood.Files()) { var file = f; tex.CreateFunction(file, Color.cyan, () => { cfg.BloodTexture = file; cfg.BloodOn = true; Save(); BoneMenuUi.Notify("Blood texture: " + file, 2f); }); }
        }
    }
}
