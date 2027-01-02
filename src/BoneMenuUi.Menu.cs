using System;
using System.Runtime.CompilerServices;
using BoneLib.BoneMenu;
using UnityEngine;

namespace QuestShade
{
    // The menu: only what people really change. Everything else keeps a good default and lives in QuestShade.ini.
    // Fun things that aren't about pictures or the camera go into QS Extras (its own mod, extras/), not in here.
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
            Try("View", () => ViewPage(root, mod, cfg));
            Try("Camera", () => CameraPage(root, mod, cfg));
            Try("Timeline", () => StudioMenu.Build(root, mod, cfg));
            if (Plat.Quest) Try("Livestream", () => { _live = root.CreatePage("Livestream", LiveRed, 0, true); DrawLive(); });
            Try("DLSS 5", () => DlssMenu.Build(root, cfg));
            if (Plat.PC) Try("ReShade", () => ReShadeMenu.Build(root, cfg));
            Try("Presets", () => PresetsPage(root, mod, cfg));
            if (Plat.Quest) // the PC game has its own shadows, light and glow
            {
                Try("Your view", () => HeadsetPage(root, mod, cfg));
                Try("Shadows", () => ShadowPage(root, cfg));
                Try("Performance", () => MenuV2.Performance(root, mod, cfg));
            }
            Try("Fusion optimization", () => MenuV2.Fusion(root, cfg));
            if (Plat.Quest) Try("More", () => MorePage(root, mod, cfg));
            Try("Preset list", () => RefreshPresets(cfg));
#if !THUNDERSTORE
            if (Plat.Quest && !ExtrasLink.Installed) Try("Download QS Extras", () => { FunctionElement get = null; get = root.CreateFunction("Download QS Extras", new Color(0.72f, 0.32f, 1f), () => ExtrasGet.Start(s => { get.ElementName = s; })); });
#endif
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

        // ---------- View ----------
        // What the camera films from. Right on the first page, so you can switch in the middle of a recording.
        private static readonly (string, CamMode)[] Views =
        {
            ("In your hand", CamMode.Hand), ("Selfie", CamMode.Selfie), ("First person", CamMode.FirstPerson), ("Third person", CamMode.ThirdPerson),
            ("Helmet cam", CamMode.HelmetView), ("Chest cam", CamMode.Chest), ("Police bodycam", CamMode.PoliceCam), ("On your gun", CamMode.Gun),
        };

        private static void ViewPage(Page root, Mod mod, Config cfg)
        {
            var view = root.CreatePage("View", Color.cyan, 0, true);
            void Use(CamMode m) { mod.SetCameraMode(m, true); MarkStyles(m); }
            view.CreateFunction("Next view", Color.cyan, () => Use(Views[(Array.FindIndex(Views, v => v.Item2 == cfg.DefaultMode) + 1) % Views.Length].Item2));
            foreach (var (name, mode) in Views) { var m = mode; _styleBtns[(int)m] = view.CreateFunction(name, Color.white, () => Use(m)); }
            MarkStyles(cfg.DefaultMode);
        }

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

            _zoom = cam.CreateFloat("Zoom (field of view)", Color.white, mod.LiveFov, 5f, 10f, 150f, v => { if (!_zoomQuiet) mod.SetLiveFov(v); });
            cam.CreateBool("Motion blur", Color.white, cfg.MotionBlur, v => { cfg.MotionBlur = v; Save(); mod.ReapplyEffects(); });
            cam.CreateBool("Screen on your wrist", Color.white, cfg.WristPreview, v => { cfg.WristPreview = v; SaveCam(); });
            if (Plat.PC) cam.CreateBool("PC screen shows the camera", Color.white, cfg.CameraOnPcScreen, v => { cfg.CameraOnPcScreen = v; Save(); Notify(v ? "The game's window on your PC shows what the camera sees while it's out." : "The game's window on your PC shows your headset's view.", 3f); });

