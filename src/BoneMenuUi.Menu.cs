using System;
using System.Runtime.CompilerServices;
using BoneLib.BoneMenu;
using UnityEngine;

namespace QuestShade
{
    // The menu: only what people really change. Everything else keeps a good default and lives in QuestShade.ini.
    // Before adding a row here, take one out: people couldn't find what they needed any more.
    internal static partial class BoneMenuUi
    {
        private static readonly Color Info = new Color(1f, 0.75f, 0.35f), Warm = new Color(1f, 0.85f, 0.5f), LiveRed = new Color(1f, 0.3f, 0.35f);
        private static Page _root, _live;
        private static Config _cfgM;
        private static FunctionElement _wristSide;

        // The headset's field of view: 100 = normal, lower = zoomed in, higher = the game draws a wider view and squeezes it in.
        private const float NormalFov = 100f, MaxFov = 130f;
        private static readonly float TanNormal = Mathf.Tan(NormalFov * 0.5f * Mathf.Deg2Rad);
        private static float ZoomToFov(float zoom) => 2f * Mathf.Rad2Deg * Mathf.Atan(TanNormal / Mathf.Max(0.5f, zoom));
        private static float FovToZoom(float fov) => Mathf.Clamp(TanNormal / Mathf.Tan(Mathf.Clamp(fov, 10f, MaxFov) * 0.5f * Mathf.Deg2Rad), 0.5f, 3.3f);
        private static void SetFov(Config cfg, float fov)
        {
            if (fov > NormalFov + 0.5f && cfg.HeadsetZoom >= 0.99f) Notify("Higher than 100 makes the middle look smaller and warped when you turn, and may cause lag. Please don't make a bug report if your FOV is higher than 100.", 8f);
            cfg.HeadsetZoom = Mathf.Abs(fov - NormalFov) < 0.5f ? 1f : FovToZoom(fov); cfg.SaveMenuSettings();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Build(Mod mod, Config cfg)
        {
            _mod = mod; _cfgM = cfg;
            var root = _root = Page.Root.CreatePage("QuestShade", Accent, 0, true);
            root.CreateFunction("Open / close camera", Color.green, () => mod.ToggleCamera());
            // A problem in one page must never cost you the rest of the menu (or the camera hookups that come after it).
            void Try(string what, Action build) { try { build(); } catch (Exception e) { Mod.Log.Warning($"Menu page '{what}' failed: {e}"); } }
            Try("Camera", () => CameraPage(root, mod, cfg));
            Try("Livestream", () => { _live = root.CreatePage("Livestream", LiveRed, 0, true); DrawLive(); });
            Try("DLSS 5", () => DlssMenu.Build(root, cfg));
            Try("Presets", () => PresetsPage(root, mod, cfg));
            Try("Your view", () => HeadsetPage(root, mod, cfg));
            Try("World", () => WorldPage(root, mod, cfg));
            Try("Performance", () => MenuV2.Performance(root, mod, cfg));
            Try("More", () => MorePage(root, mod, cfg));
            Try("Preset list", () => RefreshPresets(cfg));
            StreamSetup.Say = (t, s) => Notify(t, s); StreamSetup.Changed = DrawLive; StreamSetup.Apply = mod.ApplyStream;
            MenuSkin.Install(root, cfg);
        }

        // For somebody who is banned from the whole mod: the menu only says so.
        public static void BuildBanned()
        {
            var p = Page.Root.CreatePage("QuestShade", Accent, 0, true);
            p.CreateFunction(Bans.Short, LiveRed, () => { });
            if (Bans.Why.Length > 0) p.CreateFunction("Reason: " + Bans.Why, Color.white, () => { });
            p.CreateFunction("Think it's a mistake? Ask on our Discord", Color.gray, () => { });
        }

        private static void Help(Page p, string title, string text) => p.CreateFunction(title, Info, () => Notify(text, 6f));

        // ---------- Camera ----------
        private static void CameraPage(Page root, Mod mod, Config cfg)
        {
            void Save() => cfg.SaveMenuSettings();
            void SaveCam() { cfg.SaveMenuSettings(); mod.RefreshCamera(); }
            var cam = root.CreatePage("Camera", Color.white, 0, true);
            cam.CreateFunction("Take photo", Color.cyan, () => mod.TakePhoto());
            cam.CreateFunction("Record / stop", Color.red, () => mod.ToggleRecording());
            cam.CreateFunction("Put in left hand", Color.white, () => mod.CameraToHand(1));
            cam.CreateFunction("Put in right hand", Color.white, () => mod.CameraToHand(2));

            var style = cam.CreatePage("Where the camera sits", Color.white, 0, true);
            (string, CamMode)[] styles =
            {
                ("In your hand", CamMode.Hand), ("Selfie", CamMode.Selfie), ("First person", CamMode.FirstPerson), ("Third person", CamMode.ThirdPerson),
                ("Helmet cam", CamMode.HelmetView), ("Chest cam", CamMode.Chest), ("Police bodycam", CamMode.PoliceCam), ("On your gun", CamMode.Gun),
            };
            foreach (var (name, mode) in styles) { var m = mode; _styleBtns[(int)m] = style.CreateFunction(name, Color.white, () => { mod.SetCameraMode(m); MarkStyles(m); }); }
            MarkStyles(cfg.DefaultMode);

            _zoom = cam.CreateFloat("Zoom (field of view)", Color.white, mod.LiveFov, 5f, 10f, 150f, v => { if (!_zoomQuiet) mod.SetLiveFov(v); });
            cam.CreateBool("Motion blur", Color.white, cfg.MotionBlur, v => { cfg.MotionBlur = v; Save(); mod.ReapplyEffects(); });
            cam.CreateBool("Screen on your wrist", Color.white, cfg.WristPreview, v => { cfg.WristPreview = v; SaveCam(); });

            cam.CreateBool("Film Timeline mod by itself", Color.white, cfg.TimelineFilm && cfg.TimelineAutoRecord, v => { cfg.TimelineFilm = cfg.TimelineAutoRecord = v; Save(); });

            var over = cam.CreatePage("Overlay", Color.white, 0, true);
            over.CreateEnum("Overlay", Color.white, cfg.OverlayCamera, v => { cfg.OverlayCamera = (Overlay)v; Save(); mod.ReapplyEffects(); });
            over.CreateEnum("Date + time", Color.white, cfg.Timestamp, v => { cfg.Timestamp = (StampMode)v; Save(); });
            over.CreateString("Name on the GoPro one", Color.white, cfg.OverlayName, v => { var no = Bans.Refuses(Config.OverlayLine(v)); if (no != null) { Notify(no, 3f); return; } cfg.OverlayName = Config.OverlayLine(v); Save(); });
            over.CreateString("Number on the bodycam one", Color.white, cfg.OverlayNumber, v => { cfg.OverlayNumber = Config.OverlayLine(v); Save(); });

            var set = cam.CreatePage("Camera settings", Color.white, 0, true);
            set.CreateInt("Video fps", Color.white, cfg.RecordFps, 5, 15, 60, v => { cfg.RecordFps = v; Save(); Notify(v > 30 ? "Takes effect on your next video. Above 30 costs more fps while recording." : "Takes effect on your next video.", 2.5f); });
            set.CreateBool("Vertical video (9:16)", Color.white, cfg.Vertical, v => { cfg.Vertical = v; Save(); });
            set.CreateBool("Microphone", Color.white, cfg.RecordMic, v => mod.SetMic(v));
            set.CreateInt("Photo timer (s)", Color.white, cfg.PhotoTimer, 1, 0, 10, v => { cfg.PhotoTimer = v; Save(); });
            set.CreateFloat("Steady (less shake)", Color.white, cfg.Steady, 0.1f, 0f, 1f, v => { cfg.Steady = v; Save(); });
            set.CreateFloat("Gunshots shake the camera (0 = off)", Color.white, cfg.GunShake, 0.25f, 0f, 2f, v => { cfg.GunShake = v; Save(); });
            set.CreateFloat("Fisheye", Color.white, cfg.Fisheye, 0.1f, 0f, 1f, v => { cfg.Fisheye = v; Save(); });
            set.CreateBool("Camera light", Warm, cfg.CamLight, v => { cfg.CamLight = v; Save(); });
            Help(set, "How to use the camera", "Squeeze grip on a handle to grab it. Tap trigger for a photo, hold trigger to record. Let go and it floats. Everything saves to your Quest gallery.");
        }

        // ---------- Livestream ----------
        private static void DrawLive()
        {
            if (_live == null) return;
            var mod = _mod; var cfg = _cfgM;
            _live.RemoveAll();
            bool set = !string.IsNullOrWhiteSpace(cfg.StreamKey);
            string code = StreamSetup.Code;
            if (set) _live.CreateFunction("Go live / end stream", Color.red, () => mod.ToggleStreaming());
            _live.CreateFunction(set ? "Patch here (change stream)" : "Patch here (set up your stream)", set ? Color.white : Color.green, () => StreamSetup.Start(true));
            _live.CreateFunction(code != null ? "Phone or PC code:  " + code : "Use my phone or PC instead", code != null ? Color.yellow : Color.white, () => StreamSetup.Start(false));
            if (set) _live.CreateFunction("Stream status", Color.white, () => Notify(mod.StreamStatus + Chat(), 4f));
            _live.CreateBool("Chat on your wrist", Color.white, cfg.ChatOnWrist, v => { cfg.ChatOnWrist = v; cfg.SaveMenuSettings(); });
            _wristSide = _live.CreateFunction(Side(cfg), Color.white, () => { cfg.ChatRightWrist = !cfg.ChatRightWrist; cfg.SaveMenuSettings(); _wristSide.ElementName = Side(cfg); });
        }
        private static string Side(Config cfg) => "Chat is on your " + (cfg.ChatRightWrist ? "right" : "left") + " wrist";
        private static string Chat() => (ChatReader.YouTubeStatus != "off" ? "\nYouTube chat: " + ChatReader.YouTubeStatus : "") + (ChatReader.TwitchStatus != "off" ? "\nTwitch chat: " + ChatReader.TwitchStatus : "") + (ChatReader.TikTokStatus != "off" ? "\nTikTok chat: " + ChatReader.TikTokStatus : "");

        // ---------- Presets ----------
        private static void PresetsPage(Page root, Mod mod, Config cfg)
        {
            var presets = root.CreatePage("Presets (the look)", Color.cyan, 0, true);
            presets.CreateBool("Presets on", Color.green, cfg.Enabled, v => mod.SetEffectsEnabled(v));
            _builtinPage = presets.CreatePage("Built-in presets", Color.white, 0, true);
            _presetPage = presets.CreatePage("Your presets", Color.white, 0, true);
            PresetEditorUi.Build(presets, mod, cfg);
            presets.CreateFloat("Extra glow", Color.white, cfg.BloomDofAll ? cfg.BloomStrength : 0f, 0.5f, 0f, 10f, v => { cfg.BloomDofAll = v > 0f; if (v > 0f) cfg.BloomStrength = v; cfg.SaveMenuSettings(); mod.ReapplyEffects(); });
            _importPage = presets.CreatePage("ReShade imports", Color.white, 0, true);
        }

        // ---------- What you see through your own eyes ----------
        private static void HeadsetPage(Page root, Mod mod, Config cfg)
        {
            void Save() => cfg.SaveMenuSettings();
            void SaveFx() { cfg.SaveMenuSettings(); mod.ReapplyEffects(); }
            var head = root.CreatePage("Your view (headset)", RowSkin.Accent, 0, true);
            head.CreateBool("Presets show in your headset", Color.white, cfg.HeadsetEffects, v => { cfg.HeadsetEffects = v; SaveFx(); });
            head.CreateFloat("Field of view (100 = normal)", Color.white, Mathf.Round(ZoomToFov(cfg.HeadsetZoom) / 5f) * 5f, 5f, 40f, MaxFov, v => SetFov(cfg, v));
            head.CreateFloat("Glow (0 = off)", Color.white, cfg.HeadsetBloom ? cfg.HeadsetGlow : 0f, 0.25f, 0f, 6f, v => { cfg.HeadsetBloom = v > 0f; if (v > 0f) cfg.HeadsetGlow = v; SaveFx(); });
            head.CreateFloat("Motion blur (0 = off)", Color.white, cfg.HeadsetBlur, 0.1f, 0f, 1f, v => { cfg.HeadsetBlur = v; Save(); });
            head.CreateBool("Blur far things", Color.white, cfg.HeadsetDof, v => { cfg.HeadsetDof = v; SaveFx(); });
            head.CreateFloat("Lens dirt (near bright light)", Color.white, cfg.HeadsetDirt, 0.25f, 0f, 2f, v => { cfg.HeadsetDirt = v; SaveFx(); });
            head.CreateEnum("Overlay", Color.white, (HeadsetOverlay)(int)cfg.OverlayHeadset, v => { cfg.OverlayHeadset = (Overlay)(int)(HeadsetOverlay)v; SaveFx(); });
            head.CreateBool("Hurt effects", Color.white, cfg.HeadsetHurt, v => { cfg.HeadsetHurt = v; Save(); });
            head.CreateBool("Hide your own body", Color.white, cfg.HideSelf, v => { cfg.HideSelf = v; Save(); });
        }

        // ---------- World ----------
        private static void WorldPage(Page root, Mod mod, Config cfg)
        {
            void Save() => cfg.SaveMenuSettings();
            var world = root.CreatePage("World (shadows, blood)", Warm, 0, true);
            world.CreateBool("Shadows", Color.white, cfg.Shadows, v => { cfg.Shadows = v; Save(); if (v) Shadows.Retry(); });
            world.CreateFloat("Shadow darkness", Color.white, cfg.ShadowDarkness, 0.05f, 0.1f, 1f, v => { cfg.ShadowDarkness = v; Save(); });
            world.CreateEnum("Shadow quality", Color.white, cfg.ShadowQuality, v => { cfg.ShadowQuality = (ShadowRes)v; Save(); });
            world.CreateBool("Soft shadow edges (costs fps)", Color.white, cfg.SoftShadows, v => { cfg.SoftShadows = v; Save(); });
            world.CreateBool("Walls cast shadows too", Color.white, cfg.WallShadows, v => { cfg.WallShadows = v; cfg.FlashlightWorldShadows = v; Save(); });
            world.CreateBool("Guess the sun if a map has none", Color.white, cfg.GuessSun, v => { cfg.GuessSun = v; Save(); });
            world.CreateBool("Lamps cast shadows and light", Color.white, cfg.LampLight, v => { cfg.LampLight = v; Save(); });
            MenuV2.BloodPage(world, cfg);
            world.CreateFloat("Wet floors", Color.white, cfg.Wet, 0.1f, 0f, 1f, v => { cfg.Wet = v; Save(); });
            world.CreateFloat("Clouds", Color.white, cfg.Clouds, 0.1f, 0f, 1f, v => { cfg.Clouds = v; Save(); });
            MenuV2.NullbodyPage(world, cfg);
        }

        // One slow-mo effect: off = 0, on = the strength from QuestShade.ini (or the normal one if that was 0).
        private static void SlowFxSwitch(Page page, Mod mod, Config cfg, string name, float now, float normal, Action<float> set)
        {
            float on = now != 0f ? now : normal;
            page.CreateBool(name, Color.white, now != 0f, v => { set(v ? on : 0f); mod.SlowFxChanged(); cfg.SaveMenuSettings(); });
        }

        private static void MorePage(Page root, Mod mod, Config cfg)
        {
            var more = root.CreatePage("More", Color.gray, 0, true);
            var slow = more.CreatePage("Slow-mo", Color.white, 0, true);
            for (int i = 0; i < 4; i++) { int lvl = i; _slowBtns[i] = slow.CreateFunction(SlowMo.Names[i], i == 0 ? Color.green : Color.white, () => mod.SetSlowMo(lvl)); }
            slow.CreateBool("Camera zooms in while it's slow", Color.white, cfg.SlowMoZoom, v => { cfg.SlowMoZoom = v; cfg.SaveMenuSettings(); });
            slow.CreateBool("Slow-mo effects (all)", new Color(1f, 0.85f, 0.4f), cfg.SlowFx, v => { cfg.SlowFx = v; mod.SlowFxChanged(); cfg.SaveMenuSettings(); });
            SlowFxSwitch(slow, mod, cfg, "Effect: dark edges", cfg.SlowFxVignette, 0.35f, v => cfg.SlowFxVignette = v);
            SlowFxSwitch(slow, mod, cfg, "Effect: colour fringes", cfg.SlowFxFringe, 0.4f, v => cfg.SlowFxFringe = v);
            SlowFxSwitch(slow, mod, cfg, "Effect: faded colours", cfg.SlowFxSaturation, -0.35f, v => cfg.SlowFxSaturation = v);
            FilmPage(more, mod, cfg);
            ExtrasPages(more, mod, cfg);
            more.CreateFunction("Join the QuestShade Discord", new Color(0.35f, 0.4f, 0.95f), () => mod.OpenDiscord());
        }

        // Not for everyone, but somebody will look for these.
        private static void ExtrasPages(Page more, Mod mod, Config cfg)
        {
            void Save() => cfg.SaveMenuSettings();
            void SaveCam() { cfg.SaveMenuSettings(); mod.RefreshCamera(); }
            void SaveFx() { cfg.SaveMenuSettings(); mod.ReapplyEffects(); }
            var cam = more.CreatePage("More camera settings", Color.white, 0, true);
            cam.CreateFunction("Flip camera", Color.white, () => mod.FlipCamera());
            cam.CreateFunction("Hide / show camera", Color.white, () => mod.ToggleHidden());
            cam.CreateBool("Let go = it falls", Color.white, cfg.ThrowCamera, v => { cfg.ThrowCamera = v; Save(); });
            cam.CreateBool("Floating screen", Color.white, cfg.HoverPreview, v => { mod.SetHoverPreview(v); Save(); });
            cam.CreateBool("Wrist screen: right wrist", Color.white, cfg.WristPreviewRight, v => { cfg.WristPreviewRight = v; SaveCam(); });
            cam.CreateBool("Camera can see menus", Color.white, cfg.CameraSeesMenu, v => { cfg.CameraSeesMenu = v; SaveCam(); });
            cam.CreateBool("Record button works any time", Color.white, cfg.QuickRecord, v => { cfg.QuickRecord = v; Save(); });
            cam.CreateBool("Game sound in videos", Color.white, cfg.RecordGameAudio, v => { cfg.RecordGameAudio = v; Save(); });
            cam.CreateFloat("Third person: distance", Color.white, cfg.ThirdPersonDistance, 0.1f, 0.3f, 6f, v => { cfg.ThirdPersonDistance = v; Save(); });
            cam.CreateFloat("Third person: height", Color.white, cfg.ThirdPersonHeight, 0.05f, -1f, 3f, v => { cfg.ThirdPersonHeight = v; Save(); });
            cam.CreateFloat("Camera light brightness", Color.white, cfg.CamLightPower, 0.2f, 0.2f, 3f, v => { cfg.CamLightPower = v; Save(); });

            var look = more.CreatePage("More look settings", Color.white, 0, true);
            look.CreateFloat("Brighten very dark maps", Color.white, cfg.DarkMaps, 0.1f, 0f, 1f, v => { cfg.DarkMaps = v; SaveFx(); });
            look.CreateBool("Flashlight beams", Color.white, cfg.FlashlightBeams, v => { cfg.FlashlightBeams = v; Save(); });
            look.CreateFloat("Flashlight boost", Color.white, cfg.FlashlightBoost, 0.25f, 0f, 2f, v => { cfg.FlashlightBoost = v; Save(); });
            look.CreateBool("Other players' shadows", Color.white, cfg.PlayerShadows, v => { cfg.PlayerShadows = v; Save(); });
            look.CreateFloat("Reflections", Color.white, cfg.Reflections, 0.25f, 0f, 3f, v => { cfg.Reflections = v; Save(); Lighting.Reapply(); });
            look.CreateBool("Eyes adjust to the dark", Color.white, cfg.EyeAdapt, v => { cfg.EyeAdapt = v; SaveFx(); });
            look.CreateFloat("Overlay strength", Color.white, cfg.OverlayStrength, 0.1f, 0f, 1f, v => { cfg.OverlayStrength = v; SaveFx(); });
        }

        // Camera moves and the Timeline mod.
        private static void FilmPage(Page root, Mod mod, Config cfg)
        {
            var film = root.CreatePage("Filmmaking", Color.white, 0, true);
            var mv = film.CreatePage("Record a camera move", Color.white, 0, true);
            Help(mv, "How to use", "Press Record move, move the camera around however you like, press it again to stop. Play move replays it exactly.");
            _moveRecBtn = mv.CreateFunction("Record move", Color.red, () => mod.MoveRecord());
            mv.CreateFunction("Play move", Color.cyan, () => mod.MovePlay(false));
            mv.CreateFunction("Play move + record video", new Color(1f, 0.45f, 0.45f), () => mod.MovePlay(true));
            mv.CreateFunction("Stop", Color.white, () => mod.TimelineStop());

            // Everything on one page, top to bottom in the order you use it.
            var tl = film.CreatePage("Timeline (needs the Timeline mod)", new Color(1f, 0.62f, 0.15f), 0, true);
            tl.CreateFunction("How to use", Info, () => Notify("1. Record your scene with the Timeline mod.  2. Show recorded people.  3. Move the Time slider to a moment and Add a shot.  4. Render: QuestShade films the whole clip with your shots and saves the video.", 10f));
            _tlStatus = tl.CreateFunction("Status", Color.white, () => Notify(mod.TimelineLine, 3f));
            tl.CreateFunction("Show recorded people", new Color(0.45f, 0.9f, 1f), () => mod.ShowTimelinePeople());
            _tlPlay = tl.CreateFunction("Play preview", Color.green, () => mod.TimelinePlayPause());
            _tlTime = tl.CreateFloat("Time (seconds)", Color.white, 0f, 0.5f, 0f, 600f, v => mod.ScrubTo(v));
            var add = tl.CreatePage("Add a shot at this time", new Color(1f, 0.62f, 0.15f), 0, true);
            Help(add, "How shots work", "A shot starts at the current time and lasts until the next one. Free cam shots in a row glide smoothly between their times.");
            add.CreateFunction("Free cam (where your camera is now)", Director.KindColor[0], () => mod.DirectorAddShot(ShotKind.FreeCam));
            add.CreateFunction("First person (the recorded you)", Director.KindColor[1], () => mod.DirectorAddShot(ShotKind.FirstPerson));
            add.CreateFunction("Third person (behind the recorded you)", Director.KindColor[2], () => mod.DirectorAddShot(ShotKind.ThirdPerson));
            add.CreateFunction("Chest cam (the recorded you)", Director.KindColor[3], () => mod.DirectorAddShot(ShotKind.Chest));
            add.CreateFunction("Timeline mod's own camera", Director.KindColor[4], () => mod.DirectorAddShot(ShotKind.TimelineCam));
            tl.CreateFunction("List my shots", Color.white, () => Notify(mod.ShotList, 6f));
            tl.CreateFunction("Delete the shot at this time", new Color(1f, 0.5f, 0.5f), () => mod.DeleteShotHere());
            tl.CreateFunction("Delete all shots", Color.yellow, () => mod.ClearShots());
            _tlRender = tl.CreateFunction("RENDER the clip (saves a video)", Color.red, () => mod.TimelineRender());
        }

    }
}
