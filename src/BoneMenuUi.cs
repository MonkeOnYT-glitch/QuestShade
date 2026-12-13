using System;
using System.Runtime.CompilerServices;
using BoneLib.BoneMenu;
using BoneLib.Notifications;
using UnityEngine;

namespace QuestShade
{
    internal static class BoneMenuUi
    {
        private static Page _presetPage, _builtinPage;
        private static Mod _mod;
        private static readonly Color Accent = new Color(0.55f, 0.85f, 1f);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Build(Mod mod, Config cfg)
        {
            _mod = mod;
            var root = Page.Root.CreatePage("QuestShade", Accent, 8, true);


            var info = new Color(1f, 0.75f, 0.35f);

            var cam = root.CreatePage("Camera", Color.white, 8, true);
            cam.CreateFunction("Open / close camera", Color.green, () => mod.ToggleCamera());
            cam.CreateFunction("Put camera in left hand", Color.cyan, () => mod.CameraToHand(1));
            cam.CreateFunction("Put camera in right hand", Color.cyan, () => mod.CameraToHand(2));
            var shoot = cam.CreatePage("Shoot", Color.cyan, 8, true);
            shoot.CreateFunction("Take photo", Color.cyan, () => mod.TakePhoto());
            shoot.CreateFunction("Record / stop", Color.red, () => mod.ToggleRecording());
            shoot.CreateInt("Photo timer (s)", Color.white, cfg.PhotoTimer, 1, 0, 10, v => cfg.PhotoTimer = v);
            // Livestream: streams the camera view to Twitch / YouTube / Kick / TikTok over RTMP (out of beta in 1.7.83).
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
            }
            var view = cam.CreatePage("View", Color.white, 8, true);
            view.CreateEnum("Mode", Color.white, cfg.DefaultMode, v => mod.SetCameraMode((CamMode)v));
            view.CreateFunction("Flip camera", Color.white, () => mod.FlipCamera());
            view.CreateFloat("Field of view", Color.white, cfg.Fov, 5f, 10f, 150f, v => cfg.Fov = v);
            view.CreateFloat("Fisheye", Color.white, cfg.Fisheye, 0.1f, 0f, 1f, v => { cfg.Fisheye = v; cfg.SaveMenuSettings(); });
            view.CreateEnum("Timestamp", Color.white, cfg.Timestamp, v => { cfg.Timestamp = (StampMode)v; cfg.SaveMenuSettings(); });
            view.CreateBool("Vertical (9:16) photos + video", Color.white, cfg.Vertical, v => { cfg.Vertical = v; cfg.SaveMenuSettings(); });
            view.CreateFunction("Hide / show camera", Color.white, () => mod.ToggleHidden());
            var audio = cam.CreatePage("Audio", Color.white, 8, true);
            audio.CreateBool("Game audio", Color.white, cfg.RecordGameAudio, v => { cfg.RecordGameAudio = v; cfg.SaveMenuSettings(); });
            audio.CreateBool("Microphone", Color.white, cfg.RecordMic, v => mod.SetMic(v));
            var pv = cam.CreatePage("Preview screen", Color.white, 8, true);
            pv.CreateBool("Preview on", Color.white, cfg.PreviewEnabled, v => mod.SetPreview(v));
            pv.CreateBool("Hover preview", Color.white, cfg.HoverPreview, v => mod.SetHoverPreview(v));
            pv.CreateInt("Preview FPS", Color.white, cfg.PreviewFps, 6, 6, 72, v => cfg.PreviewFps = v);
            pv.CreateBool("Preview shadows", Color.white, cfg.PreviewShadows, v => { cfg.PreviewShadows = v; mod.RefreshCamera(); });
            var hold = cam.CreatePage("Holding + placement", Color.white, 8, true);
            hold.CreateFloat("Grip angle (tilt in hand)", Color.white, cfg.GripAngle, 5f, -90f, 90f, v => cfg.GripAngle = v);
            hold.CreateFloat("Smoothing", Color.white, cfg.Smoothing, 0.05f, 0f, 0.9f, v => cfg.Smoothing = v);
            hold.CreateBool("Controls text on camera", Color.white, cfg.CameraLabel, v => mod.SetCameraLabel(v));
            hold.CreateBool("Trigger = photo / record", Color.white, cfg.ControllerShortcuts, v => { cfg.ControllerShortcuts = v; cfg.SaveMenuSettings(); });
            var tp = hold.CreatePage("Third person", Color.white, 8, true);
            tp.CreateFloat("Distance", Color.white, cfg.ThirdPersonDistance, 0.1f, 0.3f, 6f, v => cfg.ThirdPersonDistance = v);
            tp.CreateFloat("Height", Color.white, cfg.ThirdPersonHeight, 0.05f, -1f, 3f, v => cfg.ThirdPersonHeight = v);
            tp.CreateFloat("Shoulder offset", Color.white, cfg.ThirdPersonSide, 0.05f, -2f, 2f, v => cfg.ThirdPersonSide = v);
            var ch = hold.CreatePage("Chest (bodycam)", Color.white, 8, true);
            ch.CreateFloat("Field of view", Color.white, cfg.ChestFov, 5f, 10f, 150f, v => cfg.ChestFov = v);
            ch.CreateFloat("Forward", Color.white, cfg.ChestForward, 0.02f, -0.5f, 1f, v => cfg.ChestForward = v);
            ch.CreateFloat("Height", Color.white, cfg.ChestHeight, 0.02f, -1f, 1f, v => cfg.ChestHeight = v);
            ch.CreateFloat("Side", Color.white, cfg.ChestSide, 0.02f, -1f, 1f, v => cfg.ChestSide = v);
            ch.CreateFloat("Pitch", Color.white, cfg.ChestPitch, 5f, -60f, 60f, v => cfg.ChestPitch = v);
            var recLook = cam.CreatePage("Recording look", Color.white, 8, true);
            recLook.CreateBool("Videos match the preview", Color.white, cfg.MatchPreview, v => cfg.MatchPreview = v);
            recLook.CreateBool("Blurry + red when hurt", new Color(1f, 0.5f, 0.5f), cfg.HurtEffect, v => { cfg.HurtEffect = v; cfg.SaveMenuSettings(); });
            var help = cam.CreatePage("How to use", Color.yellow, 8, true);
            void Tip(string line, string more) => help.CreateFunction(line, Color.white, () => Notify(more, 4f));
            Tip("Grab a handle (grip)", "Squeeze grip on either handle, like any item.");
            Tip("Tap trigger = photo", "While holding the camera, tap that hand's trigger to take a photo.");
            Tip("Hold trigger = record / stop", "Hold the trigger until the bar on the camera fills: recording starts. Do it again to stop.");
            Tip("Let go = it floats", "Let go and it stays in the air where you left it.");
            Tip("Saved to the Quest gallery", "Straight into the gallery, no file manager or permissions needed.");

            var presets = root.CreatePage("Presets", Color.cyan, 8, true);
            presets.CreateBool("Effects on", Color.green, cfg.Enabled, v => mod.SetEffectsEnabled(v));
            presets.CreateFunction("Next preset", Color.white, () => mod.StepPreset(1));
            var choose = presets.CreatePage("Choose preset", Color.white, 8, true);
            _builtinPage = choose.CreatePage("Built-in", Color.white, 8, true);
            _presetPage = choose.CreatePage("Yours + downloaded", Color.cyan, 8, true);
            PresetEditorUi.Build(presets, mod, cfg);
            _importPage = presets.CreatePage("ReShade imports", Color.cyan, 8, true);

