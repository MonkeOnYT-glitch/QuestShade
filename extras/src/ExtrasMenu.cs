using System;
using System.IO;
using System.Runtime.CompilerServices;
using BoneLib.BoneMenu;
using BoneLib.Notifications;
using UnityEngine;

namespace QuestShadeExtras
{
    // BoneMenu > QS Extras.
    internal static class ExtrasMenu
    {
        private static readonly Color Info = new Color(1f, 0.75f, 0.35f), Warm = new Color(1f, 0.85f, 0.5f), Purple = new Color(0.72f, 0.32f, 1f);
        private static readonly FunctionElement[] _slow = new FunctionElement[4];
        private static int _marked = -1;
        private static Config _cfg; private static Action _save;

        private static readonly (string, Color)[] Colours =
        {
            ("Red", new Color(0.8f, 0.02f, 0.02f)), ("Cyan", new Color(0.15f, 0.9f, 1f)), ("Blue", new Color(0.1f, 0.25f, 1f)), ("Green", new Color(0.15f, 0.9f, 0.2f)),
            ("Purple", new Color(0.6f, 0.15f, 1f)), ("Pink", new Color(1f, 0.35f, 0.75f)), ("Orange", new Color(1f, 0.45f, 0.05f)), ("Yellow", new Color(1f, 0.85f, 0.1f)), ("White", Color.white), ("Black", new Color(0.02f, 0.02f, 0.02f)),
        };

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Page Root() => Page.Root.CreatePage("QS Extras", Purple, 0, true);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void OnlySay(string text) => Root().CreateFunction(text, Info, () => { });

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Build(Config cfg, Action save)
        {
            _cfg = cfg; _save = save;
            var root = Root(); bool qs = Link.State == Link.With.QuestShade && Link.Ready;
            Link.Menu(root);
            void Try(string what, Action a) { try { a(); } catch (Exception e) { Mod.Log.Warning($"Menu, {what}: {e}"); } }
            Try("Blood", () => Blood(root));
            Try("Nullbodies", () => Nullbodies(root));
            Try("Slow-mo", () => Slow(root, qs));
            Try("the rest", () =>
            {
                root.CreateBool("Hide your own body", Color.white, cfg.HideSelf, v => { cfg.HideSelf = v; save(); });
                root.CreateBool("Flashlight beams", Color.white, cfg.FlashlightBeams, v => { cfg.FlashlightBeams = v; save(); });
                if (!qs) { root.CreateFunction("More with QuestShade", Info, () => Notify("Clouds, wet floors, hurt effects and brighter flashlights are drawn by QuestShade. Install it to get them here.", 5f)); return; }
                root.CreateFloat("Flashlight boost", Color.white, cfg.FlashlightBoost, 0.25f, 0f, 2f, v => { cfg.FlashlightBoost = v; save(); });
                root.CreateBool("Hurt effects", Color.white, cfg.HeadsetHurt, v => { cfg.HeadsetHurt = v; save(); });
                root.CreateFloat("Clouds", Color.white, cfg.Clouds, 0.1f, 0f, 1f, v => { cfg.Clouds = v; save(); });
                root.CreateFloat("Wet floors", Color.white, cfg.Wet, 0.1f, 0f, 1f, v => { cfg.Wet = v; save(); });
            });
        }

