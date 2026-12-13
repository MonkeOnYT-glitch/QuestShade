using System;
using System.Runtime.CompilerServices;
using BoneLib.BoneMenu;
using UnityEngine;

namespace QuestShade
{
    // The menu: only what people change often. Everything else keeps a good default; the rest of the dials are on the Advanced page,
    // which only shows up after switching on More > More options.
    internal static partial class BoneMenuUi
    {
        private static readonly Color Info = new Color(1f, 0.75f, 0.35f), Warm = new Color(1f, 0.85f, 0.5f), LiveRed = new Color(1f, 0.3f, 0.35f);
        private static Page _root, _live, _advanced;
        private static Config _cfgM;
        private static FunctionElement _wristSide;

        // The headset zoom is shown as a field of view: 100 = normal, lower = zoomed in.
        private const float NormalFov = 100f;
        private static readonly float TanNormal = Mathf.Tan(NormalFov * 0.5f * Mathf.Deg2Rad);
        private static float ZoomToFov(float zoom) => 2f * Mathf.Rad2Deg * Mathf.Atan(TanNormal / Mathf.Max(1f, zoom));
        private static float FovToZoom(float fov) => Mathf.Clamp(TanNormal / Mathf.Tan(Mathf.Clamp(fov, 10f, NormalFov) * 0.5f * Mathf.Deg2Rad), 1f, 3.3f);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Build(Mod mod, Config cfg)
        {
            _mod = mod; _cfgM = cfg;
            var root = _root = Page.Root.CreatePage("QuestShade", Accent, 8, true);
            root.CreateFunction("Open / close camera", Color.green, () => mod.ToggleCamera());
            // A problem in one page must never cost you the rest of the menu (or the camera hookups that come after it).
            void Try(string what, Action build) { try { build(); } catch (Exception e) { Mod.Log.Warning($"Menu page '{what}' failed: {e}"); } }
            Try("Camera", () => CameraPage(root, mod, cfg));
            Try("Livestream", () => { _live = root.CreatePage("Livestream", LiveRed, 8, true); DrawLive(); });
            Try("Presets", () => PresetsPage(root, mod, cfg));
            Try("Your view", () => HeadsetPage(root, mod, cfg));
            Try("World", () => WorldPage(root, mod, cfg));
            Try("Performance", () => MenuV2.Performance(root, mod, cfg));
            Try("More", () => MorePage(root, mod, cfg));
            if (cfg.MoreOptions) Try("Advanced", () => AdvancedPage(mod, cfg));
            Try("Preset list", () => RefreshPresets(cfg));
            StreamSetup.Say = (t, s) => Notify(t, s); StreamSetup.Changed = DrawLive; StreamSetup.Apply = mod.ApplyStream;
            MenuSkin.Install(root, cfg);
        }

        private static void Help(Page p, string title, string text) => p.CreateFunction(title, Info, () => Notify(text, 6f));