            var over = cam.CreatePage("Overlay", Color.white, 0, true);
            over.CreateEnum("Overlay", Color.white, cfg.OverlayCamera, v => { cfg.OverlayCamera = (Overlay)v; Save(); mod.ReapplyEffects(); });
            over.CreateEnum("Date + time", Color.white, cfg.Timestamp, v => { cfg.Timestamp = (StampMode)v; Save(); });
            over.CreateString("Name on the GoPro one", Color.white, cfg.OverlayName, v => { var no = Bans.Refuses(Config.OverlayLine(v)); if (no != null) { Notify(no, 3f); return; } cfg.OverlayName = Config.OverlayLine(v); Save(); });
            over.CreateString("Number on the bodycam one", Color.white, cfg.OverlayNumber, v => { cfg.OverlayNumber = Config.OverlayLine(v); Save(); });

            if (Plat.PC) { over.CreateFloat("Overlay strength", Color.white, cfg.OverlayStrength, 0.1f, 0f, 1f, v => { cfg.OverlayStrength = v; Save(); mod.ReapplyEffects(); }); InputMenu.Build(cam, mod, cfg); }
            var set = cam.CreatePage("Camera settings", Color.white, 0, true);
            if (Plat.PC) PcVideo(set, cfg, Save);
            else set.CreateInt("Video fps", Color.white, cfg.RecordFps, 5, 15, 60, v => { cfg.RecordFps = v; Save(); Notify(v > 30 ? "Takes effect on your next video. Above 30 costs more fps while recording." : "Takes effect on your next video.", 2.5f); });
            set.CreateBool("Vertical video (9:16)", Color.white, cfg.Vertical, v => { cfg.Vertical = v; Save(); });
            set.CreateBool("Microphone", Color.white, cfg.RecordMic, v => mod.SetMic(v));
            set.CreateInt("Photo timer (s)", Color.white, cfg.PhotoTimer, 1, 0, 10, v => { cfg.PhotoTimer = v; Save(); });
            set.CreateFloat("Steady (less shake)", Color.white, cfg.Steady, 0.1f, 0f, 1f, v => { cfg.Steady = v; Save(); });
            set.CreateFloat("Gunshots shake the camera (0 = off)", Color.white, cfg.GunShake, 0.25f, 0f, 2f, v => { cfg.GunShake = v; Save(); });
            set.CreateFloat("Fisheye", Color.white, cfg.Fisheye, 0.1f, 0f, 1f, v => { cfg.Fisheye = v; Save(); });
            set.CreateBool("Camera light", Warm, cfg.CamLight, v => { cfg.CamLight = v; Save(); });
            Help(set, "How to use the camera", "Squeeze grip anywhere on it to grab it. Tap trigger for a photo, hold trigger to record. Let go and it floats. " + (Plat.PC ? "While it's out, your PC's screen shows what it sees. Everything saves to QuestShade in your Pictures and Videos folders. Keyboard: F10 photo, R record, F9 camera." : "Everything saves to your Quest gallery."));
            if (Plat.PC) { ExtrasPages(cam, mod, cfg); FilmPage(cam, mod, cfg); } // no "More" page there
        }

        // PC only: how big videos are and how many pictures a second they have. Press to go to the next one.
        private static void PcVideo(Page set, Config cfg, Action save)
        {
            FunctionElement size = null, speed = null, drive = null;
            string Size() => "Video resolution: " + cfg.PcSize; string Speed() => $"Video frame rate: {cfg.RecordFps} FPS";
            size = set.CreateFunction(Size(), Color.cyan, () =>
            {
                cfg.SetPcSize(Config.PcSizes[(Array.IndexOf(Config.PcSizes, cfg.PcSize) + 1) % Config.PcSizes.Length]); save(); size.ElementName = Size();
                Notify(cfg.PcSize == "4K" ? "Videos: 4K. Needs a strong PC and makes big files." : "Videos: " + cfg.PcSize, 2.5f);
            });
            speed = set.CreateFunction(Speed(), Color.cyan, () =>
            {
                int next = Array.Find(Config.PcSpeeds, s => s > cfg.RecordFps); cfg.RecordFps = next > 0 ? next : Config.PcSpeeds[0]; save(); speed.ElementName = Speed();
                // A video can't have more pictures than the game makes.
                float hz = ShaderPack.HeadsetActive ? UnityEngine.XR.XRDevice.refreshRate : 0f;
                Notify(hz > 1f && hz < cfg.RecordFps - 1 ? $"Videos: {cfg.RecordFps} FPS. Your headset runs at {hz:0} Hz, so you get {hz:0} at most. Set it to {cfg.RecordFps} Hz or more in your headset's PC app." : $"Videos: {cfg.RecordFps} FPS", hz > 1f && hz < cfg.RecordFps - 1 ? 6f : 2.5f);
            });
            drive = set.CreateFunction(DriveName(), Color.cyan, () =>
            {
                if (_mod.Filming) { Notify("Stop the recording first.", 2.5f); return; }
                var all = PhotoSaver.Drives(); int at = all.IndexOf(PhotoSaver.DriveNow); bool ok = false;
                for (int n = 1; n <= all.Count && !ok; n++) { string d = all[(at + n + all.Count) % all.Count]; ok = PhotoSaver.PcDrive(d); if (ok) cfg.VideoDrive = d; }
                save(); drive.ElementName = DriveName();
                Notify(all.Count < 2 ? "This PC has only one drive for videos." : "Videos are saved in " + PhotoSaver.VideoFolder, 4f);
            });
            set.CreateBool("Smaller video files", Color.white, cfg.SmallVideos, v => { cfg.SmallVideos = v; save(); Notify(v ? "Smaller files, and they look the same." : "Full size files.", 2.5f); });
        }

        private static string DriveName()
        {
            string d = PhotoSaver.DriveNow; long free = PhotoSaver.Free(d); return "Save videos on: " + (d.Length == 0 ? "Videos folder" : d) + (free >= 0 ? $" ({free >> 30} GB free)" : "");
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
            if (Plat.PC)
            {
                presets.CreateBool("Presets show in your headset", Color.white, cfg.HeadsetEffects, v => { cfg.HeadsetEffects = v; cfg.SaveMenuSettings(); mod.ReapplyEffects(); });
                presets.CreateFloat("Extra glow (0 = BONELAB's own)", Color.white, cfg.ExtraGlow, 0.25f, 0f, 6f, v => { cfg.SetExtraGlow(v); cfg.SaveMenuSettings(); mod.ReapplyEffects(); });
            }
            else presets.CreateFloat("Extra glow (camera)", Color.white, cfg.BloomDofAll ? cfg.BloomStrength : 0f, 0.5f, 0f, 10f, v => { cfg.BloomDofAll = v > 0f; if (v > 0f) cfg.BloomStrength = v; cfg.SaveMenuSettings(); mod.ReapplyEffects(); });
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
            head.CreateFloat("Lens flare (0 = off)", Color.white, cfg.HeadsetFlare, 0.25f, 0f, 2f, v => { cfg.HeadsetFlare = v; SaveFx(); });
            head.CreateFloat("Motion blur (0 = off)", Color.white, cfg.HeadsetBlur, 0.1f, 0f, 1f, v => { cfg.HeadsetBlur = v; Save(); });
            head.CreateBool("Blur far things", Color.white, cfg.HeadsetDof, v => { cfg.HeadsetDof = v; SaveFx(); });
            head.CreateFloat("Lens dirt (near bright light)", Color.white, cfg.HeadsetDirt, 0.25f, 0f, 2f, v => { cfg.HeadsetDirt = v; SaveFx(); });
            head.CreateEnum("Overlay", Color.white, (HeadsetOverlay)(int)cfg.OverlayHeadset, v => { cfg.OverlayHeadset = (Overlay)(int)(HeadsetOverlay)v; SaveFx(); });
        }

        // ---------- Shadows ----------
        private static void ShadowPage(Page root, Config cfg)
        {
            void Save() => cfg.SaveMenuSettings();
            var page = root.CreatePage("Shadows", Warm, 0, true);
            page.CreateBool("Shadows", Color.white, cfg.Shadows, v => { cfg.Shadows = v; Save(); if (v) Shadows.Retry(); });
            page.CreateFloat("Shadow darkness", Color.white, cfg.ShadowDarkness, 0.05f, 0.1f, 1f, v => { cfg.ShadowDarkness = v; Save(); });
            page.CreateEnum("Shadow quality", Color.white, cfg.ShadowQuality, v => { cfg.ShadowQuality = (ShadowRes)v; Save(); });
            page.CreateBool("Soft shadow edges", Color.white, cfg.SoftShadows, v => { cfg.SoftShadows = v; Save(); });
            page.CreateBool("Walls cast shadows too", Color.white, cfg.WallShadows, v => { cfg.WallShadows = v; cfg.FlashlightWorldShadows = v; Save(); });
            page.CreateBool("Guess the sun if a map has none", Color.white, cfg.GuessSun, v => { cfg.GuessSun = v; Save(); });
            page.CreateBool("Lamps cast shadows and light", Color.white, cfg.LampLight, v => { cfg.LampLight = v; Save(); });
        }

        private static void MorePage(Page root, Mod mod, Config cfg)
        {
            var more = root.CreatePage("More", Color.gray, 0, true);
            FilmPage(more, mod, cfg);
            ExtrasPages(more, mod, cfg);
#if !THUNDERSTORE
            if (Plat.Quest) more.CreateBool("Fast runtime", Color.white, !FastRuntime.Off, v => Notify(FastRuntime.Switch(v), 4f));
#endif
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

            if (Plat.PC) return;
            var look = more.CreatePage("More look settings", Color.white, 0, true);
            look.CreateFloat("Brighten very dark maps", Color.white, cfg.DarkMaps, 0.1f, 0f, 1f, v => { cfg.DarkMaps = v; SaveFx(); });
            look.CreateBool("Other players' shadows", Color.white, cfg.PlayerShadows, v => { cfg.PlayerShadows = v; Save(); });
            look.CreateFloat("Shadow distance (metres)", Color.white, Mathf.Max(cfg.ShadowMapRange, 8f) * 1.5f, 1.5f, 12f, 24f, v => { cfg.ShadowMapRange = v / 1.5f; Save(); });
            look.CreateFloat("Reflections", Color.white, cfg.Reflections, 0.25f, 0f, 3f, v => { cfg.Reflections = v; Save(); Lighting.Reapply(); });
            look.CreateBool("Eyes adjust to the dark", Color.white, cfg.EyeAdapt, v => { cfg.EyeAdapt = v; SaveFx(); });
            look.CreateFloat("Overlay strength", Color.white, cfg.OverlayStrength, 0.1f, 0f, 1f, v => { cfg.OverlayStrength = v; SaveFx(); });
        }

        // Camera moves. The Timeline studio has its own page, see StudioMenu.
        private static void FilmPage(Page root, Mod mod, Config cfg)
        {
            var film = root.CreatePage("Filmmaking", Color.white, 0, true);
            var mv = film.CreatePage("Record a camera move", Color.white, 0, true);
            Help(mv, "How to use", "Press Record move, move the camera around however you like, press it again to stop. Play move replays it exactly.");
            _moveRecBtn = mv.CreateFunction("Record move", Color.red, () => mod.MoveRecord());
            mv.CreateFunction("Play move", Color.cyan, () => mod.MovePlay(false));
            mv.CreateFunction("Play move + record video", new Color(1f, 0.45f, 0.45f), () => mod.MovePlay(true));
            mv.CreateFunction("Stop", Color.white, () => mod.TimelineStop());
        }

    }
}