            // A problem in here must never cost you the rest of the menu (or the camera hookups that come after it).
            if (mod.Beta) { try { MenuV2.Build(root, mod, cfg); } catch (Exception e) { Mod.Log.Warning("2.0 menu page failed: " + e); } }
            if (mod.Beta)
            {
                // Beta features (Testers only): everything new from the roadmap, in one place to try out.
                var beta = root.CreatePage("Beta features", new Color(0.45f, 0.9f, 1f), 8, true);
                beta.CreateFunction("New in this beta: try them and tell us!", info, () => Notify("Slow-mo, camera timeline, helmet + shoulder cams, hurt/death effects, glowing Nullbodies and lamp shadows. Feedback in #public-feedback.", 6f));

                beta.CreateBool("Camera can see the BoneMenu", Color.white, cfg.CameraSeesMenu, v =>
                {
                    cfg.CameraSeesMenu = v; cfg.SaveMenuSettings(); mod.RefreshCamera();
                    Notify(v ? "The camera now shows BoneMenu and the game menus (wrist chat stays hidden)" : "Menus are hidden from the camera again", 3f);
                });

                // Wrist chat: your live chat floating over a wrist. Only you see it, never the stream or recordings.
                var chat = beta.CreatePage("Wrist chat (livestream)", new Color(1f, 0.45f, 0.5f), 8, true);
                chat.CreateBool("Show chat on wrist", Color.white, cfg.ChatOnWrist, v => { cfg.ChatOnWrist = v; cfg.SaveMenuSettings(); });
                _chatLeft = chat.CreateFunction("Left wrist", cfg.ChatRightWrist ? Color.white : Color.green, () => { cfg.ChatRightWrist = false; cfg.SaveMenuSettings(); MarkChat(cfg); });
                _chatRight = chat.CreateFunction("Right wrist", cfg.ChatRightWrist ? Color.green : Color.white, () => { cfg.ChatRightWrist = true; cfg.SaveMenuSettings(); MarkChat(cfg); });
                chat.CreateInt("Lines shown", Color.white, cfg.ChatLines, 1, 2, 12, v => { cfg.ChatLines = v; cfg.SaveMenuSettings(); });
                chat.CreateFunction("Status", Color.white, () => Notify("YouTube: " + ChatReader.YouTubeStatus + "  |  Twitch: " + ChatReader.TwitchStatus, 4f));
                chat.CreateFunction("Reconnect", Color.white, () => { ChatReader.Restart(cfg.ChatTwitch, cfg.ChatYouTube); Notify("Reconnecting chat", 2f); });
                chat.CreateFunction("How to set it up", info, () => { cfg.EnsureStreamSection(); Notify("In QuestShade.ini under [Stream]: ChatYouTube = your @handle (or the stream link), ChatTwitch = your channel name. Save, it reloads by itself.", 8f); });

                var slow = beta.CreatePage("Slow-mo", Color.white, 8, true);
                for (int i = 0; i < 4; i++) { int lvl = i; _slowBtns[i] = slow.CreateFunction(SlowMo.Names[i], i == 0 ? Color.green : Color.white, () => mod.SetSlowMo(lvl)); }
                slow.CreateBool("Camera zooms in on NPCs / objects", Color.white, cfg.SlowMoZoom, v => { cfg.SlowMoZoom = v; cfg.SaveMenuSettings(); });
                // Effects that fade in as the game slows down and fade back out as it speeds up (0 = off).
                var sfx = slow.CreatePage("Slow-mo effects (fade in + out)", new Color(1f, 0.7f, 0.4f), 8, true);
                sfx.CreateFunction("What's this?", info, () => Notify("These fade in slowly when slow-mo starts and fade out slowly when it ends. 0 = off. Saturation below 0 drains colour, above 0 boosts it.", 6f));
                sfx.CreateFloat("Colour fringe", Color.white, cfg.SlowFxFringe, 0.1f, 0f, 1f, v => { cfg.SlowFxFringe = v; cfg.SaveMenuSettings(); });
                sfx.CreateFloat("Saturation", Color.white, cfg.SlowFxSaturation, 0.1f, -1f, 1f, v => { cfg.SlowFxSaturation = v; cfg.SaveMenuSettings(); });
                sfx.CreateFloat("Vignette (dark edges)", Color.white, cfg.SlowFxVignette, 0.1f, 0f, 1f, v => { cfg.SlowFxVignette = v; cfg.SaveMenuSettings(); });
                sfx.CreateFloat("Film grain", Color.white, cfg.SlowFxGrain, 0.1f, 0f, 1f, v => { cfg.SlowFxGrain = v; cfg.SaveMenuSettings(); });

                // Timeline: everything on one page, top to bottom in the order you use it.
                var tl = beta.CreatePage("Timeline (needs the Timeline mod)", new Color(1f, 0.62f, 0.15f), 8, true);
                tl.CreateFunction("How to use (press me)", info, () => Notify("1. Record your scene with the Timeline mod.  2. Show recorded people.  3. Move the Time slider to a moment and Add a shot.  4. Render: QuestShade films the whole clip with your shots and saves the video.", 10f));
                _tlStatus = tl.CreateFunction("Status", Color.white, () => Notify(mod.TimelineLine, 3f));
                tl.CreateFunction("Show recorded people", new Color(0.45f, 0.9f, 1f), () => mod.ShowTimelinePeople());
                _tlPlay = tl.CreateFunction("Play preview", Color.green, () => mod.TimelinePlayPause());
                _tlTime = tl.CreateFloat("Time (seconds)", Color.white, 0f, 0.5f, 0f, 600f, v => mod.ScrubTo(v));
                tl.CreateFunction("Back 5 seconds", Color.white, () => mod.ScrubBy(-5f));
                tl.CreateFunction("Forward 5 seconds", Color.white, () => mod.ScrubBy(5f));
                var add = tl.CreatePage("Add a shot at this time", new Color(1f, 0.62f, 0.15f), 8, true);
                add.CreateFunction("How shots work (press me)", info, () => Notify("A shot starts at the current time and lasts until the next one. Free cam shots in a row glide smoothly between their times.", 7f));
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

                // Camera move recorder: works anywhere, no Timeline mod needed.
                var mv = beta.CreatePage("Camera move recorder", Color.white, 8, true);
                mv.CreateFunction("How to use (press me)", info, () => Notify("Press Record move, move the camera around however you like, press it again to stop. Play move replays it exactly.", 6f));
                _moveRecBtn = mv.CreateFunction("Record move", Color.red, () => mod.MoveRecord());
                mv.CreateFunction("Play move", Color.cyan, () => mod.MovePlay(false));
                mv.CreateFunction("Play move + record video", new Color(1f, 0.45f, 0.45f), () => mod.MovePlay(true));
                mv.CreateFunction("Stop", Color.white, () => mod.TimelineStop());
                mv.CreateFloat("Camera zoom (field of view)", Color.white, mod.LiveFov, 5f, 10f, 150f, v => mod.SetLiveFov(v));

                var cams = beta.CreatePage("New camera styles", Color.white, 8, true);
                _styleBtns[0] = cams.CreateFunction("Helmet cam (shows your helmet)", Color.white, () => { mod.SetCameraMode(CamMode.HelmetView); MarkStyles(CamMode.HelmetView); });
                _styleBtns[1] = cams.CreateFunction("Shoulder bodycam", Color.white, () => { mod.SetCameraMode(CamMode.Shoulder); MarkStyles(CamMode.Shoulder); });
                _styleBtns[2] = cams.CreateFunction("Gun cam (on the gun you hold)", Color.white, () => { mod.SetCameraMode(CamMode.Gun); MarkStyles(CamMode.Gun); });

                beta.CreateBool("Hurt + death effects in headset", new Color(1f, 0.5f, 0.5f), cfg.HeadsetHurt, v => { cfg.HeadsetHurt = v; cfg.SaveMenuSettings(); });
                beta.CreateBool("Glowing Nullbodies", new Color(0.75f, 0.45f, 1f), cfg.NullbodyGlow, v => { cfg.NullbodyGlow = v; cfg.SaveMenuSettings(); });
                beta.CreateBool("Lamp shadows", new Color(1f, 0.85f, 0.5f), cfg.LampShadows, v => { cfg.LampShadows = v; cfg.SaveMenuSettings(); });
            }
            var look = root.CreatePage("Look", Color.white, 8, true);
            look.CreateFunction("These apply on top of every preset", info, () => Notify("Presets set the colours. These are your own extras on top, whatever preset is on.", 4f));
            var bloom = look.CreatePage("Bloom + blur", Color.white, 8, true);
            bloom.CreateBool("On every preset", Color.green, cfg.BloomDofAll, v => { cfg.BloomDofAll = v; mod.ReapplyEffects(); });
            bloom.CreateFloat("Bloom strength", Color.white, cfg.BloomStrength, 0.25f, 0f, 4f, v => { cfg.BloomStrength = v; mod.ReapplyEffects(); });
            bloom.CreateFloat("Blur strength", Color.white, cfg.BlurStrength, 0.25f, 0f, 3f, v => { cfg.BlurStrength = v; mod.ReapplyEffects(); });
            bloom.CreateBool("Bloom in your headset", Color.white, cfg.HeadsetBloom, v => { cfg.HeadsetBloom = v; cfg.SaveMenuSettings(); mod.ReapplyEffects(); });
            bloom.CreateBool("On photos + video", Color.white, cfg.BloomDofCapture, v => { cfg.BloomDofCapture = v; mod.ReapplyEffects(); });
            bloom.CreateBool("On the camera preview", Color.white, cfg.BloomDofPreview, v => { cfg.BloomDofPreview = v; mod.ReapplyEffects(); });
            var eye = look.CreatePage("Eye adaptation", Color.white, 8, true);
            eye.CreateFunction("What's this?", info, () => Notify("Walk into a dark room: it starts dark, then your eyes adjust and it brightens. Walk back out: it's blinding for a moment, then settles.", 5f));
            eye.CreateBool("Eye adaptation", Color.green, cfg.EyeAdapt, v => { cfg.EyeAdapt = v; mod.ReapplyEffects(); });
            eye.CreateFloat("How much", Color.white, cfg.EyeAdaptStrength, 0.1f, 0f, 1.5f, v => { cfg.EyeAdaptStrength = v; mod.ReapplyEffects(); });
            eye.CreateFloat("How fast", Color.white, cfg.EyeAdaptSpeed, 0.25f, 0.25f, 3f, v => cfg.EyeAdaptSpeed = v);
            var dark = look.CreatePage("Dark maps", Color.white, 8, true);
            dark.CreateFunction("What's this?", info, () => Notify("On very dark maps, lifts the shadows a bit so you can still see.", 4f));
            dark.CreateFloat("Lift shadows", Color.white, cfg.DarkMaps, 0.1f, 0f, 1f, v => { cfg.DarkMaps = v; cfg.SaveMenuSettings(); mod.ReapplyEffects(); });

