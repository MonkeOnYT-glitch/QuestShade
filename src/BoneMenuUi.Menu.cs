using System;
using System.Runtime.CompilerServices;
using BoneLib.BoneMenu;
using UnityEngine;

namespace QuestShade
{
    // The menu. Eight rows on the first page, each named after what you want to change:
    //   Open camera / Camera / Presets / Your headset view / World / Slow-mo / Performance / More
    internal static partial class BoneMenuUi
    {
        private static readonly Color Info = new Color(1f, 0.75f, 0.35f), Warm = new Color(1f, 0.85f, 0.5f);

        // The headset zoom is shown as a field of view: 100 = normal, lower = zoomed in.
        private const float NormalFov = 100f;
        private static readonly float TanNormal = Mathf.Tan(NormalFov * 0.5f * Mathf.Deg2Rad);
        private static float ZoomToFov(float zoom) => 2f * Mathf.Rad2Deg * Mathf.Atan(TanNormal / Mathf.Max(1f, zoom));
        private static float FovToZoom(float fov) => Mathf.Clamp(TanNormal / Mathf.Tan(Mathf.Clamp(fov, 10f, NormalFov) * 0.5f * Mathf.Deg2Rad), 1f, 3.3f);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Build(Mod mod, Config cfg)
        {
            _mod = mod;
            var root = Page.Root.CreatePage("QuestShade", Accent, 8, true);
            root.CreateFunction("Open / close camera", Color.green, () => mod.ToggleCamera());
            // A problem in one page must never cost you the rest of the menu (or the camera hookups that come after it).
            void Try(string what, Action build) { try { build(); } catch (Exception e) { Mod.Log.Warning($"Menu page '{what}' failed: {e}"); } }
            Try("Camera", () => CameraPage(root, mod, cfg));
            Try("Presets", () => PresetsPage(root, mod, cfg));
            Try("Your headset view", () => HeadsetPage(root, mod, cfg));
            Try("World", () => WorldPage(root, mod, cfg));
            Try("Slow-mo", () => SlowMoPage(root, mod, cfg));
            Try("Performance", () => MenuV2.Performance(root, mod, cfg));
            Try("More", () => MorePage(root, mod, cfg));
            Try("Preset list", () => RefreshPresets(cfg));
            MenuSkin.Install(root, cfg);
        }

        private static void Help(Page p, string title, string text) => p.CreateFunction(title, Info, () => Notify(text, 6f));