        private static void Code(Page p, Color now, Action<Color> set) => p.CreateString("Colour code", Color.white, Config.Hex(now), v =>
        {
            var t = (v ?? "").Trim(); if (t.Length == 6) t = "#" + t;
            if (ColorUtility.TryParseHtmlString(t, out var c)) { set(c); _save(); }
            else Notify("Type a colour like #26E6FF", 3f);
        });

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Blood(Page root)
        {
            var page = root.CreatePage("Blood", new Color(1f, 0.4f, 0.4f), 0, true);
            page.CreateBool("Custom blood", Color.white, _cfg.BloodOn, v => { _cfg.BloodOn = v; _save(); });
            page.CreateFloat("Glow", Color.white, _cfg.BloodGlow, 0.25f, 0f, 5f, v => { _cfg.BloodGlow = v; _save(); });
            Code(page, _cfg.BloodColor, c => { _cfg.BloodColor = c; _cfg.BloodOn = true; });
            var pick = page.CreatePage("Pick a colour", Color.white, 0, true);
            foreach (var (name, col) in Colours)
            {
                var c = col; var n = name;
                pick.CreateFunction(n, n == "Black" ? Color.gray : c, () => { _cfg.BloodColor = c; _cfg.BloodOn = true; _save(); Notify("Blood: " + n, 1.5f); });
            }
            var tex = page.CreatePage("Your own texture", Color.white, 0, true);
            tex.CreateFunction("How to add one", Info, () => Notify("Put .png files in UserData/QuestShade/Blood, then restart the game. They show up here.", 6f));
            tex.CreateFunction("None (the game's shapes)", Color.white, () => { _cfg.BloodTexture = ""; _save(); });
            foreach (var f in QuestShadeExtras.Blood.Files()) { var file = f; tex.CreateFunction(file, Color.cyan, () => { _cfg.BloodTexture = file; _cfg.BloodOn = true; _save(); Notify("Blood texture: " + file, 2f); }); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Nullbodies(Page root)
        {
            var page = root.CreatePage("Nullbodies", Purple, 0, true);
            page.CreateBool("Glowing Nullbodies", Color.white, _cfg.NullbodyGlow, v => { _cfg.NullbodyGlow = v; _save(); });
            Code(page, _cfg.NullbodyColor, c => { _cfg.NullbodyColor = c; _cfg.NullbodyGlow = true; });
            foreach (var (name, col) in Colours)
            {
                if (name == "Black") continue; // can't glow
                var c = name == "Purple" ? Purple : col; var n = name;
                page.CreateFunction(n, c, () => { _cfg.NullbodyColor = c; _cfg.NullbodyGlow = true; _save(); Notify("Nullbodies: " + n, 1.5f); });
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Slow(Page root, bool qs)
        {
            var slow = root.CreatePage("Slow-mo", Color.white, 0, true);
            for (int i = 0; i < 4; i++) { int lvl = i; _slow[i] = slow.CreateFunction(SlowMo.Names[i], i == 0 ? Color.green : Color.white, () => { SlowMo.Set(lvl); Mark(SlowMo.Level); Notify("Slow-mo: " + SlowMo.Names[SlowMo.Level], 1.2f); }); }
            if (!qs) return;
            slow.CreateBool("Camera zooms in while it's slow", Color.white, _cfg.SlowMoZoom, v => { _cfg.SlowMoZoom = v; _save(); });
            slow.CreateBool("Slow-mo effects (all)", Warm, _cfg.SlowFx, v => { _cfg.SlowFx = v; _save(); });
            Fx(slow, "Effect: dark edges", _cfg.SlowFxVignette, 0.35f, v => _cfg.SlowFxVignette = v);
            Fx(slow, "Effect: colour fringes", _cfg.SlowFxFringe, 0.4f, v => _cfg.SlowFxFringe = v);
            Fx(slow, "Effect: faded colours", _cfg.SlowFxSaturation, -0.35f, v => _cfg.SlowFxSaturation = v);
        }

        // One slow-mo effect: off = 0, on = the strength from Extras.ini (or the normal one if that was 0).
        private static void Fx(Page page, string name, float now, float normal, Action<float> set)
        {
            float on = now != 0f ? now : normal;
            page.CreateBool(name, Color.white, now != 0f, v => { set(v ? on : 0f); _save(); });
        }

        // The slow-mo that is on is green, also after a new level turned it off.
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Mark(int level)
        {
            if (level == _marked) return;
            _marked = level;
            for (int i = 0; i < _slow.Length; i++) if (_slow[i] != null) _slow[i].ElementColor = i == level ? Color.green : Color.white;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Notify(string msg, float seconds)
        {
            if (Link.Say(msg, seconds)) return; // QuestShade keeps its pop-ups out of your videos
            Notifier.Send(new Notification { Title = "QS Extras", Message = msg, Type = NotificationType.Information, PopupLength = seconds, ShowTitleOnPopup = true });
        }
    }
}