            var lit = root.CreatePage("Lighting", new Color(1f, 0.85f, 0.5f), 8, true);
            var shadow = lit.CreatePage("Body shadow", Color.white, 8, true);
            shadow.CreateBool("Body shadow", Color.white, cfg.Shadows, v => { cfg.Shadows = v; cfg.SaveMenuSettings(); if (v) Shadows.Retry(); });
            shadow.CreateFloat("Shadow darkness", Color.white, cfg.ShadowDarkness, 0.05f, 0.1f, 1f, v => { cfg.ShadowDarkness = v; cfg.SaveMenuSettings(); });
            var torch = lit.CreatePage("Flashlights", Color.white, 8, true);
            torch.CreateBool("Flashlight beams (light rays)", Color.white, cfg.FlashlightBeams, v => { cfg.FlashlightBeams = v; cfg.SaveMenuSettings(); });
            torch.CreateBool("Real lights (light up what they hit)", Color.white, cfg.RealLights, v => { cfg.RealLights = v; cfg.SaveMenuSettings(); Lighting.Reapply(); });
            torch.CreateFloat("Flashlight boost", Color.white, cfg.FlashlightBoost, 0.25f, 0f, 2f, v => { cfg.FlashlightBoost = v; cfg.SaveMenuSettings(); });
            var surf = lit.CreatePage("Surfaces", Color.white, 8, true);
            surf.CreateFunction("What's this?", info, () => Notify("Takes the plastic-looking shine off surfaces.", 4f));
            surf.CreateFloat("Less shine", Color.white, cfg.LessShine, 0.1f, 0f, 1f, v => { cfg.LessShine = v; cfg.SaveMenuSettings(); Lighting.Reapply(); });
            var mb = lit.CreatePage("Motion blur", Color.white, 8, true);
            mb.CreateFunction("Camera only", info, () => Notify("Only the camera sees this - preview, photos and video. Your headset view is never blurred.", 5f));
            mb.CreateBool("Motion blur", Color.white, cfg.MotionBlur, v => { cfg.MotionBlur = v; cfg.SaveMenuSettings(); mod.ReapplyEffects(); });
            mb.CreateFloat("Blur strength", Color.white, cfg.MotionBlurStrength, 0.05f, 0f, 1f, v => { cfg.MotionBlurStrength = v; cfg.SaveMenuSettings(); });

            var extra = root.CreatePage("More", Color.gray, 8, true);
            extra.CreateFunction("Join the QuestShade Discord", new Color(0.35f, 0.4f, 0.95f), () => mod.OpenDiscord());
            extra.CreateFunction("Save settings to ini", Color.yellow, () => { cfg.SaveMenuSettings(); Notify("Settings saved to QuestShade.ini"); });
            RefreshPresets(cfg);
            _root = root;
            MenuSkin.Install(root, cfg);
        }