        // ---------- Camera ----------
        private static void CameraPage(Page root, Mod mod, Config cfg)
        {
            void Save() => cfg.SaveMenuSettings();
            void SaveCam() { cfg.SaveMenuSettings(); mod.RefreshCamera(); }
            var cam = root.CreatePage("Camera", Color.white, 8, true);

            var shoot = cam.CreatePage("Photo + video", Color.cyan, 8, true);
            shoot.CreateFunction("Take photo", Color.cyan, () => mod.TakePhoto());
            shoot.CreateFunction("Record / stop", Color.red, () => mod.ToggleRecording());
            shoot.CreateInt("Photo timer (s)", Color.white, cfg.PhotoTimer, 1, 0, 10, v => cfg.PhotoTimer = v);
            shoot.CreateBool("Vertical (9:16)", Color.white, cfg.Vertical, v => { cfg.Vertical = v; Save(); });
            shoot.CreateEnum("Timestamp", Color.white, cfg.Timestamp, v => { cfg.Timestamp = (StampMode)v; Save(); });
            shoot.CreateBool("Game audio", Color.white, cfg.RecordGameAudio, v => { cfg.RecordGameAudio = v; Save(); });
            shoot.CreateBool("Microphone", Color.white, cfg.RecordMic, v => mod.SetMic(v));
            shoot.CreateBool("Blurry + red when hurt", Color.white, cfg.HurtEffect, v => { cfg.HurtEffect = v; Save(); });
            shoot.CreateBool("Record button works any time", Color.white, cfg.QuickRecord, v =>
            {
                cfg.QuickRecord = v; Save();
                if (v) Notify("Your record button (" + cfg.Record + ") now starts and stops video without holding the camera.", 5f);
            });
            shoot.CreateBool("Record on after loading", Color.white, cfg.ResumeRecording, v => { cfg.ResumeRecording = v; Save(); });
            shoot.CreateBool("Videos match the preview", Color.white, cfg.MatchPreview, v => cfg.MatchPreview = v);

            var style = cam.CreatePage("Camera position", Color.white, 8, true);
            (string, CamMode)[] styles =
            {
                ("In your hand", CamMode.Hand), ("Selfie", CamMode.Selfie), ("First person", CamMode.FirstPerson), ("Third person", CamMode.ThirdPerson),
                ("Helmet cam", CamMode.HelmetView), ("Head cam (no helmet showing)", CamMode.Helmet), ("Chest bodycam", CamMode.Chest), ("Shoulder bodycam", CamMode.Shoulder),
                ("Police bodycam", CamMode.PoliceCam), ("Gun cam (on the gun you hold)", CamMode.Gun),
            };
            foreach (var (name, mode) in styles) { var m = mode; _styleBtns[(int)m] = style.CreateFunction(name, Color.white, () => { mod.SetCameraMode(m); MarkStyles(m); }); }
            MarkStyles(cfg.DefaultMode);
            var adjust = style.CreatePage("Move it a bit", Color.cyan, 8, true);
            var tp = adjust.CreatePage("Third person", Color.white, 8, true);
            tp.CreateFloat("Distance", Color.white, cfg.ThirdPersonDistance, 0.1f, 0.3f, 6f, v => cfg.ThirdPersonDistance = v);
            tp.CreateFloat("Height", Color.white, cfg.ThirdPersonHeight, 0.05f, -1f, 3f, v => cfg.ThirdPersonHeight = v);
            tp.CreateFloat("Left / right", Color.white, cfg.ThirdPersonSide, 0.05f, -2f, 2f, v => cfg.ThirdPersonSide = v);
            var ch = adjust.CreatePage("Chest bodycam", Color.white, 8, true);
            ch.CreateFloat("Field of view", Color.white, cfg.ChestFov, 5f, 10f, 150f, v => cfg.ChestFov = v);
            ch.CreateFloat("Forward", Color.white, cfg.ChestForward, 0.02f, -0.5f, 1f, v => cfg.ChestForward = v);
            ch.CreateFloat("Height", Color.white, cfg.ChestHeight, 0.02f, -1f, 1f, v => cfg.ChestHeight = v);
            ch.CreateFloat("Left / right", Color.white, cfg.ChestSide, 0.02f, -1f, 1f, v => cfg.ChestSide = v);
            ch.CreateFloat("Tilt", Color.white, cfg.ChestPitch, 5f, -60f, 60f, v => cfg.ChestPitch = v);
            var gun = adjust.CreatePage("Gun cam", Color.white, 8, true);
            gun.CreateFloat("Height", Color.white, cfg.GunCamUp, 0.01f, -0.3f, 0.4f, v => { cfg.GunCamUp = v; Save(); });
            gun.CreateFloat("Back", Color.white, cfg.GunCamBack, 0.02f, -0.3f, 0.8f, v => { cfg.GunCamBack = v; Save(); });
            gun.CreateFloat("Left / right", Color.white, cfg.GunCamSide, 0.01f, -0.3f, 0.3f, v => { cfg.GunCamSide = v; Save(); });

            var lens = cam.CreatePage("Zoom, lens + light", Color.white, 8, true);
            lens.CreateFloat("Camera field of view", Color.white, cfg.Fov, 5f, 10f, 150f, v => cfg.Fov = v);
            lens.CreateFloat("Fisheye", Color.white, cfg.Fisheye, 0.1f, 0f, 1f, v => { cfg.Fisheye = v; Save(); });
            lens.CreateFloat("Steady (less shake)", Color.white, cfg.Steady, 0.1f, 0f, 1f, v => { cfg.Steady = v; Save(); });
            lens.CreateBool("Zoom by hand", Color.white, cfg.PinchZoom, v => { cfg.PinchZoom = v; Save(); });
            Help(lens, "How to zoom by hand", "Hold the camera in one hand. With your other hand empty, hold its trigger and pull your hands apart to zoom in, or together to zoom out.");
            lens.CreateEnum("Overlay on the camera", Color.white, cfg.OverlayCamera, v => { cfg.OverlayCamera = (Overlay)v; Save(); mod.ReapplyEffects(); });
            lens.CreateBool("Camera light", Warm, cfg.CamLight, v => { cfg.CamLight = v; Save(); });
            lens.CreateFloat("Light brightness", Warm, cfg.CamLightPower, 0.2f, 0.2f, 3f, v => { cfg.CamLightPower = v; Save(); });

            var hold = cam.CreatePage("Holding it", Color.white, 8, true);
            hold.CreateFunction("Put in left hand", Color.cyan, () => mod.CameraToHand(1));
            hold.CreateFunction("Put in right hand", Color.cyan, () => mod.CameraToHand(2));
            MenuV2.LockHand(hold.CreatePage("Lock to a hand", Color.white, 8, true), cfg);
            hold.CreateFunction("Flip camera", Color.white, () => mod.FlipCamera());
            hold.CreateFunction("Hide / show camera", Color.white, () => mod.ToggleHidden());
            hold.CreateBool("Trigger = photo / record", Color.white, cfg.ControllerShortcuts, v => { cfg.ControllerShortcuts = v; Save(); });
            hold.CreateBool("Let go = it falls", Color.white, cfg.ThrowCamera, v => { cfg.ThrowCamera = v; Save(); });
            hold.CreateFloat("Tilt in hand", Color.white, cfg.GripAngle, 5f, -90f, 90f, v => cfg.GripAngle = v);
            hold.CreateFloat("Smoothing", Color.white, cfg.Smoothing, 0.05f, 0f, 0.9f, v => cfg.Smoothing = v);

            var pv = cam.CreatePage("Screens", Color.white, 8, true);
            pv.CreateBool("Screen on the camera", Color.white, cfg.PreviewEnabled, v => mod.SetPreview(v));
            pv.CreateBool("Floating screen", Color.white, cfg.HoverPreview, v => mod.SetHoverPreview(v));
            pv.CreateBool("Screen on your wrist", Color.white, cfg.WristPreview, v => { cfg.WristPreview = v; SaveCam(); });
            pv.CreateBool("Wrist: use the right one", Color.white, cfg.WristPreviewRight, v => { cfg.WristPreviewRight = v; SaveCam(); });
            pv.CreateInt("Screen FPS", Color.white, cfg.PreviewFps, 6, 6, 72, v => cfg.PreviewFps = v);
            pv.CreateBool("Shadows on the screen", Color.white, cfg.PreviewShadows, v => { cfg.PreviewShadows = v; mod.RefreshCamera(); });
            pv.CreateBool("Controls text on camera", Color.white, cfg.CameraLabel, v => mod.SetCameraLabel(v));
            pv.CreateBool("Camera can see menus", Color.white, cfg.CameraSeesMenu, v =>
            {
                cfg.CameraSeesMenu = v; SaveCam();
                Notify(v ? "The camera now shows BoneMenu and the game menus (wrist chat stays hidden)" : "Menus are hidden from the camera again", 3f);
            });

            LivePage(cam, mod, cfg);
            FilmPage(cam, mod, cfg);

            var help = cam.CreatePage("How to use", Info, 8, true);
            void Tip(string line, string more) => help.CreateFunction(line, Color.white, () => Notify(more, 4f));
            Tip("Grab a handle (grip)", "Squeeze grip on either handle, like any item.");
            Tip("Tap trigger = photo", "While holding the camera, tap that hand's trigger to take a photo.");
            Tip("Hold trigger = record / stop", "Hold the trigger until the bar on the camera fills: recording starts. Do it again to stop.");
            Tip("Let go = it floats", "Let go and it stays in the air where you left it.");
            Tip("Saved to the Quest gallery", "Straight into the gallery, no file manager or permissions needed.");
        }

