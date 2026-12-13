using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using BoneLib.BoneMenu;
using UnityEngine;

namespace QuestShade
{
    // The "2.0" pages: everything people asked for in #v2-suggestions.
    internal static class MenuV2
    {
        private static readonly Color Info = new Color(1f, 0.75f, 0.35f);
        private static readonly FunctionElement[] _perf = new FunctionElement[4], _lock = new FunctionElement[3];
        private static Page _blood;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Build(Page root, Mod mod, Config cfg)
        {
            void Save() => cfg.SaveMenuSettings();
            void SaveFx() { cfg.SaveMenuSettings(); mod.ReapplyEffects(); }
            void SaveCam() { cfg.SaveMenuSettings(); mod.RefreshCamera(); }
            void Help(Page p, string title, string text) => p.CreateFunction(title, Info, () => BoneMenuUi.Notify(text, 6f));

            var v2 = root.CreatePage("2.0 (new)", RowSkin.Accent, 8, true);

            var cam = v2.CreatePage("Camera", Color.white, 8, true);
            Help(cam, "How to zoom by hand", "Hold the camera in one hand. With your other hand empty, hold its trigger and pull your hands apart to zoom in, or together to zoom out.");
            cam.CreateBool("Zoom by hand", Color.white, cfg.PinchZoom, v => { cfg.PinchZoom = v; Save(); });
            cam.CreateFloat("Steady (less shake)", Color.white, cfg.Steady, 0.1f, 0f, 1f, v => { cfg.Steady = v; Save(); });
            cam.CreateBool("Let go = it falls", Color.white, cfg.ThrowCamera, v => { cfg.ThrowCamera = v; Save(); });
            cam.CreateBool("Record button works any time", Color.white, cfg.QuickRecord, v =>
            {
                cfg.QuickRecord = v; Save();
                if (v) BoneMenuUi.Notify("Your record button (" + cfg.Record + ") now starts and stops video without holding the camera.", 5f);
            });
            cam.CreateBool("Record on after loading", Color.white, cfg.ResumeRecording, v => { cfg.ResumeRecording = v; Save(); });
            var light = cam.CreatePage("Camera light", Color.white, 8, true);
            light.CreateBool("Light on", Color.white, cfg.CamLight, v => { cfg.CamLight = v; Save(); });
            light.CreateFloat("Brightness", Color.white, cfg.CamLightPower, 0.2f, 0.2f, 3f, v => { cfg.CamLightPower = v; Save(); });
            var wrist = cam.CreatePage("Screen on your wrist", Color.white, 8, true);
            wrist.CreateBool("Show it", Color.white, cfg.WristPreview, v => { cfg.WristPreview = v; SaveCam(); });
            wrist.CreateBool("On the right wrist", Color.white, cfg.WristPreviewRight, v => { cfg.WristPreviewRight = v; SaveCam(); });
            var lk = cam.CreatePage("Lock camera to a hand", Color.white, 8, true);
            Help(lk, "What's this?", "The camera stays on that hand until you turn this off. If that hand holds a gun, its trigger only shoots the gun.");
            string[] hands = { "Off", "Left hand", "Right hand" };
            for (int i = 0; i < 3; i++) { int h = i; _lock[i] = lk.CreateFunction(hands[i], Color.white, () => { cfg.LockHand = h; Save(); Mark(_lock, h); }); }
            Mark(_lock, cfg.LockHand);
            var gun = cam.CreatePage("Gun cam", Color.white, 8, true);
            gun.CreateFunction("Use gun cam", Color.green, () => mod.SetCameraMode(CamMode.Gun, true));
            Help(gun, "What's this?", "The camera rides on the gun you're holding and looks down the barrel.");
            gun.CreateFloat("Height", Color.white, cfg.GunCamUp, 0.01f, -0.3f, 0.4f, v => { cfg.GunCamUp = v; Save(); });
            gun.CreateFloat("Back", Color.white, cfg.GunCamBack, 0.02f, -0.3f, 0.8f, v => { cfg.GunCamBack = v; Save(); });
            gun.CreateFloat("Side", Color.white, cfg.GunCamSide, 0.01f, -0.3f, 0.3f, v => { cfg.GunCamSide = v; Save(); });

            var head = v2.CreatePage("Headset", Color.white, 8, true);
            head.CreateBool("Effects in your headset", Color.white, cfg.HeadsetEffects, v =>
            {
                cfg.HeadsetEffects = v; SaveFx();
                BoneMenuUi.Notify(v ? "Presets show in your headset and on the camera" : "Presets only show on the camera now", 3f);
            });
            head.CreateBool("Hide your own body", Color.white, cfg.HideSelf, v => { cfg.HideSelf = v; Save(); });
            head.CreateFloat("Motion blur", Color.white, cfg.HeadsetBlur, 0.1f, 0f, 1f, v => { cfg.HeadsetBlur = v; SaveFx(); });
            head.CreateFloat("Lens dirt", Color.white, cfg.HeadsetDirt, 0.1f, 0f, 2f, v => { cfg.HeadsetDirt = v; SaveFx(); });
            head.CreateBool("Depth of field", Color.white, cfg.HeadsetDof, v => { cfg.HeadsetDof = v; SaveFx(); if (v) BoneMenuUi.Notify("Shows on presets that have blur (or turn on Look > Bloom + blur > On every preset)", 5f); });
            head.CreateFloat("Zoom", Color.white, cfg.HeadsetZoom, 0.1f, 1f, 3f, v => { cfg.HeadsetZoom = v; SaveFx(); });
            Help(head, "About zoom + blur", "Zoom magnifies the picture (the headset's real field of view can't be changed). Motion blur only smears the edges of your view. Both can still make you feel sick, so start low.");

            var over = v2.CreatePage("Overlays", Color.white, 8, true);
            over.CreateEnum("In your headset", Color.white, cfg.OverlayHeadset, v => { cfg.OverlayHeadset = (Overlay)v; SaveFx(); });
            over.CreateEnum("On the camera", Color.white, cfg.OverlayCamera, v => { cfg.OverlayCamera = (Overlay)v; SaveFx(); });
            over.CreateFloat("Strength", Color.white, cfg.OverlayStrength, 0.1f, 0f, 1f, v => { cfg.OverlayStrength = v; SaveFx(); });

            var world = v2.CreatePage("World", Color.white, 8, true);
            world.CreateFloat("Wet floors", Color.white, cfg.Wet, 0.1f, 0f, 1f, v => { cfg.Wet = v; SaveFx(); });
            world.CreateFloat("Clouds", Color.white, cfg.Clouds, 0.1f, 0f, 1f, v => { cfg.Clouds = v; SaveFx(); });
            world.CreateFloat("Cloud speed", Color.white, cfg.CloudSpeed, 0.5f, 0f, 5f, v => { cfg.CloudSpeed = v; Save(); });
            world.CreateFloat("Shine + reflections", Color.white, cfg.Reflections, 0.25f, 0f, 3f, v => { cfg.Reflections = v; Save(); Lighting.Reapply(); });
            world.CreateBool("Soft shadow edges", Color.white, cfg.SoftShadows, v => { cfg.SoftShadows = v; Save(); });
            world.CreateBool("Other players' shadows", Color.white, cfg.PlayerShadows, v => { cfg.PlayerShadows = v; Save(); });
            Help(world, "These cost fps", "Wet floors and clouds are the heaviest. If the game falls far behind they switch off until it catches up.");

            _blood = v2.CreatePage("Blood", new Color(1f, 0.4f, 0.4f), 8, true);
            Blood(cfg);

            var perf = v2.CreatePage("Performance", Color.white, 8, true);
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

            v2.CreateBool("New menu look", Color.white, cfg.MenuSkin, v => { cfg.MenuSkin = v; Save(); BoneMenuUi.Notify("Changes on the next page you open", 2f); });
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