        // ---------- Camera ----------
        private static void CameraPage(Page root, Mod mod, Config cfg)
        {
            void Save() => cfg.SaveMenuSettings();
            void SaveCam() { cfg.SaveMenuSettings(); mod.RefreshCamera(); }
            var cam = root.CreatePage("Camera", Color.white, 8, true);
            cam.CreateFunction("Take photo", Color.cyan, () => mod.TakePhoto());
            cam.CreateFunction("Record / stop", Color.red, () => mod.ToggleRecording());
            cam.CreateFunction("Put in left hand", Color.white, () => mod.CameraToHand(1));
            cam.CreateFunction("Put in right hand", Color.white, () => mod.CameraToHand(2));

            var style = cam.CreatePage("Where the camera sits", Color.white, 8, true);
            (string, CamMode)[] styles =
            {
                ("In your hand", CamMode.Hand), ("Selfie", CamMode.Selfie), ("First person", CamMode.FirstPerson), ("Third person", CamMode.ThirdPerson),
                ("Helmet cam", CamMode.HelmetView), ("Chest cam", CamMode.Chest), ("Police bodycam", CamMode.PoliceCam), ("On your gun", CamMode.Gun),
            };
            foreach (var (name, mode) in styles) { var m = mode; _styleBtns[(int)m] = style.CreateFunction(name, Color.white, () => { mod.SetCameraMode(m); MarkStyles(m); }); }
            MarkStyles(cfg.DefaultMode);

            cam.CreateFloat("Zoom (field of view)", Color.white, cfg.Fov, 5f, 10f, 150f, v => { cfg.Fov = v; Save(); });
            cam.CreateBool("Screen on your wrist", Color.white, cfg.WristPreview, v => { cfg.WristPreview = v; SaveCam(); });

            var over = cam.CreatePage("Overlay", Color.white, 8, true);
            over.CreateEnum("Overlay", Color.white, cfg.OverlayCamera, v => { cfg.OverlayCamera = (Overlay)v; Save(); mod.ReapplyEffects(); });
            over.CreateString("Name on the GoPro one", Color.white, cfg.OverlayName, v => { cfg.OverlayName = Config.OverlayLine(v); Save(); });
            over.CreateString("Number on the bodycam one", Color.white, cfg.OverlayNumber, v => { cfg.OverlayNumber = Config.OverlayLine(v); Save(); });

            var set = cam.CreatePage("Camera settings", Color.white, 8, true);
            set.CreateBool("Vertical video (9:16)", Color.white, cfg.Vertical, v => { cfg.Vertical = v; Save(); });
            set.CreateEnum("Timestamp", Color.white, cfg.Timestamp, v => { cfg.Timestamp = (StampMode)v; Save(); });
            set.CreateBool("Microphone", Color.white, cfg.RecordMic, v => mod.SetMic(v));
            set.CreateInt("Photo timer (s)", Color.white, cfg.PhotoTimer, 1, 0, 10, v => { cfg.PhotoTimer = v; Save(); });
            set.CreateFloat("Steady (less shake)", Color.white, cfg.Steady, 0.1f, 0f, 1f, v => { cfg.Steady = v; Save(); });
            set.CreateBool("Motion blur", Color.white, cfg.MotionBlur, v => { cfg.MotionBlur = v; Save(); mod.ReapplyEffects(); });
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
        private static string Chat() => (ChatReader.YouTubeStatus != "off" ? "\nYouTube chat: " + ChatReader.YouTubeStatus : "") + (ChatReader.TwitchStatus != "off" ? "\nTwitch chat: " + ChatReader.TwitchStatus : "");

        // ---------- Presets ----------
        private static void PresetsPage(Page root, Mod mod, Config cfg)
        {
            var presets = root.CreatePage("Presets (the look)", Color.cyan, 8, true);
            presets.CreateBool("Presets on", Color.green, cfg.Enabled, v => mod.SetEffectsEnabled(v));
            presets.CreateFunction("Next preset", Color.white, () => mod.StepPreset(1));
            _builtinPage = presets.CreatePage("Built-in presets", Color.white, 8, true);
            _presetPage = presets.CreatePage("Your presets", Color.white, 8, true);
            PresetEditorUi.Build(presets, mod, cfg);
            presets.CreateFloat("Extra glow", Color.white, cfg.BloomDofAll ? cfg.BloomStrength : 0f, 0.25f, 0f, 4f, v => { cfg.BloomDofAll = v > 0f; if (v > 0f) cfg.BloomStrength = v; cfg.SaveMenuSettings(); mod.ReapplyEffects(); });
            _importPage = presets.CreatePage("ReShade imports", Color.white, 8, true);
        }

        // ---------- What you see through your own eyes ----------
        private static void HeadsetPage(Page root, Mod mod, Config cfg)
        {
            void Save() => cfg.SaveMenuSettings();
            void SaveFx() { cfg.SaveMenuSettings(); mod.ReapplyEffects(); }
            var head = root.CreatePage("Your view (headset)", RowSkin.Accent, 8, true);
            head.CreateBool("Presets show in your headset", Color.white, cfg.HeadsetEffects, v => { cfg.HeadsetEffects = v; SaveFx(); });
            head.CreateFloat("Zoom (100 = normal)", Color.white, Mathf.Round(ZoomToFov(cfg.HeadsetZoom) / 5f) * 5f, 5f, 40f, NormalFov, v => { cfg.HeadsetZoom = FovToZoom(v); Save(); });
            head.CreateBool("Glow", Color.white, cfg.HeadsetBloom, v => { cfg.HeadsetBloom = v; SaveFx(); });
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
            var world = root.CreatePage("World (shadows, blood)", Warm, 8, true);
            world.CreateBool("Shadows", Color.white, cfg.Shadows, v => { cfg.Shadows = v; Save(); if (v) Shadows.Retry(); });
            world.CreateFloat("Shadow darkness", Color.white, cfg.ShadowDarkness, 0.05f, 0.1f, 1f, v => { cfg.ShadowDarkness = v; Save(); });
            world.CreateBool("Walls cast shadows too", Color.white, cfg.WallShadows, v => { cfg.WallShadows = v; cfg.FlashlightWorldShadows = v; Save(); });
            world.CreateBool("Flashlight beams", Color.white, cfg.FlashlightBeams, v => { cfg.FlashlightBeams = v; Save(); });
            MenuV2.BloodPage(world, cfg);
            world.CreateFloat("Wet floors", Color.white, cfg.Wet, 0.1f, 0f, 1f, v => { cfg.Wet = v; Save(); });
            world.CreateFloat("Clouds", Color.white, cfg.Clouds, 0.1f, 0f, 1f, v => { cfg.Clouds = v; Save(); });
            world.CreateBool("Glowing Nullbodies", Color.white, cfg.NullbodyGlow, v => { cfg.NullbodyGlow = v; Save(); });
        }

        private static void MorePage(Page root, Mod mod, Config cfg)
        {
            var more = root.CreatePage("More", Color.gray, 8, true);
            var slow = more.CreatePage("Slow-mo", Color.white, 8, true);
            for (int i = 0; i < 4; i++) { int lvl = i; _slowBtns[i] = slow.CreateFunction(SlowMo.Names[i], i == 0 ? Color.green : Color.white, () => mod.SetSlowMo(lvl)); }
            slow.CreateBool("Camera zooms in while it's slow", Color.white, cfg.SlowMoZoom, v => { cfg.SlowMoZoom = v; cfg.SaveMenuSettings(); });
            FilmPage(more, mod, cfg);
            more.CreateFunction("Join the QuestShade Discord", new Color(0.35f, 0.4f, 0.95f), () => mod.OpenDiscord());
            more.CreateBool("More options", Color.white, cfg.MoreOptions, v =>
            {
                cfg.MoreOptions = v; cfg.SaveMenuSettings();
                if (v && _advanced == null) { try { AdvancedPage(mod, cfg); } catch (Exception e) { Mod.Log.Warning("Menu page 'Advanced' failed: " + e); } }
                Notify(v ? "QuestShade now has an Advanced page with every other setting" : "The Advanced page goes away the next time you start the game", 4f);
            });
        }

        // ---------- Every other dial, for people who want them ----------
        private static void AdvancedPage(Mod mod, Config cfg)
        {
            void Save() => cfg.SaveMenuSettings();
            void SaveCam() { cfg.SaveMenuSettings(); mod.RefreshCamera(); }
            void SaveFx() { cfg.SaveMenuSettings(); mod.ReapplyEffects(); }
            var adv = _advanced = _root.CreatePage("Advanced", Color.gray, 8, true);

            var rec = adv.CreatePage("Recording", Color.white, 8, true);
            rec.CreateBool("Game audio", Color.white, cfg.RecordGameAudio, v => { cfg.RecordGameAudio = v; Save(); });
            rec.CreateBool("Videos match the preview", Color.white, cfg.MatchPreview, v => { cfg.MatchPreview = v; Save(); });
            rec.CreateBool("Glow + blur on photos and video", Color.white, cfg.BloomDofCapture, v => { cfg.BloomDofCapture = v; SaveFx(); });
            rec.CreateFloat("Motion blur strength", Color.white, cfg.MotionBlurStrength, 0.05f, 0f, 1f, v => { cfg.MotionBlurStrength = v; Save(); });
            rec.CreateBool("Blurry + red when hurt", Color.white, cfg.HurtEffect, v => { cfg.HurtEffect = v; Save(); });
            rec.CreateBool("Record button works any time", Color.white, cfg.QuickRecord, v => { cfg.QuickRecord = v; Save(); });
            rec.CreateBool("Record on after loading", Color.white, cfg.ResumeRecording, v => { cfg.ResumeRecording = v; Save(); });

            var hold = adv.CreatePage("Holding the camera", Color.white, 8, true);
            hold.CreateFunction("Flip camera", Color.white, () => mod.FlipCamera());
            hold.CreateFunction("Hide / show camera", Color.white, () => mod.ToggleHidden());
            hold.CreateBool("Trigger = photo / record", Color.white, cfg.ControllerShortcuts, v => { cfg.ControllerShortcuts = v; Save(); });
            hold.CreateBool("Let go = it falls", Color.white, cfg.ThrowCamera, v => { cfg.ThrowCamera = v; Save(); });
            hold.CreateBool("Zoom by pulling your hands apart", Color.white, cfg.PinchZoom, v => { cfg.PinchZoom = v; Save(); });
            hold.CreateFloat("Tilt in hand", Color.white, cfg.GripAngle, 5f, -90f, 90f, v => { cfg.GripAngle = v; Save(); });
            hold.CreateFloat("Smoothing", Color.white, cfg.Smoothing, 0.05f, 0f, 0.9f, v => { cfg.Smoothing = v; Save(); });

            var lens = adv.CreatePage("Lens + screens", Color.white, 8, true);
            lens.CreateFloat("Fisheye", Color.white, cfg.Fisheye, 0.1f, 0f, 1f, v => { cfg.Fisheye = v; Save(); });
            lens.CreateBool("Screen on the camera", Color.white, cfg.PreviewEnabled, v => mod.SetPreview(v));
            lens.CreateBool("Floating screen", Color.white, cfg.HoverPreview, v => { mod.SetHoverPreview(v); Save(); });
            lens.CreateBool("Wrist screen: right wrist", Color.white, cfg.WristPreviewRight, v => { cfg.WristPreviewRight = v; SaveCam(); });
            lens.CreateInt("Screen FPS", Color.white, cfg.PreviewFps, 6, 6, 72, v => { cfg.PreviewFps = v; Save(); });
            lens.CreateBool("Controls text on camera", Color.white, cfg.CameraLabel, v => mod.SetCameraLabel(v));
            lens.CreateBool("Camera can see menus", Color.white, cfg.CameraSeesMenu, v => { cfg.CameraSeesMenu = v; SaveCam(); });

            var pos = adv.CreatePage("Move the body cameras", Color.white, 8, true);
            pos.CreateFloat("Third person: distance", Color.white, cfg.ThirdPersonDistance, 0.1f, 0.3f, 6f, v => { cfg.ThirdPersonDistance = v; Save(); });
            pos.CreateFloat("Third person: height", Color.white, cfg.ThirdPersonHeight, 0.05f, -1f, 3f, v => { cfg.ThirdPersonHeight = v; Save(); });
            pos.CreateFloat("Third person: left / right", Color.white, cfg.ThirdPersonSide, 0.05f, -2f, 2f, v => { cfg.ThirdPersonSide = v; Save(); });
            pos.CreateFloat("Chest: height", Color.white, cfg.ChestHeight, 0.02f, -1f, 1f, v => { cfg.ChestHeight = v; Save(); });
            pos.CreateFloat("Chest: forward", Color.white, cfg.ChestForward, 0.02f, -0.5f, 1f, v => { cfg.ChestForward = v; Save(); });
            pos.CreateFloat("Chest: tilt", Color.white, cfg.ChestPitch, 5f, -60f, 60f, v => { cfg.ChestPitch = v; Save(); });
            pos.CreateFloat("Gun: height", Color.white, cfg.GunCamUp, 0.01f, -0.3f, 0.4f, v => { cfg.GunCamUp = v; Save(); });
            pos.CreateFloat("Gun: back", Color.white, cfg.GunCamBack, 0.02f, -0.3f, 0.8f, v => { cfg.GunCamBack = v; Save(); });

            var look = adv.CreatePage("Picture", Color.white, 8, true);
            look.CreateFloat("Blur strength", Color.white, cfg.BlurStrength, 0.25f, 0f, 3f, v => { cfg.BlurStrength = v; SaveFx(); });
            look.CreateFloat("Overlay strength", Color.white, cfg.OverlayStrength, 0.1f, 0f, 1f, v => { cfg.OverlayStrength = v; SaveFx(); });
            look.CreateFloat("Headset motion blur", Color.white, cfg.HeadsetBlur, 0.1f, 0f, 1f, v => { cfg.HeadsetBlur = v; Save(); });
            look.CreateBool("Eyes adjust to the dark", Color.white, cfg.EyeAdapt, v => { cfg.EyeAdapt = v; SaveFx(); });
            look.CreateFloat("Eyes: how much", Color.white, cfg.EyeAdaptStrength, 0.1f, 0f, 1.5f, v => { cfg.EyeAdaptStrength = v; SaveFx(); });
            look.CreateFloat("Brighten very dark maps", Color.white, cfg.DarkMaps, 0.1f, 0f, 1f, v => { cfg.DarkMaps = v; SaveFx(); });

            var light = adv.CreatePage("Light", Color.white, 8, true);
            light.CreateBool("Other players' shadows", Color.white, cfg.PlayerShadows, v => { cfg.PlayerShadows = v; Save(); });
            light.CreateFloat("Flashlight boost", Color.white, cfg.FlashlightBoost, 0.25f, 0f, 2f, v => { cfg.FlashlightBoost = v; Save(); });
            light.CreateFloat("Camera light brightness", Color.white, cfg.CamLightPower, 0.2f, 0.2f, 3f, v => { cfg.CamLightPower = v; Save(); });
            light.CreateBool("Lights light up what they hit", Color.white, cfg.RealLights, v => { cfg.RealLights = v; Save(); Lighting.Reapply(); });
            light.CreateFloat("Reflections", Color.white, cfg.Reflections, 0.25f, 0f, 3f, v => { cfg.Reflections = v; Save(); Lighting.Reapply(); });
            light.CreateFloat("Less plastic shine", Color.white, cfg.LessShine, 0.1f, 0f, 1f, v => { cfg.LessShine = v; Save(); Lighting.Reapply(); });
            light.CreateFloat("Cloud speed", Color.white, cfg.CloudSpeed, 0.5f, 0f, 5f, v => { cfg.CloudSpeed = v; Save(); });

            var sfx = adv.CreatePage("Slow-mo effects", Color.white, 8, true);
            sfx.CreateFloat("Colour fringe", Color.white, cfg.SlowFxFringe, 0.1f, 0f, 1f, v => { cfg.SlowFxFringe = v; Save(); });
            sfx.CreateFloat("Saturation", Color.white, cfg.SlowFxSaturation, 0.1f, -1f, 1f, v => { cfg.SlowFxSaturation = v; Save(); });
            sfx.CreateFloat("Dark edges", Color.white, cfg.SlowFxVignette, 0.1f, 0f, 1f, v => { cfg.SlowFxVignette = v; Save(); });
            sfx.CreateFloat("Film grain", Color.white, cfg.SlowFxGrain, 0.1f, 0f, 1f, v => { cfg.SlowFxGrain = v; Save(); });

            adv.CreateBool("New menu look", Color.white, cfg.MenuSkin, v => { cfg.MenuSkin = v; Save(); });
        }

        // Camera moves and the Timeline mod.
        private static void FilmPage(Page root, Mod mod, Config cfg)
        {
            var film = root.CreatePage("Filmmaking", Color.white, 8, true);
            var mv = film.CreatePage("Record a camera move", Color.white, 8, true);
            Help(mv, "How to use", "Press Record move, move the camera around however you like, press it again to stop. Play move replays it exactly.");
            _moveRecBtn = mv.CreateFunction("Record move", Color.red, () => mod.MoveRecord());
            mv.CreateFunction("Play move", Color.cyan, () => mod.MovePlay(false));
            mv.CreateFunction("Play move + record video", new Color(1f, 0.45f, 0.45f), () => mod.MovePlay(true));
            mv.CreateFunction("Stop", Color.white, () => mod.TimelineStop());
            mv.CreateFloat("Camera field of view", Color.white, mod.LiveFov, 5f, 10f, 150f, v => mod.SetLiveFov(v));

            // Everything on one page, top to bottom in the order you use it.
            var tl = film.CreatePage("Timeline (needs the Timeline mod)", new Color(1f, 0.62f, 0.15f), 8, true);
            tl.CreateFunction("How to use", Info, () => Notify("1. Record your scene with the Timeline mod.  2. Show recorded people.  3. Move the Time slider to a moment and Add a shot.  4. Render: QuestShade films the whole clip with your shots and saves the video.", 10f));
            _tlStatus = tl.CreateFunction("Status", Color.white, () => Notify(mod.TimelineLine, 3f));
            tl.CreateFunction("Show recorded people", new Color(0.45f, 0.9f, 1f), () => mod.ShowTimelinePeople());
            _tlPlay = tl.CreateFunction("Play preview", Color.green, () => mod.TimelinePlayPause());
            _tlTime = tl.CreateFloat("Time (seconds)", Color.white, 0f, 0.5f, 0f, 600f, v => mod.ScrubTo(v));
            tl.CreateFunction("Back 5 seconds", Color.white, () => mod.ScrubBy(-5f));
            tl.CreateFunction("Forward 5 seconds", Color.white, () => mod.ScrubBy(5f));
            var add = tl.CreatePage("Add a shot at this time", new Color(1f, 0.62f, 0.15f), 8, true);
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
            var tls = tl.CreatePage("Timeline settings", Color.gray, 8, true);
            tls.CreateBool("Preview shots while moving the time slider", Color.white, cfg.DirectorPreview, v => { cfg.DirectorPreview = v; });
            tls.CreateBool("Follow the Timeline mod's own Play button", Color.white, cfg.TimelineFilm, v => { cfg.TimelineFilm = v; cfg.SaveMenuSettings(); });
            tls.CreateBool("Record video when the Timeline mod plays", Color.white, cfg.TimelineAutoRecord, v => { cfg.TimelineAutoRecord = v; cfg.SaveMenuSettings(); });
        }

    }
}