        // Streams the camera view to Twitch / YouTube / Kick / TikTok over RTMP.
        private static void LivePage(Page cam, Mod mod, Config cfg)
        {
            var live = cam.CreatePage("Livestream", new Color(1f, 0.3f, 0.35f), 8, true);
            live.CreateFunction("Go live / end stream", Color.red, () => mod.ToggleStreaming());
            live.CreateFunction("Stream status", Color.white, () => Notify(mod.StreamStatus, 3f));
            live.CreateFunction(string.IsNullOrWhiteSpace(cfg.StreamKey) ? "Stream key: NOT SET (press for how)" : "Stream key: set", string.IsNullOrWhiteSpace(cfg.StreamKey) ? Color.yellow : Color.green,
                () => { cfg.EnsureStreamSection(); Notify("Open UserData/QuestShade/QuestShade.ini, find [Stream], paste your Server + Key, save. It reloads by itself.", 7f); });
            live.CreateBool("Vertical 9:16 (TikTok / Shorts)", Color.white, cfg.StreamVertical, v =>
            {
                if (mod.Streaming) { Notify("End the stream first, then switch", 2f); return; }
                cfg.StreamVertical = v; cfg.EnsureStreamSection(); cfg.SetKey("Stream", "Vertical", v ? "true" : "false");
                Notify(v ? $"Vertical stream: {cfg.StreamHeight}x{cfg.StreamWidth}" : $"Landscape stream: {cfg.StreamWidth}x{cfg.StreamHeight}", 2f);
            });
            live.CreateFunction("Quality / size", Color.gray, () =>
            {
                int sw = cfg.StreamVertical ? cfg.StreamHeight : cfg.StreamWidth, sh = cfg.StreamVertical ? cfg.StreamWidth : cfg.StreamHeight;
                Notify($"{sw}x{sh} {cfg.StreamFps}fps {cfg.StreamBitrateKbps} kbps. Change Quality / Fps / Bitrate under [Stream] in QuestShade.ini (lower it if the stream falls behind).", 6f);
            });
            live.CreateFunction("Streams show a QuestShade watermark", Color.gray, () => Notify("Only on the stream, never in your headset or saved videos.", 3f));
            cfg.EnsureStreamSection();

            // Your live chat floating over a wrist. Only you see it, never the stream or recordings.
            var chat = live.CreatePage("Chat on your wrist", new Color(1f, 0.45f, 0.5f), 8, true);
            chat.CreateBool("Show chat", Color.white, cfg.ChatOnWrist, v => { cfg.ChatOnWrist = v; cfg.SaveMenuSettings(); });
            _chatLeft = chat.CreateFunction("Left wrist", cfg.ChatRightWrist ? Color.white : Color.green, () => { cfg.ChatRightWrist = false; cfg.SaveMenuSettings(); MarkChat(cfg); });
            _chatRight = chat.CreateFunction("Right wrist", cfg.ChatRightWrist ? Color.green : Color.white, () => { cfg.ChatRightWrist = true; cfg.SaveMenuSettings(); MarkChat(cfg); });
            chat.CreateInt("Lines shown", Color.white, cfg.ChatLines, 1, 2, 12, v => { cfg.ChatLines = v; cfg.SaveMenuSettings(); });
            chat.CreateFunction("Status", Color.white, () => Notify("YouTube: " + ChatReader.YouTubeStatus + "  |  Twitch: " + ChatReader.TwitchStatus, 4f));
            chat.CreateFunction("Reconnect", Color.white, () => { ChatReader.Restart(cfg.ChatTwitch, cfg.ChatYouTube); Notify("Reconnecting chat", 2f); });
            chat.CreateFunction("How to set it up", Info, () => { cfg.EnsureStreamSection(); Notify("In QuestShade.ini under [Stream]: ChatYouTube = your @handle (or the stream link), ChatTwitch = your channel name. Save, it reloads by itself.", 8f); });
        }