        private static Page _root;
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void SpawnCrate(string barcode, Vector3 pos, Quaternion rot, Action<GameObject> done)
            => BoneLib.HelperMethods.SpawnCrate(barcode, pos, rot, Vector3.one, false, done);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<Collider> PlayerColliders()
        {
            var rm = BoneLib.Player.RigManager;
            return rm != null ? rm.GetComponentsInChildren<Collider>(true) : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Transform AvatarRoot() { var av = BoneLib.Player.Avatar; return av != null ? av.transform : null; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int PlayerLayerMask()
        {
            int m = 0;
            var cols = PlayerColliders();
            if (cols != null) foreach (var c in cols) if (c != null) m |= 1 << c.gameObject.layer;
            return m;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Transform PlayerRoot() { var rm = BoneLib.Player.RigManager; return rm != null ? rm.transform : null; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int IsHeld(GameObject root)
        {
            if (root == null) return 0;
            var hands = new[] { BoneLib.Player.LeftHand, BoneLib.Player.RightHand };
            for (int i = 0; i < 2; i++)
            {
                try
                {
                    var go = hands[i] != null ? hands[i].m_CurrentAttachedGO : null;
                    if (go != null && (go == root || go.transform.IsChildOf(root.transform))) return i + 1;
                }
                catch { }
            }
            return 0;
        }

        // Controls debug: the stick as BONELAB itself sees it (vs. the raw controller), to tell "input ignored" from "body stuck".
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Vector2 GameStick(int hand)
        {
            var c = hand == 1 ? BoneLib.Player.LeftController : BoneLib.Player.RightController;
            return c != null ? c.GetThumbStickAxis() : new Vector2(float.NaN, float.NaN);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool GameStickTouch(int hand)
        {
            var c = hand == 1 ? BoneLib.Player.LeftController : BoneLib.Player.RightController;
            return c != null && c.GetThumbStickTouch();
        }

        // Controls debug: what a hand holds and how it's attached.
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static string HandState(int hand)
        {
            var h = hand == 1 ? BoneLib.Player.LeftHand : BoneLib.Player.RightHand;
            if (h == null) return "no hand";
            var go = h.m_CurrentAttachedGO;
            string held = go != null ? go.name : "nothing";
            GameObject obj = null; try { obj = HeldObject(hand); } catch { }
            return $"{held}{(obj != null && obj.name != held ? " (object " + obj.name + ")" : "")}";
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool Attach(int hand, GameObject root)
        {
            var h = hand == 1 ? BoneLib.Player.LeftHand : BoneLib.Player.RightHand;
            if (h == null || root == null || h.m_CurrentAttachedGO != null) { ControlsDebug.Event($"attach to {(hand == 1 ? "left" : "right")} hand skipped (hand busy: {(h != null && h.m_CurrentAttachedGO != null ? h.m_CurrentAttachedGO.name : "-")})"); return false; }
            var grip = root.GetComponentInChildren<Il2CppSLZ.Marrow.Grip>();
            ControlsDebug.Event($"QuestShade attached {root.name} to the {(hand == 1 ? "left" : "right")} hand (grip {(grip != null ? grip.name : "none")})");
            h.AttachObject(grip != null ? grip.gameObject : root);
            return true;
        }

        private static FunctionElement _chatLeft, _chatRight;
        private static void MarkChat(Config cfg)
        {
            try { if (_chatLeft != null) _chatLeft.ElementColor = cfg.ChatRightWrist ? Color.white : Color.green; if (_chatRight != null) _chatRight.ElementColor = cfg.ChatRightWrist ? Color.green : Color.white; } catch { }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Transform HandTransform(int hand)
        {
            var h = hand == 1 ? BoneLib.Player.LeftHand : BoneLib.Player.RightHand;
            return h != null ? h.transform : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool HandBusy(int hand)
        {
            var h = hand == 1 ? BoneLib.Player.LeftHand : BoneLib.Player.RightHand;
            return h != null && h.m_CurrentAttachedGO != null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool PlayerHurt(out float health01, out bool dying, out GameObject overlay)
        {
            health01 = 1f; dying = false; overlay = null;
            var rm = BoneLib.Player.RigManager;
            var h = rm != null ? rm.health : null;
            if (h == null) return false;
            health01 = h.max_Health > 0f ? Mathf.Clamp01(h.curr_Health / h.max_Health) : 1f;
            dying = h.deathIsImminent || !h.alive;
            var ph = h.TryCast<Il2CppSLZ.Marrow.Player_Health>();
            if (ph != null) { if (ph.Vignetter != null) overlay = ph.Vignetter; else if (ph.vigRend != null) overlay = ph.vigRend.gameObject; }
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static GameObject HeldObject(int hand)
        {
            var h = hand == 1 ? BoneLib.Player.LeftHand : BoneLib.Player.RightHand;
            return h != null ? h.m_CurrentAttachedGO : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Transform ItemRoot(GameObject go)
        {
            var e = go != null ? go.GetComponentInParent<Il2CppSLZ.Marrow.Interaction.MarrowEntity>() : null;
            return e != null ? e.transform : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Transform Chest()
        {
            var rig = BoneLib.Player.PhysicsRig;
            return rig != null ? rig.m_chest : null;
        }

        // The rig a body part belongs to, yours or another player's: its chest and its avatar.
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool RigOf(Rigidbody rb, out Transform chest, out Transform avatar)
        {
            chest = avatar = null;
            var rm = rb.GetComponentInParent<Il2CppSLZ.Marrow.RigManager>();
            if (rm == null || rm.avatar == null) return false;
            avatar = rm.avatar.transform;
            chest = rm.physicsRig != null ? rm.physicsRig.m_chest : null;
            return true;
        }

        // Muzzle of the gun you're holding (right hand first).
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Transform GunMuzzle()
        {
            for (int h = 2; h >= 1; h--)
            {
                var go = HeldObject(h);
                if (go == null) continue;
                var gun = go.GetComponentInParent<Il2CppSLZ.Marrow.Gun>();
                if (gun == null) { var root = ItemRoot(go); if (root != null) gun = root.GetComponentInChildren<Il2CppSLZ.Marrow.Gun>(); }
                if (gun != null && gun.firePointTransform != null) return gun.firePointTransform;
            }
            return null;
        }

        // Your live avatar's humanoid head bone (used to learn which way that avatar's head bone faces).
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Transform LiveAvatarHead()
        {
            var av = BoneLib.Player.Avatar;
            var an = av != null ? av.animator : null;
            return an != null ? an.GetBoneTransform(HumanBodyBones.Head) : null;
        }

        // The physics body's head / chest: these go limp with the body when you ragdoll (Ragdoll mod or dying),
        // unlike the headset, which stays where your real head is.
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Transform BodyBone(bool head)
        {
            var rig = BoneLib.Player.PhysicsRig;
            if (rig == null) return null;
            return head ? rig.m_head : rig.m_chest;
        }

        private static readonly System.Collections.Generic.List<(Renderer r, bool was)> _hidden = new System.Collections.Generic.List<(Renderer, bool)>();

        private static int _avId;
        private static readonly System.Collections.Generic.List<Renderer> _headAttached = new System.Collections.Generic.List<Renderer>();
        private static readonly System.Collections.Generic.List<Renderer> _smallSkinned = new System.Collections.Generic.List<Renderer>();
        private static float _avScanAt;
        private static int _headLogFor;
        private static readonly System.Collections.Generic.List<Renderer> _allRenderers = new System.Collections.Generic.List<Renderer>();

        private static void ScanAvatar(Il2CppSLZ.VRMK.Avatar av)
        {
            _avId = av.GetInstanceID(); _avScanAt = Time.unscaledTime + 30f;
            _headAttached.Clear(); _smallSkinned.Clear(); _allRenderers.Clear();
            foreach (var r in av.GetComponentsInChildren<Renderer>(true)) if (r != null) _allRenderers.Add(r);
            var neck = av.neck2;
            if (neck != null) foreach (var r in neck.GetComponentsInChildren<Renderer>(true)) if (r != null) _headAttached.Add(r);
            foreach (var arr in new[] { av.headMeshes, av.hairMeshes }) if (arr != null) foreach (var m in arr) if (m != null && !_headAttached.Contains(m)) _headAttached.Add(m);
            foreach (var r in av.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (r != null && !_headAttached.Contains(r)) _smallSkinned.Add(r);
        }

        private static readonly System.Collections.Generic.List<Il2CppSLZ.VRMK.Avatar> _actors = new System.Collections.Generic.List<Il2CppSLZ.VRMK.Avatar>();
        private static float _actorsAt;
        private static Il2CppSLZ.VRMK.Avatar _actor;

        public static Transform Hmd;
        private static readonly System.Collections.Generic.Dictionary<int, Transform> _headBones = new System.Collections.Generic.Dictionary<int, Transform>();

        private static Transform HeadBone(Il2CppSLZ.VRMK.Avatar av)
        {
            int id = av.GetInstanceID();
            if (_headBones.TryGetValue(id, out var t) && t != null) return t;
            t = null;
            if (av.neck2 != null)
                foreach (var c in av.neck2.GetComponentsInChildren<Transform>(true))
                    if (c != av.neck2 && c.name.IndexOf("head", StringComparison.OrdinalIgnoreCase) >= 0 && c.name.IndexOf("top", StringComparison.OrdinalIgnoreCase) < 0) { t = c; break; }
            t ??= av.neck2;
            _headBones[id] = t;
            return t;
        }

        private static bool SameAvatar(Il2CppSLZ.VRMK.Avatar a, Il2CppSLZ.VRMK.Avatar b)
        {
            string n(string s) => s.Replace("(Clone)", "").Trim();
            return n(a.name) == n(b.name);
        }

        public static void RefreshActorsSoon() => _actorsAt = 0f;

        public static bool ActorHeadTop(out Vector3 pos)
        {
            pos = default;
            if (_actor == null || _actor.neck2 == null) return false;
            pos = _actor.neck2.position + Vector3.up * 0.38f;
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int ActorCount() { RefreshActors(); return _actors.Count; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool ActorMarker(int index, out Vector3 top, out int which, out int count)
        {
            top = default; which = 0;
            RefreshActors();
            count = _actors.Count;
            if (count == 0) return false;
            which = ((index % count) + count) % count;
            var av = _actors[which];
            if (av == null || av.neck2 == null) return false;
            _actor = av;
            top = av.neck2.position + Vector3.up * 0.42f;
            return true;
        }

        private static void RefreshActors()
        {
            if (Time.unscaledTime < _actorsAt) return;
            _actorsAt = Time.unscaledTime + (_actors.Count == 0 ? 0.5f : 2f);
            _actors.Clear();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool ActorPose(int index, out Vector3 pos, out Quaternion rot)
        {
            pos = default; rot = Quaternion.identity; _actor = null;
            RefreshActors();
            if (_actors.Count == 0) return false;
            var av = _actors[((index % _actors.Count) + _actors.Count) % _actors.Count];
            if (av == null || av.neck2 == null) return false;
            _actor = av;
            pos = av.neck2.position + Vector3.up * 0.1f;
            Vector3 fwd = av.transform.forward;
            if (av.scapulaLf != null && av.scapulaRt != null)
            {
                var right = av.scapulaRt.position - av.scapulaLf.position;
                var f = Vector3.Cross(right, Vector3.up);
                if (f.sqrMagnitude > 1e-6f) fwd = f;
            }
            fwd = Vector3.ProjectOnPlane(fwd, Vector3.up);
            if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.forward;
            rot = Quaternion.LookRotation(fwd.normalized, Vector3.up);
            try
            {
                var mine = BoneLib.Player.Avatar;
                if (Hmd != null && mine != null && SameAvatar(mine, av))
                {
                    var myHead = HeadBone(mine); var theirHead = HeadBone(av);
                    if (myHead != null && theirHead != null)
                    {
                        var inv = Quaternion.Inverse(myHead.rotation);
                        var offPos = inv * (Hmd.position - myHead.position);
                        var offRot = inv * Hmd.rotation;
                        pos = theirHead.position + theirHead.rotation * offPos;
                        rot = theirHead.rotation * offRot;
                    }
                }
            }
            catch { }
            return true;
        }
        private static readonly System.Collections.Generic.List<(GameObject go, int layer)> _layered = new System.Collections.Generic.List<(GameObject, int)>();
        private static readonly System.Collections.Generic.HashSet<IntPtr> _headKnown = new System.Collections.Generic.HashSet<IntPtr>();
        private static int _headKnownFor;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void HeadToLayer(bool actor, int layer)
        {
            RestoreHeadLayer();
            var av = actor ? _actor : BoneLib.Player.Avatar;
            if (av == null) return;
            if (av.GetInstanceID() != _avId || Time.unscaledTime > _avScanAt) ScanAvatar(av);
            void Move(Renderer r) { if (r == null) return; if (!_lensHidden.Contains(r)) _lensHidden.Add(r); var go = r.gameObject; if (go.layer == layer) return; _layered.Add((go, go.layer)); go.layer = layer; }
            foreach (var r in _headAttached) Move(r);
            var neck = av.neck2;
            if (neck == null) return;
            Vector3 hc = neck.position + neck.up * 0.1f;
            Vector3 wl = av.wristLf != null ? av.wristLf.position : new Vector3(1e6f, 0, 0), wr = av.wristRt != null ? av.wristRt.position : new Vector3(1e6f, 0, 0);
            foreach (var r in _smallSkinned)
            {
                if (r == null) continue;
                var b = r.bounds;
                if (Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)) > 0.5f) continue;
                if ((b.center - hc).sqrMagnitude > 0.22f * 0.22f) continue;
                if ((b.center - wl).sqrMagnitude < 0.18f * 0.18f || (b.center - wr).sqrMagnitude < 0.18f * 0.18f) continue;
                Move(r);
            }
            int avKey = av.GetInstanceID();
            if (_headKnownFor != avKey) { _headKnownFor = avKey; _headKnown.Clear(); }
            Vector3 np = neck.position, up = Vector3.up;
            var headBone = HeadBone(av);
            if (headBone != null) { var toHead = headBone.position - np; if (toHead.sqrMagnitude > 1e-4f) up = toHead.normalized; }
            bool log = !actor && _headLogFor != _avId;
            if (log) _headLogFor = _avId;
            var sb = log ? new System.Text.StringBuilder() : null;
            foreach (var r in _allRenderers)
            {
                if (r == null) continue;
                if (_headKnown.Contains(r.Pointer)) { Move(r); continue; }
                var b = r.bounds;
                float size = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
                float along = Vector3.Dot(b.center - np, up);
                bool near = (b.center - hc).sqrMagnitude < 0.6f * 0.6f;
                bool hands = (b.center - wl).sqrMagnitude < 0.15f * 0.15f || (b.center - wr).sqrMagnitude < 0.15f * 0.15f;
                bool above = along > -0.06f && size < 0.9f;
                bool toNeck = along + size * 0.5f > -0.04f && size < 0.7f;
                above |= toNeck;
                // Never hide a mesh that hangs well below the neck: that's the body. On small or single-mesh avatars the whole body
                // looked "near the head" and vanished from chest / head-cam recordings.
                bool body = along - size * 0.5f < -0.35f;
                above &= !body;
                if (above && near && !hands) { _headKnown.Add(r.Pointer); Move(r); if (sb != null) sb.Append($" +{r.name}"); }
                else if (sb != null && along + size * 0.5f > -0.06f && near)
                    sb.Append($" -{r.name}(centre {along:+0.00;-0.00} m along the neck, size {size:0.00} m)");
            }
            if (sb != null) Mod.Log.Msg($"Chest cam: hiding from the lens on '{av.name}':{sb} (+ hidden, - left visible)");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void RestoreHeadLayer()
        {
            foreach (var (go, layer) in _layered) if (go != null) go.layer = layer;
            _layered.Clear();
            LensHide(false);
            _lensHidden.Clear();
        }

        private static readonly System.Collections.Generic.List<Renderer> _lensHidden = new System.Collections.Generic.List<Renderer>();
        private static bool _lensOff;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void LensHide(bool off)
        {
            if (off == _lensOff) return;
            _lensOff = off;
            foreach (var r in _lensHidden) { try { if (r != null) r.forceRenderingOff = off; } catch { } }
        }

        private static readonly System.Collections.Generic.List<(GameObject go, int layer)> _bodyLayered = new System.Collections.Generic.List<(GameObject, int)>();

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void OwnBodyToLayer(bool on, int layer)
        {
            foreach (var (go, l) in _bodyLayered) if (go != null) go.layer = l;
            _bodyLayered.Clear();
            if (!on) return;
            var rm = BoneLib.Player.RigManager;
            if (rm == null) return;
            foreach (var r in rm.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                var go = r.gameObject;
                if (go.layer == layer) continue;
                _bodyLayered.Add((go, go.layer));
                go.layer = layer;
            }
        }

        private static Material _outlineMat;
        private static Il2CppSLZ.VRMK.Avatar _outlined;
        private static readonly System.Collections.Generic.List<GameObject> _shells = new System.Collections.Generic.List<GameObject>();
        private static bool _outlineBroken, _outlineStereo;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void OutlineSelected(bool on)
        {
            if (_outlineBroken) return;
            var want = on ? _actor : null;
            if (want != null && want == _outlined && _shells.Count > 0 && _shells[0] != null)
            {
                bool stereo = ShaderPack.HeadsetActive;
                if (stereo != _outlineStereo) { _outlineStereo = stereo; ShaderPack.SetStereo(_outlineMat, stereo); }
                return;
            }
            foreach (var s in _shells) if (s != null) UnityEngine.Object.Destroy(s);
            _shells.Clear();
            _outlined = null;
            if (want == null || ShaderPack.Outline == null) return;
            try
            {
                if (_outlineMat == null)
                {
                    _outlineMat = new Material(ShaderPack.Outline) { name = "QuestShade_Outline", hideFlags = HideFlags.HideAndDontSave };
                    _outlineMat.SetColor("_Color", new Color(1f, 0.06f, 0.04f, 1f));
                    _outlineMat.SetFloat("_Width", 0.007f);
                }
                _outlineStereo = ShaderPack.HeadsetActive;
                ShaderPack.SetStereo(_outlineMat, _outlineStereo);
                foreach (var src in want.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                {
                    if (src == null || src.sharedMesh == null || !src.enabled) continue;
                    var go = new GameObject("QuestShade_Outline") { layer = 5 };
                    go.transform.SetParent(src.transform, false);
                    var r = go.AddComponent<SkinnedMeshRenderer>();
                    r.sharedMesh = src.sharedMesh;
                    r.rootBone = src.rootBone;
                    r.bones = src.bones;
                    int n = Mathf.Max(1, src.sharedMesh.subMeshCount);
                    var mats = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Material>(n);
                    for (int i = 0; i < n; i++) mats[i] = _outlineMat;
                    r.sharedMaterials = mats;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    r.receiveShadows = false;
                    r.updateWhenOffscreen = true;
                    _shells.Add(go);
                }
                _outlined = want;
            }
            catch (Exception e) { _outlineBroken = true; Mod.Log.Warning("Replay outline unavailable: " + e.Message); }
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void HideHead() => HideHeadOf(false);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void HideHeadOf(bool actor)
        {
            _hidden.Clear();
            var av = actor ? _actor : BoneLib.Player.Avatar;
            if (av == null) return;
            if (av.GetInstanceID() != _avId || Time.unscaledTime > _avScanAt) ScanAvatar(av);
            void Hide(Renderer r) { if (r == null || !r.enabled) return; _hidden.Add((r, true)); r.enabled = false; }
            foreach (var r in _headAttached) Hide(r);
            var neck = av.neck2;
            if (neck == null) return;
            Vector3 hc = neck.position + neck.up * 0.1f;
            Vector3 wl = av.wristLf != null ? av.wristLf.position : new Vector3(1e6f, 0, 0), wr = av.wristRt != null ? av.wristRt.position : new Vector3(1e6f, 0, 0);
            foreach (var r in _smallSkinned)
            {
                if (r == null || !r.enabled) continue;
                var b = r.bounds;
                if (Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)) > 0.5f) continue;
                if ((b.center - hc).sqrMagnitude > 0.22f * 0.22f) continue;
                if ((b.center - wl).sqrMagnitude < 0.18f * 0.18f || (b.center - wr).sqrMagnitude < 0.18f * 0.18f) continue;
                Hide(r);
            }
        }
        private static readonly System.Collections.Generic.List<Canvas> _uiCanvases = new System.Collections.Generic.List<Canvas>();
        private static readonly System.Collections.Generic.List<Renderer> _uiRenderers = new System.Collections.Generic.List<Renderer>();
        private static readonly System.Collections.Generic.List<Behaviour> _uiOff = new System.Collections.Generic.List<Behaviour>();
        private static readonly System.Collections.Generic.List<Renderer> _uiROff = new System.Collections.Generic.List<Renderer>();
        private static float _uiScanAt; private static int _uiRigId;

        private static int _uiMask; private static float _uiMaskAt;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int UiLayerMask()
        {
            if (Time.unscaledTime < _uiMaskAt) return _uiMask;
            _uiMaskAt = Time.unscaledTime + 3f;
            int mask = 0;
            Component rig = BoneLib.Player.UIRig;
            if (rig != null)
                foreach (var t in rig.GetComponentsInChildren<Transform>(true))
                {
                    if (t == null) continue;
                    int l = t.gameObject.layer; if (l == 0) continue;
                    string n = LayerMask.LayerToName(l) ?? "";
                    if (l == 5 || n.IndexOf("UI", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Menu", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Overlay", StringComparison.OrdinalIgnoreCase) >= 0)
                        mask |= 1 << l;
                }
            mask |= 1 << UiLayer;
            _uiMask = mask;
            return mask;
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void HideUi()
        {
            _uiOff.Clear(); _uiROff.Clear();
            Component rig = BoneLib.Player.UIRig;
            if (rig == null) return;
            if (rig.GetInstanceID() != _uiRigId || Time.unscaledTime > _uiScanAt)
            {
                _uiRigId = rig.GetInstanceID(); _uiScanAt = Time.unscaledTime + 1f;
                _uiCanvases.Clear(); _uiRenderers.Clear();
                foreach (var cv in rig.GetComponentsInChildren<Canvas>(false)) if (cv != null) _uiCanvases.Add(cv);
                foreach (var r in rig.GetComponentsInChildren<Renderer>(false)) if (r != null) _uiRenderers.Add(r);
            }
            foreach (var cv in _uiCanvases) if (cv != null && cv.enabled) { cv.enabled = false; _uiOff.Add(cv); }
            foreach (var r in _uiRenderers) if (r != null && r.enabled) { r.enabled = false; _uiROff.Add(r); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void RestoreUi()
        {
            foreach (var b in _uiOff) if (b != null) b.enabled = true;
            foreach (var r in _uiROff) if (r != null) r.enabled = true;
            _uiOff.Clear(); _uiROff.Clear();
        }

        private static readonly System.Collections.Generic.List<(Canvas c, GameObject go, Transform t, string name)> _menuCanvases = new System.Collections.Generic.List<(Canvas, GameObject, Transform, string)>();
        private static float _menuCheckAt; private static bool _menuOpen;
        private static float _menuScanAt; private static int _menuRigId;
        public static string LastMenu;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool MenuInView(Transform head)
        {
            if (head == null) return false;
            if (Time.unscaledTime < _menuCheckAt) return _menuOpen;
            _menuCheckAt = Time.unscaledTime + 0.1f;
            _menuOpen = MenuInViewNow(head);
            return _menuOpen;
        }

        private static bool MenuInViewNow(Transform head)
        {
            Component rig = BoneLib.Player.UIRig;
            if (rig == null) return false;
            int id = rig.GetInstanceID();
            bool newRig = id != _menuRigId;
            if (newRig || (_menuScanAt > 0f && Time.unscaledTime > _menuScanAt))
            {
                _menuScanAt = newRig ? Time.unscaledTime + 5f : -1f;
                _menuRigId = id;
                _menuCanvases.Clear();
                foreach (var cv in rig.GetComponentsInChildren<Canvas>(true))
                    if (cv != null && cv.isRootCanvas && cv.renderMode == RenderMode.WorldSpace) _menuCanvases.Add((cv, cv.gameObject, cv.transform, cv.name));
            }
            var hp = head.position; var hf = head.forward;
            foreach (var (cv, go, tr, name) in _menuCanvases)
            {
                if (cv == null || go == null || !go.activeInHierarchy || !cv.enabled) continue;
                var to = tr.position - hp;
                float d = to.magnitude;
                if (d > 1.5f || d < 0.05f) continue;
                if (Vector3.Dot(hf, to / d) > 0.55f) { LastMenu = name; return true; }
            }
            return false;
        }

        private const int UiLayer = 5;
        private static float _menuLayerAt;
        private static int _menuLayerRig, _menuLayerPasses;
        private static float _menuLayerPoll;
        private static bool _menuLayerLogged;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void KeepMenusOffCamera()
        {
            if (Time.unscaledTime < _menuLayerPoll) return;
            _menuLayerPoll = Time.unscaledTime + 1f;
            var rig = BoneLib.Player.UIRig;
            int id = rig != null ? rig.GetInstanceID() : 0;
            if (id != _menuLayerRig) { _menuLayerRig = id; _menuLayerPasses = 0; _menuLayerAt = 0f; }
            if (_menuLayerPasses >= 3 || Time.unscaledTime < _menuLayerAt) return;
            _menuLayerAt = Time.unscaledTime + (_menuLayerPasses == 0 ? 5f : 15f);
            _menuLayerPasses++;
            int moved = 0;
            if (rig != null && rig.popUpMenu != null && rig.popUpMenu.preferencesPanelView != null)
                moved += ToUiLayer(rig.popUpMenu.preferencesPanelView.transform);
            var tut = Il2CppSLZ.Bonelab.TutorialRig.Instance;
            if (tut != null && tut.headTitles != null) moved += ToUiLayer(tut.headTitles.transform);
            if (moved > 0 && !_menuLayerLogged) { _menuLayerLogged = true; Mod.Log.Msg($"Menus: moved {moved} BoneMenu / notification parts onto the UI layer (the camera never films them now)"); }
        }

        private static int ToUiLayer(Transform root)
        {
            int n = 0;
            foreach (var c in root.GetComponentsInChildren<Canvas>(true))
                if (c != null && c.gameObject.layer == 0) { c.gameObject.layer = UiLayer; n++; }
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                if (r != null && r.gameObject.layer == 0) { r.gameObject.layer = UiLayer; n++; }
            return n;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void DumpUi()
        {
            Notify("QuestShade UI test", 5f);
            foreach (var cv in UnityEngine.Object.FindObjectsOfType<Canvas>(true))
            {
                if (cv == null || !cv.isRootCanvas) continue;
                var t = cv.transform; string path = t.name; var p = t.parent; int d = 0;
                while (p != null && d++ < 6) { path = p.name + "/" + path; p = p.parent; }
                Mod.Log.Msg($"[UI] canvas \"{path}\" layer={cv.gameObject.layer}({LayerMask.LayerToName(cv.gameObject.layer)}) mode={cv.renderMode} active={cv.gameObject.activeInHierarchy} enabled={cv.enabled}");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void DumpAvatar()
        {
            var av = BoneLib.Player.Avatar;
            if (av == null) { Mod.Log.Msg("[Avatar] none"); return; }
            Mod.Log.Msg($"[Avatar] {av.name} type {av.GetIl2CppType().FullName}");
            foreach (var p in av.GetType().GetProperties())
            {
                try
                {
                    var t = p.PropertyType.ToString();
                    if (!t.Contains("Renderer") && !t.Contains("Transform") && !t.Contains("Mesh")) continue;
                    Mod.Log.Msg($"[Avatar]   prop {p.Name} : {t}");
                }
                catch { }
            }
            Transform head = null;
            foreach (var tr in av.GetComponentsInChildren<Transform>(true)) if (tr.name.IndexOf("head", StringComparison.OrdinalIgnoreCase) >= 0 && tr.name.IndexOf("top", StringComparison.OrdinalIgnoreCase) < 0) { head = tr; break; }
            Mod.Log.Msg($"[Avatar] head bone {(head != null ? head.name + " " + head.position : "none")}");
            var inHead = new System.Collections.Generic.HashSet<int>();
            foreach (var arr in new[] { av.headMeshes, av.hairMeshes }) if (arr != null) foreach (var m in arr) if (m != null) inHead.Add(m.GetInstanceID());
            foreach (var r in av.GetComponentsInChildren<Renderer>(true))
            {
                var smr = r.TryCast<SkinnedMeshRenderer>();
                string bs = "";
                if (smr != null && smr.sharedMesh != null) { var mm = smr.sharedMesh; for (int i = 0; i < Math.Min(mm.blendShapeCount, 6); i++) bs += mm.GetBlendShapeName(i) + " "; }
                float dh = head != null ? Vector3.Distance(r.bounds.center, head.position) : -1;
                Mod.Log.Msg($"[Avatar]   {r.GetIl2CppType().Name} \"{r.name}\" on={r.enabled} head/hair={inHead.Contains(r.GetInstanceID())} root={(smr != null && smr.rootBone != null ? smr.rootBone.name : "-")} size={r.bounds.size} distToHead={dh:0.00} bones={(smr != null ? smr.bones.Length : 0)} shapes=[{bs}]");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void RestoreHead()
        {
            foreach (var (r, was) in _hidden) if (r != null) r.enabled = was;
            _hidden.Clear();
        }

        private static Page _importPage;
        private static readonly System.Collections.Generic.HashSet<string> _asked = new System.Collections.Generic.HashSet<string>();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RefreshImports(Config cfg)
        {
            if (_importPage == null) return;
            _importPage.RemoveAll();
            var pending = ReShadeImport.PendingHeavy(cfg);
            foreach (var p in pending)
            {
                var name = p;
                string shown = name.EndsWith(ReShadeImport.Suffix) ? name.Substring(0, name.Length - ReShadeImport.Suffix.Length) : name;
                var q = _importPage.CreatePage($"[{shown}] Was Too Heavy To Run. Would You Like To Compress It?", Color.yellow, 8, true);
                q.CreateFunction("Yes - compress it (colours only, fastest)", Color.green, () => { ReShadeImport.Answer(name, true); _mod.SelectPreset(name); _mod.ReloadAll(); Notify($"{shown}: compressed to colours only"); });
                q.CreateFunction("No - keep everything that runs", Color.white, () => { ReShadeImport.Answer(name, false); _mod.SelectPreset(name); _mod.ReloadAll(); Notify($"{shown}: kept (heavy parts skipped)"); });
            }
            int n = ReShadeImport.LastCopied.Count; foreach (var p in cfg.Presets) if (p.EndsWith(ReShadeImport.Suffix)) n++;
            _importPage.CreateFunction($"{n} imported - pick them in Presets > Choose preset", Color.white, () => Notify("ReShade presets end in (ReShade); shared QuestShade presets keep their own name. Find them in Presets > Choose preset.", 4f));
            if (ReShadeImport.LastSkipped.Count > 0)
            {
                var sk = string.Join("; ", ReShadeImport.LastSkipped);
                _importPage.CreateFunction($"{ReShadeImport.LastSkipped.Count} of {ReShadeImport.LastFound} files skipped (press for why)", Color.yellow,
                    () => Notify($"Skipped: {sk}", 8f));
            }
            if (ReShadeImport.LastFailed.Count > 0)
            {
                var fl = string.Join(", ", ReShadeImport.LastFailed);
                _importPage.CreateFunction($"{ReShadeImport.LastFailed.Count} failed to import (see log)", Color.red, () => Notify($"Failed: {fl}. Post your MelonLoader Latest.log in #help.", 6f));
            }
            _importPage.CreateFunction("How to add: UserData/QuestShade/ReShade", Color.gray, () => Notify("Copy a ReShade or QuestShade preset (.ini or .txt) into UserData/QuestShade/ReShade, then Reload. No .fx files needed.", 6f));
            _importPage.CreateFunction("Reload", Color.yellow, () => _mod.ReloadAll());
            if (pending.Count > 0 && _asked.Add(pending[0])) Notify($"[{pending[0].Replace(ReShadeImport.Suffix, "")}] Was Too Heavy To Run. Would You Like To Compress It? (Presets > ReShade imports)", 6f);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void RefreshPresets(Config cfg)
        {
            try { RefreshImports(cfg); } catch { }
            try { PresetEditorUi.Refresh(); } catch (Exception e) { Mod.Log.Warning("Preset editor: " + e.Message); }
            if (_presetPage == null || _builtinPage == null) return;
            _presetPage.RemoveAll();
            _builtinPage.RemoveAll();
            foreach (var p in cfg.Presets)
            {
                var name = p;
                var page = Config.IsBuiltIn(name) ? _builtinPage : _presetPage;
                page.CreateFunction(name, name.Equals(cfg.PresetName, StringComparison.OrdinalIgnoreCase) ? Color.green : Color.white,
                    () => _mod.SelectPreset(name));
            }
        }

        // Beta page highlights: the active slow-mo level and camera style are shown in green; the record button says what it does.
        private static readonly FunctionElement[] _slowBtns = new FunctionElement[4], _styleBtns = new FunctionElement[3];
        private static FunctionElement _moveRecBtn;
        // Timeline page: live status, play / render labels and the time slider following the playhead.
        private static FunctionElement _tlStatus, _tlPlay, _tlRender;
        private static FloatElement _tlTime;
        private static string _tlStatusShown, _tlPlayShown, _tlRenderShown; private static float _tlTimeShown = -1f;
        public static bool SettingTimeSlider { get; private set; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void MarkTimeline(string status, bool playing, bool rendering, float t)
        {
            if (_tlStatus != null && status != _tlStatusShown) { _tlStatusShown = status; _tlStatus.ElementName = status; }
            string play = playing && !rendering ? "Pause preview" : "Play preview";
            if (_tlPlay != null && play != _tlPlayShown) { _tlPlayShown = play; _tlPlay.ElementName = play; _tlPlay.ElementColor = playing && !rendering ? Color.yellow : Color.green; }
            string render = rendering ? "Stop rendering" : "RENDER the clip (saves a video)";
            if (_tlRender != null && render != _tlRenderShown) { _tlRenderShown = render; _tlRender.ElementName = render; _tlRender.ElementColor = rendering ? Color.yellow : Color.red; }
            float rounded = Mathf.Round(t * 2f) / 2f; // the slider moves in half seconds
            if (_tlTime != null && Mathf.Abs(rounded - _tlTimeShown) > 0.01f)
            {
                _tlTimeShown = rounded;
                SettingTimeSlider = true;
                try { _tlTime.Value = rounded; } catch { }
                SettingTimeSlider = false;
            }
        }
        private static int _markedSlow = -1; private static CamMode _markedMode = (CamMode)(-1); private static string _markedRec;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void MarkBeta(int slowLevel, CamMode mode, bool recordingMove, float seconds)
        {
            if (slowLevel != _markedSlow)
            {
                _markedSlow = slowLevel;
                for (int i = 0; i < _slowBtns.Length; i++) if (_slowBtns[i] != null) _slowBtns[i].ElementColor = i == slowLevel ? Color.green : Color.white;
            }
            if (mode != _markedMode) MarkStyles(mode);
            if (_moveRecBtn != null)
            {
                string label = recordingMove ? $"Stop recording ({(int)seconds / 60}:{(int)seconds % 60:00})" : "Record move";
                if (label != _markedRec) { _markedRec = label; _moveRecBtn.ElementName = label; _moveRecBtn.ElementColor = recordingMove ? Color.yellow : Color.red; }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void MarkStyles(CamMode mode)
        {
            _markedMode = mode;
            if (_styleBtns[0] != null) _styleBtns[0].ElementColor = mode == CamMode.HelmetView ? Color.green : Color.white;
            if (_styleBtns[1] != null) _styleBtns[1].ElementColor = mode == CamMode.Shoulder ? Color.green : Color.white;
            if (_styleBtns[2] != null) _styleBtns[2].ElementColor = mode == CamMode.Gun ? Color.green : Color.white;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Notify(string msg, float seconds = 2f)
        {
            Notifier.Send(new Notification
            {
                Title = "QuestShade",
                Message = msg,
                Type = NotificationType.Information,
                PopupLength = seconds,
                ShowTitleOnPopup = true,
            });
        }
    }
}