        // Camera moves and the Timeline mod.
        private static void FilmPage(Page cam, Mod mod, Config cfg)
        {
            var film = cam.CreatePage("Filmmaking", Color.white, 8, true);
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

        // ---------- Presets ----------
        private static void PresetsPage(Page root, Mod mod, Config cfg)
        {
            var presets = root.CreatePage("Presets (colours + look)", Color.cyan, 8, true);
            presets.CreateBool("Effects on", Color.green, cfg.Enabled, v => mod.SetEffectsEnabled(v));
            presets.CreateFunction("Next preset", Color.white, () => mod.StepPreset(1));
            var choose = presets.CreatePage("Choose preset", Color.white, 8, true);
            _builtinPage = choose.CreatePage("Built-in", Color.white, 8, true);
            _presetPage = choose.CreatePage("Yours + downloaded", Color.cyan, 8, true);
            PresetEditorUi.Build(presets, mod, cfg);
            _importPage = presets.CreatePage("ReShade imports", Color.cyan, 8, true);

            var look = presets.CreatePage("Extras on top of any preset", Color.white, 8, true);
            var bloom = look.CreatePage("Bloom + blur", Color.white, 8, true);
            bloom.CreateBool("On every preset", Color.green, cfg.BloomDofAll, v => { cfg.BloomDofAll = v; mod.ReapplyEffects(); });
            bloom.CreateFloat("Bloom strength", Color.white, cfg.BloomStrength, 0.25f, 0f, 4f, v => { cfg.BloomStrength = v; mod.ReapplyEffects(); });
            bloom.CreateFloat("Blur strength", Color.white, cfg.BlurStrength, 0.25f, 0f, 3f, v => { cfg.BlurStrength = v; mod.ReapplyEffects(); });
            bloom.CreateBool("On photos + video", Color.white, cfg.BloomDofCapture, v => { cfg.BloomDofCapture = v; mod.ReapplyEffects(); });
            bloom.CreateBool("On the camera's screen", Color.white, cfg.BloomDofPreview, v => { cfg.BloomDofPreview = v; mod.ReapplyEffects(); });
            var mb = look.CreatePage("Motion blur (camera)", Color.white, 8, true);
            mb.CreateBool("Motion blur", Color.white, cfg.MotionBlur, v => { cfg.MotionBlur = v; cfg.SaveMenuSettings(); mod.ReapplyEffects(); });
            mb.CreateFloat("Strength", Color.white, cfg.MotionBlurStrength, 0.05f, 0f, 1f, v => { cfg.MotionBlurStrength = v; cfg.SaveMenuSettings(); });
            var eye = look.CreatePage("Eye adaptation", Color.white, 8, true);
            Help(eye, "What's this?", "Walk into a dark room: it starts dark, then your eyes adjust and it brightens. Walk back out: it's blinding for a moment, then settles.");
            eye.CreateBool("Eye adaptation", Color.green, cfg.EyeAdapt, v => { cfg.EyeAdapt = v; mod.ReapplyEffects(); });
            eye.CreateFloat("How much", Color.white, cfg.EyeAdaptStrength, 0.1f, 0f, 1.5f, v => { cfg.EyeAdaptStrength = v; mod.ReapplyEffects(); });
            eye.CreateFloat("How fast", Color.white, cfg.EyeAdaptSpeed, 0.25f, 0.25f, 3f, v => cfg.EyeAdaptSpeed = v);
            look.CreateFloat("Brighten very dark maps", Color.white, cfg.DarkMaps, 0.1f, 0f, 1f, v => { cfg.DarkMaps = v; cfg.SaveMenuSettings(); mod.ReapplyEffects(); });
        }

        // ---------- What you see through your own eyes ----------
        private static void HeadsetPage(Page root, Mod mod, Config cfg)
        {
            void Save() => cfg.SaveMenuSettings();
            void SaveFx() { cfg.SaveMenuSettings(); mod.ReapplyEffects(); }
            var head = root.CreatePage("Your headset view (FOV, blur)", RowSkin.Accent, 8, true);
            head.CreateFloat("Field of view (100 = normal)", Color.green, Mathf.Round(ZoomToFov(cfg.HeadsetZoom) / 5f) * 5f, 5f, 40f, NormalFov, v => { cfg.HeadsetZoom = FovToZoom(v); Save(); });
            head.CreateBool("Blur far things", Color.white, cfg.HeadsetDof, v => { cfg.HeadsetDof = v; SaveFx(); });
            head.CreateFloat("Lens dirt", Color.white, cfg.HeadsetDirt, 0.1f, 0f, 2f, v => { cfg.HeadsetDirt = v; SaveFx(); });
            head.CreateBool("Bloom (glow)", Color.white, cfg.HeadsetBloom, v => { cfg.HeadsetBloom = v; SaveFx(); });
            head.CreateEnum("Overlay", Color.white, cfg.OverlayHeadset, v => { cfg.OverlayHeadset = (Overlay)v; SaveFx(); });
            head.CreateFloat("Overlay strength", Color.white, cfg.OverlayStrength, 0.1f, 0f, 1f, v => { cfg.OverlayStrength = v; SaveFx(); });
            head.CreateBool("Hide your own body", Color.white, cfg.HideSelf, v => { cfg.HideSelf = v; Save(); });
            head.CreateBool("Hurt + death effects", Color.white, cfg.HeadsetHurt, v => { cfg.HeadsetHurt = v; Save(); });
            head.CreateFloat("Motion blur", Color.white, cfg.HeadsetBlur, 0.1f, 0f, 1f, v => { cfg.HeadsetBlur = v; Save(); });
            head.CreateBool("Presets show in your headset", Color.white, cfg.HeadsetEffects, v =>
            {
                cfg.HeadsetEffects = v; SaveFx();
                Notify(v ? "Presets show in your headset and on the camera" : "Presets only show on the camera now", 3f);
            });
            Help(head, "Feeling sick?", "Put field of view back to 100 and motion blur to 0. The headset can't show more than its normal view, so field of view only goes down (zooms in).");
        }

        // ---------- World ----------
        private static void WorldPage(Page root, Mod mod, Config cfg)
        {
            void Save() => cfg.SaveMenuSettings();
            var world = root.CreatePage("World (shadows, blood, clouds)", Warm, 8, true);

            var shadow = world.CreatePage("Shadows", Color.white, 8, true);
            shadow.CreateBool("Shadows", Color.green, cfg.Shadows, v => { cfg.Shadows = v; Save(); if (v) Shadows.Retry(); });
            shadow.CreateFloat("Darkness", Color.white, cfg.ShadowDarkness, 0.05f, 0.1f, 1f, v => { cfg.ShadowDarkness = v; Save(); });
            shadow.CreateBool("Soft edges (costs fps)", Color.white, cfg.SoftEdges, v => { cfg.SoftEdges = v; Save(); });
            shadow.CreateBool("Other players' shadows", Color.white, cfg.PlayerShadows, v => { cfg.PlayerShadows = v; Save(); });
            shadow.CreateBool("Lamps cast shadows (costs fps)", Color.white, cfg.LampShadows, v => { cfg.LampShadows = v; Save(); });

            MenuV2.BloodPage(world, cfg);

            var torch = world.CreatePage("Flashlights + lights", Color.white, 8, true);
            torch.CreateBool("Flashlight beams", Color.white, cfg.FlashlightBeams, v => { cfg.FlashlightBeams = v; Save(); });
            torch.CreateFloat("Flashlight boost", Color.white, cfg.FlashlightBoost, 0.25f, 0f, 2f, v => { cfg.FlashlightBoost = v; Save(); });
            torch.CreateBool("Lights light up what they hit", Color.white, cfg.RealLights, v => { cfg.RealLights = v; Save(); Lighting.Reapply(); });
            torch.CreateBool("Glowing Nullbodies", new Color(0.75f, 0.45f, 1f), cfg.NullbodyGlow, v => { cfg.NullbodyGlow = v; Save(); });

            world.CreateFloat("Wet floors", Color.white, cfg.Wet, 0.1f, 0f, 1f, v => { cfg.Wet = v; Save(); });
            world.CreateFloat("Clouds", Color.white, cfg.Clouds, 0.1f, 0f, 1f, v => { cfg.Clouds = v; Save(); });
            world.CreateFloat("Cloud speed", Color.white, cfg.CloudSpeed, 0.5f, 0f, 5f, v => { cfg.CloudSpeed = v; Save(); });
            world.CreateFloat("Reflections", Color.white, cfg.Reflections, 0.25f, 0f, 3f, v => { cfg.Reflections = v; Save(); Lighting.Reapply(); });
            world.CreateFloat("Less plastic shine", Color.white, cfg.LessShine, 0.1f, 0f, 1f, v => { cfg.LessShine = v; Save(); Lighting.Reapply(); });
            Help(world, "What costs fps?", "Wet floors, clouds and soft shadow edges are the heaviest. If the game falls far behind they switch off until it catches up.");
        }

        // ---------- Slow-mo ----------
        private static void SlowMoPage(Page root, Mod mod, Config cfg)
        {
            void Save() => cfg.SaveMenuSettings();
            var slow = root.CreatePage("Slow-mo", Color.white, 8, true);
            for (int i = 0; i < 4; i++) { int lvl = i; _slowBtns[i] = slow.CreateFunction(SlowMo.Names[i], i == 0 ? Color.green : Color.white, () => mod.SetSlowMo(lvl)); }
            slow.CreateBool("Camera zooms in on NPCs / objects", Color.white, cfg.SlowMoZoom, v => { cfg.SlowMoZoom = v; Save(); });
            var sfx = slow.CreatePage("Effects while it's slow", new Color(1f, 0.7f, 0.4f), 8, true);
            Help(sfx, "What's this?", "These fade in when slow-mo starts and out when it ends. 0 = off. Saturation below 0 drains colour, above 0 boosts it.");
            sfx.CreateFloat("Colour fringe", Color.white, cfg.SlowFxFringe, 0.1f, 0f, 1f, v => { cfg.SlowFxFringe = v; Save(); });
            sfx.CreateFloat("Saturation", Color.white, cfg.SlowFxSaturation, 0.1f, -1f, 1f, v => { cfg.SlowFxSaturation = v; Save(); });
            sfx.CreateFloat("Dark edges", Color.white, cfg.SlowFxVignette, 0.1f, 0f, 1f, v => { cfg.SlowFxVignette = v; Save(); });
            sfx.CreateFloat("Film grain", Color.white, cfg.SlowFxGrain, 0.1f, 0f, 1f, v => { cfg.SlowFxGrain = v; Save(); });
        }

        private static void MorePage(Page root, Mod mod, Config cfg)
        {
            var extra = root.CreatePage("More", Color.gray, 8, true);
            extra.CreateFunction("Join the QuestShade Discord", new Color(0.35f, 0.4f, 0.95f), () => mod.OpenDiscord());
            extra.CreateBool("New menu look", Color.white, cfg.MenuSkin, v => { cfg.MenuSkin = v; cfg.SaveMenuSettings(); Notify("Changes on the next page you open", 2f); });
            extra.CreateFunction("Save settings to ini", Color.yellow, () => { cfg.SaveMenuSettings(); Notify("Settings saved to QuestShade.ini"); });
        }
    }
}
