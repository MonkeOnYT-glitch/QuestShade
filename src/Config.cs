using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using MelonLoader.Utils;
using UnityEngine;

namespace QuestShade
{
    internal sealed partial class Config
    {
        public static string Root, PresetDir, MainIniPath;

        public bool Enabled = true;
        public string PresetName = "Vivid";
        public bool HotReload = true;
        public float ReloadInterval = 2f;
        public bool AllowUnsupportedOnQuest = false;
        public bool ShowToasts = true;
        public bool AutoUpdate = true, CountMe = true;
        public string GameVersionMode = "auto"; // auto, old or hotfix: which BONELAB build to act for
        public string ShareServer = Sharing.DefaultServer, ShareAuthor = "", ShareClientId = "";
        public bool EmulateQuest;
        public bool BloomDofHeadset = false, BloomDofPreview = true, BloomDofCapture = true, BloomDofAll = true;
        public bool MatchPreview = true;
        public float BloomStrength = 1f, BlurStrength = 1f, GripAngle = 0f;
        public bool HeadsetBloom = false;
        public bool MotionBlur = false;
        // Shadow map (test): world-space shadows on every surface. CpuMatrices / FlipY are test switches for the per-eye math.
        public bool LampLight = true, SoftShadows = false, FlashlightShadows = true, FlashlightWorldShadows = true; public float FlashShadowDarkness = 0.4f, FlashlightLight = 0.35f;
        public bool ShadowMap = true, ShadowMapCpuMatrices = false, ShadowMapFlipY = false, ShadowMapCamera = true, ShadowMapCameraFlipY = false;
        public float ShadowMapRange = 6f, ShadowMapBias = 0.02f, ShadowMapSoftness = 1f;
        public float MotionBlurStrength = 0.5f;
        public bool ControllerShortcuts = true;
        public float DarkMaps = 0.8f;
        public bool LeftHanded;
        public bool HurtEffect = true;
        // Set by QS Extras (ExtrasLink), never from QuestShade.ini. Without Extras they stay off.
        public bool HeadsetHurt;                         // PCVR-style hurt (red pulse) and death (colour drains) in your headset
        public bool SlowMoZoom;                          // cinematic auto zoom on the camera while slow-mo is on
        public bool SlowFx;                              // effects while the game is slowed down: all of them on or off
        public float SlowFxFringe, SlowFxSaturation, SlowFxGrain, SlowFxVignette; // how strong each one is (they fade in and out)
        public float Wet, Clouds, CloudSpeed = 1f;
        public float TimelineSeconds = 3f;               // seconds between camera timeline keyframes
        public bool TimelineFilm = false, TimelineAutoRecord = false; // Timeline mod: follow its camera during playback, and record it
        public bool DirectorPreview; // studio: the camera shows your edit while the scene stands still (not saved)
        public float FlySpeed = 2f; public bool StudioHideMe = true;
#if QS_SHADOW_DEBUG
        public const bool ShadowDebug = true;
#else
        public const bool ShadowDebug = false;
#endif
        public bool RealLights = true, Shadows = true;
        public float ShadowDarkness = 0.55f;
        public StampMode Timestamp = StampMode.PoliceBodycam;
        public float LessShine = 0.6f, Fisheye = 0f;
        public bool Vertical;
        // DLSS 5 for finished videos and photos: on PC right there, on Quest the player's own PC does it. Off unless the player turns it on.
        public bool ReShadeInVideos = true; // PC, the real ReShade
        public bool Dlss = false, DlssAuto = false, DlssLossless = false, DlssKeepFaces = false, DlssDeletePhoto = false; public Dlss5.Look DlssLook = Dlss5.Look.Normal; public int DlssPasses = 2;
        public float DlssStrength = 1f, DlssLight = 1.4f, DlssDetail = 1.5f, DlssSkin = 1f, DlssColours = 0.7f;
        public bool EyeAdapt = true;
        public float EyeAdaptStrength = 0.7f, EyeAdaptSpeed = 1f;

        public Binding ToggleEffects, NextPreset, PrevPreset, ToggleCamera, TakePhoto, CameraMode, HideCamera, Record;
        public bool Haptics = true, Keyboard = true;
        public float HoldTime = 0.6f, DoubleTapTime = 0.35f;

        public int PreviewWidth = 512, PreviewHeight = 288, PreviewFps = 24;
        public int PhotoWidth = 1920, PhotoHeight = 1080, PhotoMsaa = 2;
        public float Fov = 60f, FarClip = 0f, Smoothing = 0.12f, ScreenSize = 0.16f;
        public bool PreviewShadows = false, PhotoShadows = true, CameraPostProcessing = true;
        public Vector3 HandOffset = new Vector3(0f, 0.06f, 0.10f);
        public float HandTilt = 25f;
        public float ThirdPersonDistance = 1.6f, ThirdPersonHeight = 0.35f, ThirdPersonSide = 0.35f;
        public bool FusionEffectsOnly = true;
        public bool PhysicalCamera = false, FreezeOnRelease = true, HandheldModel = true, HoverPreview = false, CameraLabel = true;
        public int PhotoTimer = 0;
        public string BodyBarcode = "c1534c5a-87ce-436d-b00c-ef9547726176";
        public float BodyMountHeight = 0.06f;
        public float ChestFov = 100f, ChestForward = 0.16f, ChestHeight = 0f, ChestSide = 0f, ChestPitch = -5f;
        public string SaveFolder = "auto";
        public CamMode DefaultMode = CamMode.Hand;
        public bool PreviewEnabled = true;
        public int RecordWidth = 1920, RecordHeight = 1080, RecordFps = 60, RecordBitrateKbps = 35000;
        public float RecordSupersample = 1.5f;
        public bool RecordGameAudio = true, RecordMic = true;
        public float GameVolume = 1f, MicVolume = 1f;
        public string MicDevice = ""; // PC: empty = the one Windows uses
        internal bool _audioMigrated, _micMigrated, _blurMigrated, _filmMigrated, _lightMigrated, _fpsMigrated;
        public int AudioBitrateKbps = 128;
        // Livestream: RTMP server + stream key from Twitch / YouTube / Kick.
        public string StreamServer = "rtmp://live.twitch.tv/app", StreamKey = "";
        public int StreamWidth = 1280, StreamHeight = 720, StreamFps = 30, StreamBitrateKbps = 4500; // landscape size; Vertical swaps it (1080x1920 etc.)
        public bool StreamVertical; // 9:16 stream for TikTok Live / YouTube Shorts
        public bool CameraSeesMenu; // camera shows the BoneMenu / BONELAB menus (beta)
        public bool LoadingScreen = true; // logo + map name between levels
        public bool ChatOnWrist = true, ChatRightWrist; public int ChatLines = 6; public string ChatYouTube = "", ChatTwitch = "", ChatTikTok = ""; // wrist chat (beta)
        public bool BetaOverride; // [Beta] Enabled = true shows beta features without the test-builds updater

        // Everything the stream page sent: used right away and written to the ini so it's there next time.
        public string ApplyStream(Dictionary<string, string> set)
        {
            string G(string k) => set.TryGetValue(k, out var v) ? v : "";
            string server = G("server"), key = G("key");
            if (key.Length == 0 || key.IndexOf(' ') >= 0 || !Uri.TryCreate(server, UriKind.Absolute, out var u) || (u.Scheme != "rtmp" && u.Scheme != "rtmps")) return "The server or key didn't look right. Try again.";
            // Kick shows its server without the last part it needs.
            if (u.AbsolutePath.Trim('/').Length == 0 && u.Host.EndsWith(".live-video.net", StringComparison.OrdinalIgnoreCase)) server = server.TrimEnd('/') + "/app";
            EnsureStreamSection();
            StreamServer = server; StreamKey = key; StreamVertical = G("vertical") == "true";
            string q = G("quality"); if (q != "480p" && q != "1080p") q = "720p";
            (StreamWidth, StreamHeight, StreamBitrateKbps) = q switch { "480p" => (848, 480, 2500), "1080p" => (1920, 1080, 6000), _ => (1280, 720, 4500) };
            SetKey("Stream", "Server", server); SetKey("Stream", "Key", key); SetKey("Stream", "Quality", q); SetKey("Stream", "Bitrate", "auto");
            SetKey("Stream", "Vertical", StreamVertical ? "true" : "false");
            // Chat follows the site you stream to.
            ChatYouTube = G("chat.youtube"); ChatTwitch = G("chat.twitch").TrimStart('@');
            int slash = ChatTwitch.LastIndexOf('/'); if (slash >= 0) ChatTwitch = ChatTwitch.Substring(slash + 1);
            SetKey("Stream", "ChatYouTube", ChatYouTube); SetKey("Stream", "ChatTwitch", ChatTwitch);
            ChatTikTok = G("chat.tiktok"); SetKey("Stream", "ChatTikTok", ChatTikTok);
            return null;
        }

        // Writes a [Stream] section people can fill in (only once someone opens the livestream page).
        public void EnsureStreamSection()
        {
            try
            {
                if (File.Exists(MainIniPath) && File.ReadAllText(MainIniPath).IndexOf("[Stream]", StringComparison.OrdinalIgnoreCase) >= 0) return;
                File.AppendAllText(MainIniPath,
                    "\n[Stream]\n" +
                    "; Livestream. Easiest: in the game press Livestream > Patch here. By hand: server + stream key from your streaming site:\n" +
                    ";   Twitch:  rtmp://live.twitch.tv/app            (key: dashboard.twitch.tv > Settings > Stream)\n" +
                    ";   YouTube: rtmp://a.rtmp.youtube.com/live2      (key: YouTube Studio > Go live > Stream)\n" +
                    ";   Kick:    the rtmps:// server from Kick > Settings > Stream\n" +
                    "; Never share your stream key: anyone with it can stream to your channel.\n" +
                    $"Server = {StreamServer}\n" +
                    "Key = \n" +
                    "Quality = 720p   ; 480p, 720p or 1080p\n" +
                    "Vertical = false ; true = 9:16 (e.g. 1080x1920) for TikTok Live / YouTube Shorts\n" +
                    "Fps = 30\n" +
                    "Bitrate = auto   ; kbps, auto = 480p 2500, 720p 4500, 1080p 6000\n");
                _mainTime = Mtime(MainIniPath);
            }
            catch (Exception e) { Mod.Log.Warning("Couldn't add the [Stream] settings: " + e.Message); }
        }

        public Ini Preset { get; private set; }
        public string PresetFile { get; private set; }
        public List<string> Presets { get; } = new List<string>();
        public int PresetIndex { get; private set; }

        private DateTime _mainTime, _presetTime;
        private float _nextCheck;

        public static void InitPaths()
        {
            Root = Path.Combine(MelonEnvironment.UserDataDirectory, "QuestShade");
            PresetDir = Path.Combine(Root, "Presets");
            MainIniPath = Path.Combine(Root, "QuestShade.ini");
            Directory.CreateDirectory(PresetDir);
            try { var oldLuts = Path.Combine(Root, "LUTs"); if (Directory.Exists(oldLuts) && Directory.GetFileSystemEntries(oldLuts).Length == 0) Directory.Delete(oldLuts); } catch { }
            try { var nm = Path.Combine(Root, ".nomedia"); if (!File.Exists(nm)) File.WriteAllText(nm, ""); } catch { }

            ExtractDefaults();
        }

        private static void ExtractDefaults()
        {
            var asm = Assembly.GetExecutingAssembly();
            const string prefix = "QuestShade.Defaults.";
            foreach (var name in asm.GetManifestResourceNames())
            {
                if (!name.StartsWith(prefix)) continue;
                var rel = name.Substring(prefix.Length).Replace('\\', '/');
                var dest = Path.Combine(Root, rel.Replace('/', Path.DirectorySeparatorChar));
                byte[] shipped;
                using (var s = asm.GetManifestResourceStream(name)) { using var ms = new MemoryStream(); s.CopyTo(ms); shipped = ms.ToArray(); }
                if (File.Exists(dest))
                {
                    try
                    {
                        string have = Fingerprint(File.ReadAllBytes(dest));
                        if (OldShipped.Contains(have) && have != Fingerprint(shipped))
                        {
                            File.WriteAllBytes(dest, shipped);
                            Mod.Log.Msg("Updated built-in preset " + Path.GetFileNameWithoutExtension(dest));
                        }
                    }
                    catch { }
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.WriteAllBytes(dest, shipped);
            }
        }

        private static readonly HashSet<string> OldShipped = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "067051ba79d03c32c691b2faf0dd4ccfed1893de7b5c55d9f578c26f6f8b7ed9",
            "0cb46f80045875a8330dbdcef42125ff1d6b4120f85f47b5f13b29b695b82e20",
            "1a44a6ccd5affe81bd556b46ecd95cb45498a8bdefb2e1413461208513cc4c87",
            "cdaf1f72e5926ba692043ba6477d3429548757661efd7d75f652d0f689227220",
            "f6f6ea28d07a0085f6e6de9947c6acb198b600f554dfd0417420a9eb27026d53",
            "3ad01a9582ad0f86997fa3b67c9a764bef7fa943bfd79ec2767ce893de4f8350",
            "2167fad49dcc30218539771edada939ca0e5b468cfa6cd3a6a73815bca2ae284"
        };

        private static string Fingerprint(byte[] b)
        {
            var t = System.Text.Encoding.UTF8.GetString(b).TrimStart((char)0xFEFF).Replace("\r\n", "\n").TrimEnd();
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(t))).ToLowerInvariant();
        }

        public void LoadAll()
        {
            LoadMain();
            if (_pendingClientId) { _pendingClientId = false; SetKey("Sharing", "ClientId", ShareClientId); }
            ScanPresets();
            LoadPreset(PresetName);
        }

        private bool _pendingClientId;

        private void LoadMain()
        {
            var ini = File.Exists(MainIniPath) ? Ini.Parse(File.ReadAllText(MainIniPath)) : Ini.Parse("");
            _mainTime = Mtime(MainIniPath);

            Enabled = ini.Bool("General", "Enabled", true);
            PresetName = ini.Str("General", "Preset", PresetName);
            HotReload = ini.Bool("General", "HotReload", true);
            ReloadInterval = Mathf.Max(0.5f, ini.Float("General", "ReloadInterval", 2f));
            AllowUnsupportedOnQuest = ini.Bool("General", "AllowUnsupportedOnQuest", false);
            ShowToasts = ini.Bool("General", "ShowToasts", true);
            AutoUpdate = ini.Bool("General", "AutoUpdate", true);
            CountMe = ini.Bool("General", "CountMe", true);
            GameVersionMode = ini.Str("General", "GameVersion", "auto") ?? "auto";
            ShareServer = (ini.Str("Sharing", "Server", Sharing.DefaultServer) ?? Sharing.DefaultServer).Trim().TrimEnd('/');
            ShareAuthor = ini.Str("Sharing", "Author", "") ?? "";
            ShareClientId = ini.Str("Sharing", "ClientId", "") ?? "";
            if (ShareClientId.Length < 16) { ShareClientId = Guid.NewGuid().ToString("N"); _pendingClientId = true; }
            ReShadeInVideos = ini.Bool("ReShade", "PhotosAndVideos", true);
            Dlss = ini.Bool("DLSS5", "On", false); DlssAuto = ini.Bool("DLSS5", "SendEverything", false); DlssLossless = ini.Bool("DLSS5", "LosslessFiles", false); // was "Lossless", on for everybody up to 2.0.35: a new name, so everybody gets the small files once
            DlssLook = Enum.TryParse<Dlss5.Look>(ini.Str("DLSS5", "Look", "Normal"), true, out var dl) && Enum.IsDefined(typeof(Dlss5.Look), dl) ? dl : Dlss5.Look.Normal;
            DlssKeepFaces = ini.Bool("DLSS5", "KeepFaceLighting", false); DlssDeletePhoto = ini.Bool("DLSS5", "DeleteNormalPhoto", false); SceneData.On = ini.Bool("DLSS5", "Send3DData", true);
            DlssPasses = Mathf.Clamp(ini.Int("DLSS5", "Passes", 2), 1, 3); var dn = Dlss5.Looks[(int)DlssLook];
            DlssStrength = Mathf.Clamp(ini.Float("DLSS5", "Strength", dn[0]), 0f, 2f); DlssLight = Mathf.Clamp(ini.Float("DLSS5", "Light", dn[1]), 0f, 3f);
            DlssDetail = Mathf.Clamp(ini.Float("DLSS5", "Detail", dn[2]), 0f, 3f); DlssSkin = Mathf.Clamp(ini.Float("DLSS5", "Skin", dn[3]), 0f, 3f); DlssColours = Mathf.Clamp(ini.Float("DLSS5", "Colours", 0.7f), 0f, 1f);
            StreamServer = (ini.Str("Stream", "Server", "rtmp://live.twitch.tv/app") ?? "").Trim();
            StreamKey = (ini.Str("Stream", "Key", "") ?? "").Trim();
            var sq = (ini.Str("Stream", "Quality", "720p") ?? "720p").Trim().ToLowerInvariant();
            int sAuto;
            (StreamWidth, StreamHeight, sAuto) = sq switch { "480p" => (848, 480, 2500), "1080p" => (1920, 1080, 6000), _ => (1280, 720, 4500) };
            StreamFps = Mathf.Clamp((int)ini.Float("Stream", "Fps", 30), 20, 60);
            StreamVertical = ini.Bool("Stream", "Vertical", false);
            CameraSeesMenu = ini.Bool("Camera", "CameraSeesMenu", false);
            ChatOnWrist = ini.Bool("Stream", "ChatOnWrist", true);
            ChatRightWrist = string.Equals((ini.Str("Stream", "ChatWrist", "Left") ?? "").Trim(), "Right", StringComparison.OrdinalIgnoreCase);
            ChatLines = Mathf.Clamp((int)ini.Float("Stream", "ChatLines", 6), 2, 12);
            ChatYouTube = (ini.Str("Stream", "ChatYouTube", "") ?? "").Trim();
            ChatTwitch = (ini.Str("Stream", "ChatTwitch", "") ?? "").Trim();
            ChatTikTok = (ini.Str("Stream", "ChatTikTok", "") ?? "").Trim();
            LoadingScreen = (ini.Str("General", "LoadingScreen", "true") ?? "true").Trim().ToLowerInvariant() != "false";
            var sb = (ini.Str("Stream", "Bitrate", "auto") ?? "auto").Trim();
            StreamBitrateKbps = int.TryParse(sb, out int skb) ? Mathf.Clamp(skb, 800, 8000) : sAuto;
            BetaOverride = ini.Bool("Beta", "Enabled", false);
            BloomDofHeadset = ini.Bool("General", "BloomDofHeadset", false);
            BloomDofPreview = ini.Bool("General", "BloomDofPreview", true);
            BloomDofCapture = ini.Bool("General", "BloomDofPhotosVideo", true);
            MatchPreview = ini.Bool("General", "MatchPreview", true);
            BloomDofAll = ini.Bool("General", "BloomDofEveryPreset", true);
            BloomStrength = Mathf.Clamp(ini.Float("General", "BloomStrength", 1f), 0f, 10f);
            HeadsetBloom = ini.Bool("General", "HeadsetBloomOn", false);
            MotionBlur = ini.Bool("General", "MotionBlur", false);
            _blurMigrated = !ini.HasKey("General", "MotionBlurDefaultOff"); // 2.0.15: off once for everyone, after that it stays how you set it
            if (_blurMigrated) MotionBlur = false;
            MotionBlurStrength = Mathf.Clamp(ini.Float("General", "MotionBlurStrength", 0.5f), 0f, 1f);
            ControllerShortcuts = ini.Bool("Controls", "Shortcuts", true);
            LeftHanded = ini.Bool("Controls", "LeftHanded", false);
            DarkMaps = Mathf.Clamp(ini.Float("General", "DarkMaps", 0.8f), 0f, 1f);
            HurtEffect = ini.Bool("Camera", "HurtEffect", true);
            TimelineSeconds = Mathf.Clamp(ini.Float("Camera", "TimelineSeconds", 3f), 0.5f, 30f);
            TimelineFilm = ini.Bool("Camera", "TimelineFilm", false);
            TimelineAutoRecord = ini.Bool("Camera", "TimelineAutoRecord", false);
            FlySpeed = Mathf.Clamp(ini.Float("Camera", "FlySpeed", 2f), 0.25f, 30f); StudioHideMe = ini.Bool("Camera", "StudioHideMe", true);
            _filmMigrated = !ini.HasKey("Camera", "TimelineFilmDefaultOff"); // 2.0.17: off once for everyone, after that it stays how you set it
            if (_filmMigrated) TimelineFilm = TimelineAutoRecord = false;
            RealLights = ini.Bool("Lighting", "RealLights", true);
            LessShine = Mathf.Clamp01(ini.Float("Lighting", "LessShine", 0.6f));
            Shadows = ini.Bool("Lighting", "BodyShadow3", true);
            ShadowMap = ini.Bool("Lighting", "ShadowMap", true);
            ShadowMapCpuMatrices = ini.Bool("Lighting", "ShadowMapCpuMatrices", false);
            ShadowMapFlipY = ini.Bool("Lighting", "ShadowMapFlipY", false);
            ShadowMapRange = ini.Float("Lighting", "ShadowMapRange", 6f);
            ShadowMapBias = ini.Float("Lighting", "ShadowMapBias", 0.02f);
            ShadowMapSoftness = ini.Float("Lighting", "ShadowMapSoftness", 1f);
            ShadowMapCamera = ini.Bool("Lighting", "ShadowMapCamera", true);
            FlashlightShadows = ini.Bool("Lighting", "FlashlightShadows", true);
            LampLight = ini.Bool("General", "LampLight", true); SoftShadows = ini.Bool("Lighting", "SoftShadows", false);
            FlashlightWorldShadows = ini.Bool("Lighting", "FlashlightWorldShadows", true);
            FlashShadowDarkness = ini.Float("Lighting", "FlashShadowDarkness", 0.4f);
            FlashlightLight = ini.Float("Lighting", "FlashlightLight", 0.35f);
            ShadowMapCameraFlipY = ini.Bool("Lighting", "ShadowMapCameraFlipY", false);
            ShadowDarkness = Mathf.Clamp01(ini.Float("Lighting", "ShadowDarkness", 0.55f));
            Fisheye = Mathf.Clamp01(ini.Float("Camera", "Fisheye", 0f));
            Vertical = ini.Bool("Camera", "Vertical", false);
            Timestamp = Enum.TryParse<StampMode>(ini.Str("Camera", "Timestamp", "PoliceBodycam"), true, out var stm) ? stm : StampMode.PoliceBodycam;
            EyeAdapt = ini.Bool("General", "EyeAdaptation", true);
            EyeAdaptStrength = Mathf.Clamp(ini.Float("General", "EyeAdaptationStrength", 0.7f), 0f, 1.5f);
            EyeAdaptSpeed = Mathf.Clamp(ini.Float("General", "EyeAdaptationSpeed", 1f), 0.1f, 4f);
            BlurStrength = Mathf.Clamp(ini.Float("General", "BlurStrength", 1f), 0f, 3f);
            GripAngle = Mathf.Clamp(ini.Float("Camera", "GripAngle", 0f), -90f, 90f);

            ToggleEffects = Binding.Parse(ini.Str("Controls", "ToggleEffects", "RightStickHold"));
            NextPreset = Binding.Parse(ini.Str("Controls", "NextPreset", "RightStickDoubleTap"));
            PrevPreset = Binding.Parse(ini.Str("Controls", "PrevPreset", "None"));
            ToggleCamera = Binding.Parse(ini.Str("Controls", "ToggleCamera", "BothSticks"));
            TakePhoto = Binding.Parse(ini.Str("Controls", "TakePhoto", "LeftStickDoubleTap"));
            CameraMode = Binding.Parse(ini.Str("Controls", "CameraMode", "LeftStickHold"));
            HideCamera = Binding.Parse(ini.Str("Controls", "HideCamera", "LeftGripStickHold"));
            Record = Binding.Parse(ini.Str("Controls", "Record", "RightGripStickHold"));
            Haptics = ini.Bool("Controls", "Haptics", true);
            Keyboard = ini.Bool("Controls", "Keyboard", true);
            HoldTime = Mathf.Clamp(ini.Float("Controls", "HoldTime", 0.6f), 0.2f, 3f);
            DoubleTapTime = Mathf.Clamp(ini.Float("Controls", "DoubleTapTime", 0.35f), 0.15f, 1f);

            PreviewWidth = Mathf.Clamp(ini.Int("Camera", "PreviewWidth", 512), 64, 2048);
            PreviewHeight = Mathf.Clamp(ini.Int("Camera", "PreviewHeight", 288), 64, 2048);
            PreviewFps = Mathf.Clamp(ini.Int("Camera", "PreviewFps", 24), 1, 120);
            PhotoWidth = Mathf.Clamp(ini.Int("Camera", "PhotoWidth", 1920), 128, 4096);
            PhotoHeight = Mathf.Clamp(ini.Int("Camera", "PhotoHeight", 1080), 128, 4096);
            PhotoMsaa = ini.Int("Camera", "PhotoMSAA", 2) switch { >= 8 => 8, >= 4 => 4, >= 2 => 2, _ => 1 };
            PhotoMsaa = 1; // the last pass smooths the edges. A picture with more than one sample can't be read back on PC (black photos)
            Fov = Mathf.Clamp(ini.Float("Camera", "FieldOfView", 60f), 10f, 150f);
            var fc = ini.Float("Camera", "FarClip", 0f);
            FarClip = fc <= 0f ? 0f : Mathf.Clamp(fc, 10f, 100000f);
            Smoothing = Mathf.Clamp01(ini.Float("Camera", "Smoothing", 0.12f));
            ScreenSize = Mathf.Clamp(ini.Float("Camera", "ScreenSize", 0.16f), 0.05f, 1f);
            PreviewShadows = ini.Bool("Camera", "PreviewShadows", false);
            PhotoShadows = ini.Bool("Camera", "PhotoShadows", true);
            CameraPostProcessing = ini.Bool("Camera", "PostProcessing", true);
            HandOffset = ini.Vec3("Camera", "HandOffset", HandOffset);
            HandTilt = ini.Float("Camera", "HandTilt", HandTilt);
            ThirdPersonDistance = Mathf.Clamp(ini.Float("Camera", "ThirdPersonDistance", 1.6f), 0.3f, 10f);
            ThirdPersonHeight = Mathf.Clamp(ini.Float("Camera", "ThirdPersonHeight", 0.35f), -2f, 5f);
            ThirdPersonSide = Mathf.Clamp(ini.Float("Camera", "ThirdPersonSide", 0.35f), -3f, 3f);
            PhysicalCamera = ini.Bool("Camera", "CupBody", false);
            FusionEffectsOnly = ini.Bool("Camera", "NoCameraInFusion", true);
            HoverPreview = ini.Bool("Camera", "HoverPreview", false);
            CameraLabel = ini.Bool("Camera", "ControlsLabel", true);
            PhotoTimer = Mathf.Clamp(ini.Int("Camera", "PhotoTimer", 0), 0, 30);
            HandheldModel = !string.Equals((ini.Str("Camera", "CameraModel", "handheld") ?? "").Trim(), "simple", StringComparison.OrdinalIgnoreCase);
            FreezeOnRelease = ini.Bool("Camera", "FreezeOnRelease", true);
            BodyBarcode = (ini.Str("Camera", "BodyBarcode", BodyBarcode) ?? BodyBarcode).Trim();
            BodyMountHeight = Mathf.Clamp(ini.Float("Camera", "BodyMountHeight", 0.06f), -0.5f, 0.5f);
            ChestFov = Mathf.Clamp(ini.Float("Camera", "ChestFieldOfView", 100f), 10f, 150f);
            ChestForward = Mathf.Clamp(ini.Float("Camera", "ChestForward", 0.16f), -0.5f, 1f);
            ChestHeight = Mathf.Clamp(ini.Float("Camera", "ChestHeight", 0f), -1f, 1f);
            ChestSide = Mathf.Clamp(ini.Float("Camera", "ChestSide", 0f), -1f, 1f);
            ChestPitch = Mathf.Clamp(ini.Float("Camera", "ChestPitch", -5f), -60f, 60f);
            SaveFolder = ini.Str("Camera", "SaveFolder", "auto");
            var modeStr = ini.Str("Camera", "Mode", "Hand");
            DefaultMode = Enum.TryParse<CamMode>(modeStr, true, out var dm) ? dm : CamMode.Hand;
            PreviewEnabled = ini.Bool("Camera", "Preview", true);
            RecordFps = Mathf.Clamp(ini.Int("Camera", "RecordFps", 60), 10, Plat.PC ? 120 : 60);
            _fpsMigrated = !ini.HasKey("Camera", "RecordFpsDefault60"); // 2.0.40: 60 once for everyone, after that it stays how you set it
            if (_fpsMigrated) RecordFps = 60;
            VideoRecorder.OwnThread = ini.Bool("Camera", "EncoderThread", true); // ini only: false = encode on the game's own thread, like before 2.0.29
            var br = (ini.Str("Camera", "RecordBitrate", "auto") ?? "auto").Trim();
            _wantKbps = int.TryParse(br, out int kb) ? Mathf.Clamp(kb, 1000, Plat.PC ? 150000 : 60000) : 0;
            _wantSS = Mathf.Clamp(ini.Float("Camera", "RecordSupersample", 1f), 1f, 2f);
            VideoSize(ini.Str("Camera", "RecordQuality", "ultra"));
            VideoDrive = (ini.Str("Camera", "VideoDrive", "") ?? "").Trim(); SmallVideos = ini.Bool("Camera", "SmallVideos", true); CameraOnPcScreen = ini.Bool("Camera", "PcScreen", true);
            RecordGameAudio = ini.Bool("Camera", "RecordGameAudio", true);
            if (!ini.HasKey("Camera", "AudioDefaultOn")) { RecordGameAudio = true; _audioMigrated = true; }
            RecordMic = ini.Bool("Camera", "RecordMic", true);
            if (!ini.HasKey("Camera", "MicDefaultOn")) { RecordMic = true; _audioMigrated = true; _micMigrated = true; }
            GameVolume = Mathf.Clamp(ini.Float("Camera", "GameVolume", 1f), 0f, 4f);
            MicVolume = Mathf.Clamp(ini.Float("Camera", "MicVolume", 1f), 0f, 4f);
            MicDevice = (ini.Str("Camera", "MicDevice", "") ?? "").Trim();
            AudioBitrateKbps = Mathf.Clamp(ini.Int("Camera", "AudioBitrate", 128), 64, 320);
            LoadV2(ini);
            if (Plat.PC) Barebones(ini);
            if (Dlss5.Remote) { Dlss = ini.Bool("DLSS5", "MyPC", false); DlssAuto &= Dlss; } // a name of its own: who had the old server turned on doesn't get this by itself
        }

        public bool OwnBitrate => _wantKbps > 0;
        private int _wantKbps; private float _wantSS = 1f;
        // PC only: the player picks the size and the speed of videos (Camera settings). A Quest keeps its own, see VideoSize.
        public static readonly string[] PcSizes = { "480p", "720p", "1080p", "4K" }; public static readonly int[] PcSpeeds = { 24, 30, 60, 120 };
        public string PcSize = "720p", VideoDrive = ""; public bool SmallVideos = true, CameraOnPcScreen = true;
        public void SetPcSize(string wanted)
        {
            string q = (wanted ?? "").Trim(); if (q.Equals("2160p", StringComparison.OrdinalIgnoreCase)) q = "4K";
            PcSize = Array.Find(PcSizes, s => s.Equals(q, StringComparison.OrdinalIgnoreCase)) ?? "720p"; int kbps;
            (RecordWidth, RecordHeight, kbps) = PcSize switch { "480p" => (848, 480, 10000), "1080p" => (1920, 1080, 34000), "4K" => (3840, 2160, 60000), _ => (1280, 720, 24000) };
            RecordSupersample = Mathf.Min(_wantSS, PcSize == "4K" ? 1f : 2f);
            RecordBitrateKbps = _wantKbps > 0 ? _wantKbps : kbps;
        }
        // Never above 720p, on any headset and whatever the ini says: 1080p took the game from 45 to 25 fps while recording. DLSS 5 on the PC makes 1080p of it.
        private void VideoSize(string wanted)
        {
            if (Plat.PC) { SetPcSize(wanted); return; }
            var q = (wanted ?? "ultra").Trim().ToLowerInvariant();
            int autoKbps;
            long budget = Device.RecordPixelBudget;
            if (q == "ultra" || q == "auto")
                q = budget >= 1280L * 720 ? "720p" : "540p";
            (RecordWidth, RecordHeight, autoKbps) = q switch
            {
                "480p" => (848, 480, 6000),
                "540p" => (960, 540, 8000),
                _ => (1280, 720, 24000),
            };
            double room = Math.Sqrt(budget * 1.3 / ((double)RecordWidth * RecordHeight));
            RecordSupersample = Mathf.Max(1f, Mathf.Min(_wantSS, (float)room));
            if ((long)RecordWidth * RecordHeight > budget)
                Mod.Log.Msg($"Video size {q}: more than a {Device.Name} does without losing a lot of fps while recording");
            RecordBitrateKbps = _wantKbps > 0 ? _wantKbps : autoKbps;
        }

        public void ScanPresets()
        {
            ReShadeImport.Run();
            RemoveSharedCopies();
            Presets.Clear();
            Presets.AddRange(Directory.GetFiles(PresetDir, "*.ini")
                .Select(Path.GetFileNameWithoutExtension)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
        }

        public void LoadPreset(string name)
        {
            if (Presets.Count == 0) { Preset = Ini.Parse(""); PresetFile = null; PresetName = "(none)"; return; }
            int idx = Presets.FindIndex(p => p.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (idx < 0) idx = 0;
            PresetIndex = idx;
            PresetName = Presets[idx];
            PresetFile = Path.Combine(PresetDir, PresetName + ".ini");
            try { Preset = Ini.Parse(File.ReadAllText(PresetFile)); }
            catch (Exception e) { Mod.Log.Warning($"Couldn't read preset {PresetFile}: {e.Message}"); Preset = Ini.Parse(""); }
            _presetTime = Mtime(PresetFile);
        }

        public void StepPreset(int dir)
        {
            ScanPresets();
            if (Presets.Count == 0) return;
            int i = Presets.FindIndex(p => p.Equals(PresetName, StringComparison.OrdinalIgnoreCase));
            i = ((i < 0 ? 0 : i + dir) % Presets.Count + Presets.Count) % Presets.Count;
            LoadPreset(Presets[i]);
            SaveSelectedPreset();
        }

        public void SelectPreset(string name)
        {
            ScanPresets();
            LoadPreset(name);
            SaveSelectedPreset();
        }

        private void SaveSelectedPreset() => SetKey("General", "Preset", PresetName);


        public void SetPresetValue(string section, string key, string value)
        {
            if (PresetFile == null || Preset == null) return;
            Preset.Set(section, key, value);
            WriteKey(PresetFile, section, key, value);
            if (Preset.HasKey(section, "Enabled") && !Preset.Bool(section, "Enabled", true))
            {
                Preset.Set(section, "Enabled", "true");
                WriteKey(PresetFile, section, "Enabled", "true");
            }
            _presetTime = Mtime(PresetFile);
        }

        public string NewPreset(bool copyCurrent) => NewPresetFrom(copyCurrent ? PresetName : null);

        public string NewPresetFrom(string source)
        {
            string srcFile = source != null ? Path.Combine(PresetDir, source + ".ini") : null;
            bool copy = srcFile != null && File.Exists(srcFile);
            string stem = copy ? (CleanName(source + " edit") ?? "My preset") : "My preset";
            string name = null;
            for (int i = 1; i < 1000; i++)
            {
                var n = copy ? (i == 1 ? stem : $"{stem} {i}") : $"{stem} {i}";
                if (!File.Exists(Path.Combine(PresetDir, n + ".ini"))) { name = n; break; }
            }
            if (name == null) return null;
            string text = copy
                ? $"; {name} - made in game from {source}\n" + StripShared(File.ReadAllText(srcFile).TrimStart('\uFEFF'))
                : $"; {name} - made in game with QuestShade's preset editor\n[Color]\nExposure = 0\nContrast = 0\nSaturation = 0\n";
            File.WriteAllText(Path.Combine(PresetDir, name + ".ini"), text);
            SelectPreset(name);
            return name;
        }

        private static string StripShared(string text)
        {
            var sb = new System.Text.StringBuilder();
            bool skip = false;
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                var tr = line.Trim();
                if (tr.StartsWith("[") && tr.EndsWith("]")) skip = tr.Equals("[Shared]", StringComparison.OrdinalIgnoreCase);
                if (!skip) sb.Append(line).Append('\n');
            }
            return sb.ToString();
        }

        public bool ResetBuiltIn()
        {
            if (PresetFile == null || !IsBuiltIn(PresetName)) return false;
            var asm = Assembly.GetExecutingAssembly();
            foreach (var r in asm.GetManifestResourceNames())
            {
                var n = r.Replace('\\', '/');
                if (!n.Equals("QuestShade.Defaults.Presets/" + PresetName + ".ini", StringComparison.OrdinalIgnoreCase) &&
                    !n.Equals("QuestShade.Defaults.Presets." + PresetName + ".ini", StringComparison.OrdinalIgnoreCase)) continue;
                using (var s = asm.GetManifestResourceStream(r))
                using (var f = File.Create(PresetFile)) s.CopyTo(f);
                LoadPreset(PresetName);
                return true;
            }
            return false;
        }

        public static bool IsBuiltIn(string name)
        {
            foreach (var r in Assembly.GetExecutingAssembly().GetManifestResourceNames())
            {
                var n = r.Replace('\\', '/');
                if (n.Equals("QuestShade.Defaults.Presets/" + name + ".ini", StringComparison.OrdinalIgnoreCase) ||
                    n.Equals("QuestShade.Defaults.Presets." + name + ".ini", StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        public static string CleanName(string name)
        {
            if (name == null) return null;
            var bad = Path.GetInvalidFileNameChars();
            var sb = new System.Text.StringBuilder();
            foreach (char c in name.Trim())
                if (Array.IndexOf(bad, c) < 0 && c != '[' && c != ']' && c != ';' && !char.IsControl(c)) sb.Append(c);
            var n = sb.ToString().Trim().Trim('.');
            if (n.Length > 40) n = n.Substring(0, 40).Trim();
            return n.Length == 0 ? null : n;
        }

        public string RenamePreset(string newName, out string error)
        {
            error = null;
            var n = CleanName(newName);
            if (n == null) { error = "That name has no usable letters"; return null; }
            if (PresetFile == null) { error = "No preset to rename"; return null; }
            if (n.Equals(PresetName, StringComparison.Ordinal)) return n;
            var dest = Path.Combine(PresetDir, n + ".ini");
            bool sameFile = n.Equals(PresetName, StringComparison.OrdinalIgnoreCase);
            if (File.Exists(dest) && !sameFile) { error = $"There's already a preset called \"{n}\""; return null; }
            try
            {
                if (IsBuiltIn(PresetName)) File.Copy(PresetFile, dest);
                else if (sameFile) { var tmp = dest + ".tmp"; File.Move(PresetFile, tmp); File.Move(tmp, dest); }
                else File.Move(PresetFile, dest);
            }
            catch (Exception e) { error = e.Message; return null; }
            SelectPreset(n);
            return n;
        }

        public string AddSharedPreset(string name, string author, string id, string ini)
        {
            var baseName = CleanName(name) ?? "Shared preset";
            var n = baseName;
            if (IsBuiltIn(n) || (File.Exists(Path.Combine(PresetDir, n + ".ini")) && !IsShared(Path.Combine(PresetDir, n + ".ini")))) n = baseName + " (shared)";
            author = CleanName(author) ?? "Anonymous";
            id = CleanName(id) ?? "";
            var text = $"; {n} by {author} - from the QuestShade preset browser\n[Shared]\nId = {id}\nAuthor = {author}\n" + Sharing.CleanIni(ini);
            File.WriteAllText(Path.Combine(PresetDir, n + ".ini"), text);
            SelectPreset(n);
            return n;
        }

        private static bool IsShared(string path)
        {
            try { return Ini.Parse(File.ReadAllText(path)).Has("Shared"); } catch { return false; }
        }

        private static void RemoveSharedCopies()
        {
            try
            {
                var copy = new System.Text.RegularExpressions.Regex(@"^(.*) \((\d+)\)$");
                foreach (var file in Directory.GetFiles(PresetDir, "*.ini"))
                {
                    var m = copy.Match(Path.GetFileNameWithoutExtension(file));
                    if (!m.Success) continue;
                    var original = Path.Combine(PresetDir, m.Groups[1].Value + ".ini");
                    if (!File.Exists(original)) continue;
                    string a = File.ReadAllText(file), b = File.ReadAllText(original);
                    var ia = Ini.Parse(a); var ib = Ini.Parse(b);
                    if (!ia.Has("Shared") || !ib.Has("Shared")) continue;
                    string idA = ia.Str("Shared", "Id", ""), idB = ib.Str("Shared", "Id", "");
                    bool same = (idA.Length > 0 && idA == idB) || Body(a) == Body(b);
                    if (!same) continue;
                    File.Delete(file);
                    Mod.Log.Msg($"Presets: removed duplicate \"{Path.GetFileNameWithoutExtension(file)}\" (same as \"{m.Groups[1].Value}\")");
                }
            }
            catch (Exception e) { Mod.Log.Warning("Duplicate preset cleanup: " + e.Message); }

            static string Body(string t)
            {
                var sb = new System.Text.StringBuilder();
                foreach (var l in t.Split('\n')) { var s = l.Trim(); if (s.Length > 0 && !s.StartsWith(";")) sb.Append(s).Append('\n'); }
                return sb.ToString();
            }
        }

        public string CurrentPresetText()
        {
            try { return PresetFile != null && File.Exists(PresetFile) ? File.ReadAllText(PresetFile) : ""; } catch { return ""; }
        }

        public bool DeleteCurrentPreset()
        {
            if (PresetFile == null || IsBuiltIn(PresetName)) return false;
            try { File.Delete(PresetFile); } catch (Exception e) { Mod.Log.Warning($"Couldn't delete {PresetFile}: {e.Message}"); return false; }
            ScanPresets();
            LoadPreset(Presets.Count > 0 ? Presets[0] : "");
            SaveSelectedPreset();
            return true;
        }

        public void SetKey(string section, string key, string value)
        {
            if (WriteKey(MainIniPath, section, key, value)) _mainTime = Mtime(MainIniPath);
        }

        private static bool WriteKey(string path, string section, string key, string value)
        {
            try
            {
                var lines = _batch != null && path == _batchPath ? _batch : File.Exists(path) ? File.ReadAllLines(path).ToList() : new List<string>();
                bool inSec = false; int secEnd = -1;
                for (int i = 0; i < lines.Count; i++)
                {
                    var t = lines[i].Trim();
                    if (t.StartsWith("["))
                    {
                        if (inSec) { secEnd = i; break; }
                        inSec = t.Equals("[" + section + "]", StringComparison.OrdinalIgnoreCase);
                        if (inSec) secEnd = lines.Count;
                        continue;
                    }
                    if (!inSec) continue;
                    int eq = t.IndexOf('=');
                    if (eq > 0 && t.Substring(0, eq).Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                    {
                        int sc = lines[i].IndexOf(';');
                        string comment = sc >= 0 ? "   " + lines[i].Substring(sc) : "";
                        lines[i] = $"{key} = {value}{comment}";
                        Write(lines);
                        return true;
                    }
                }
                if (secEnd < 0) { lines.Add(""); lines.Add("[" + section + "]"); lines.Add($"{key} = {value}"); }
                else
                {
                    int at = secEnd;
                    while (at > 0 && lines[at - 1].Trim().Length == 0) at--;
                    lines.Insert(at, $"{key} = {value}");
                }
                Write(lines);
                return true;
            }
            catch (Exception e) { Mod.Log.Warning($"Couldn't save {section}.{key} in {Path.GetFileName(path)}: {e.Message}"); return false; }

            void Write(List<string> l) { if (!ReferenceEquals(l, _batch)) File.WriteAllLines(path, l); }
        }

        private static string F(float f) => f.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

        // Saving everything used to read and write the file once per setting (about 250 ms on Quest, a visible freeze). Now: one read, one write.
        private static List<string> _batch; private static string _batchPath;
        public void SaveMenuSettings()
        {
            try { _batchPath = MainIniPath; _batch = File.Exists(_batchPath) ? File.ReadAllLines(_batchPath).ToList() : new List<string>(); }
            catch (Exception e) { _batch = null; Mod.Log.Warning("Couldn't read QuestShade.ini to save: " + e.Message); return; }
            try { SaveAll(); }
            catch (Exception e) { Mod.Log.Warning("Some settings couldn't be saved: " + e); }
            var lines = _batch; _batch = null;
            try { File.WriteAllLines(_batchPath, lines); _mainTime = Mtime(_batchPath); }
            catch (Exception e) { Mod.Log.Warning("Couldn't save QuestShade.ini: " + e.Message); }
        }

        private void SaveAll()
        {
            SetKey("General", "Enabled", Enabled ? "true" : "false");
            SetKey("General", "Preset", PresetName);
            SetKey("General", "BloomDofHeadset", BloomDofHeadset ? "true" : "false");
            SetKey("General", "BloomDofPreview", BloomDofPreview ? "true" : "false");
            SetKey("General", "BloomDofPhotosVideo", BloomDofCapture ? "true" : "false");
            SetKey("General", "MatchPreview", MatchPreview ? "true" : "false");
            SetKey("General", "BloomDofEveryPreset", BloomDofAll ? "true" : "false");
            SetKey("General", "BloomStrength", BloomStrength.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            SetKey("General", "BlurStrength", BlurStrength.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            SetKey("General", "HeadsetBloomOn", HeadsetBloom ? "true" : "false");
            SetKey("General", "MotionBlur", MotionBlur ? "true" : "false"); SetKey("General", "MotionBlurDefaultOff", "true");
            SetKey("General", "MotionBlurStrength", MotionBlurStrength.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            SetKey("Controls", "Shortcuts", ControllerShortcuts ? "true" : "false");
            SetKey("Controls", "LeftHanded", LeftHanded ? "true" : "false");
            SetKey("General", "DarkMaps", DarkMaps.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            SetKey("General", "LampLight", LampLight ? "true" : "false"); SetKey("Lighting", "SoftShadows", SoftShadows ? "true" : "false"); SetKey("Lighting", "ShadowMapRange", ShadowMapRange.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            SetKey("Camera", "HurtEffect", HurtEffect ? "true" : "false");
            
            if (Plat.PC) SetKey("ReShade", "PhotosAndVideos", ReShadeInVideos ? "true" : "false");
            SetKey("DLSS5", Dlss5.Remote ? "MyPC" : "On", Dlss ? "true" : "false"); SetKey("DLSS5", "SendEverything", DlssAuto ? "true" : "false"); SetKey("DLSS5", "LosslessFiles", DlssLossless ? "true" : "false"); SetKey("DLSS5", "Look", DlssLook.ToString()); SetKey("DLSS5", "KeepFaceLighting", DlssKeepFaces ? "true" : "false"); SetKey("DLSS5", "DeleteNormalPhoto", DlssDeletePhoto ? "true" : "false"); SetKey("DLSS5", "Passes", DlssPasses.ToString());
            SetKey("DLSS5", "Strength", F(DlssStrength)); SetKey("DLSS5", "Light", F(DlssLight)); SetKey("DLSS5", "Detail", F(DlssDetail)); SetKey("DLSS5", "Skin", F(DlssSkin)); SetKey("DLSS5", "Colours", F(DlssColours));
            SetKey("Camera", "CameraSeesMenu", CameraSeesMenu ? "true" : "false");
            SetKey("Stream", "ChatOnWrist", ChatOnWrist ? "true" : "false"); SetKey("Stream", "ChatWrist", ChatRightWrist ? "Right" : "Left"); SetKey("Stream", "ChatLines", ChatLines.ToString());
            SetKey("Camera", "TimelineSeconds", F(TimelineSeconds));
            SetKey("Camera", "TimelineFilm", TimelineFilm ? "true" : "false"); SetKey("Camera", "FlySpeed", FlySpeed.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)); SetKey("Camera", "StudioHideMe", StudioHideMe ? "true" : "false");
            SetKey("Camera", "TimelineAutoRecord", TimelineAutoRecord ? "true" : "false"); SetKey("Camera", "TimelineFilmDefaultOff", "true");
            SetKey("Lighting", "RealLights", RealLights ? "true" : "false");
            SetKey("Lighting", "BodyShadow3", Shadows ? "true" : "false");
            SetKey("Lighting", "ShadowDarkness", ShadowDarkness.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            SetKey("Lighting", "LessShine", LessShine.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            SetKey("Camera", "Timestamp", Timestamp.ToString());
            SetKey("Camera", "Fisheye", Fisheye.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            SetKey("Camera", "Vertical", Vertical ? "true" : "false");
            SetKey("General", "EyeAdaptation", EyeAdapt ? "true" : "false");
            SetKey("General", "EyeAdaptationStrength", EyeAdaptStrength.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            SetKey("General", "EyeAdaptationSpeed", EyeAdaptSpeed.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            SetKey("Camera", "GripAngle", GripAngle.ToString("0", System.Globalization.CultureInfo.InvariantCulture));
            SetKey("Camera", "Mode", DefaultMode.ToString());
            SetKey("Camera", "FieldOfView", F(Fov));
            SetKey("Camera", "Smoothing", F(Smoothing));
            SetKey("Camera", "PreviewFps", PreviewFps.ToString());
            SetKey("Camera", "Preview", PreviewEnabled ? "true" : "false");
            SetKey("Camera", "PreviewShadows", PreviewShadows ? "true" : "false");
            SetKey("Camera", "PostProcessing", CameraPostProcessing ? "true" : "false");
            SetKey("Camera", "ThirdPersonDistance", F(ThirdPersonDistance));
            SetKey("Camera", "ThirdPersonHeight", F(ThirdPersonHeight));
            SetKey("Camera", "ThirdPersonSide", F(ThirdPersonSide));
            SetKey("Camera", "HoverPreview", HoverPreview ? "true" : "false");
            SetKey("Camera", "ControlsLabel", CameraLabel ? "true" : "false");
            SetKey("Camera", "RecordGameAudio", RecordGameAudio ? "true" : "false");
            SetKey("Camera", "AudioDefaultOn", "true");
            SetKey("Camera", "RecordMic", RecordMic ? "true" : "false");
            SetKey("Camera", "RecordFps", RecordFps.ToString()); if (Plat.PC) { SetKey("Camera", "RecordQuality", PcSize); SetKey("Camera", "VideoDrive", VideoDrive); SetKey("Camera", "SmallVideos", SmallVideos ? "true" : "false"); SetKey("Camera", "PcScreen", CameraOnPcScreen ? "true" : "false"); } SetKey("Camera", "RecordFpsDefault60", "true");
            SetKey("Camera", "MicDefaultOn", "true");
            if (Plat.PC) { SetKey("Camera", "MicDevice", MicDevice); SetKey("Camera", "MicVolume", F(MicVolume)); SetKey("Controls", "Keyboard", Keyboard ? "true" : "false"); }
            SetKey("Camera", "PhotoTimer", PhotoTimer.ToString());
            SetKey("Camera", "FreezeOnRelease", FreezeOnRelease ? "true" : "false");
            SetKey("Camera", "NoCameraInFusion", FusionEffectsOnly ? "true" : "false");
            SetKey("Camera", "ChestFieldOfView", F(ChestFov));
            SetKey("Camera", "ChestForward", F(ChestForward));
            SetKey("Camera", "ChestHeight", F(ChestHeight));
            SetKey("Camera", "ChestSide", F(ChestSide));
            SetKey("Camera", "ChestPitch", F(ChestPitch));
            SaveV2();
        }
        private volatile bool _statBusy, _statReady;
        private DateTime _sMain, _sPreset;
        private string _sPresetPath;

        public bool PollChanges(float now)
        {
            if (!HotReload) return false;
            if (!_statReady)
            {
                if (!_statBusy && now >= _nextCheck)
                {
                    _nextCheck = now + ReloadInterval;
                    _statBusy = true;
                    string mainP = MainIniPath, presetP = PresetFile;
                    System.Threading.Tasks.Task.Run(() =>
                    {
                        try { _sMain = Mtime(mainP); _sPreset = Mtime(presetP); _sPresetPath = presetP; _statReady = true; }
                        finally { _statBusy = false; }
                    });
                }
                return false;
            }
            _statReady = false;
            bool changed = false;
            if (_sMain > _mainTime)
            {
                Mod.Log.Msg("QuestShade.ini changed, reloading");
                var before = PresetName;
                LoadMain();
                ScanPresets();
                LoadPreset(PresetName);
                changed = true;
            }
            else if (PresetFile != null && _sPresetPath == PresetFile && _sPreset > _presetTime)
            {
                Mod.Log.Msg($"Preset '{PresetName}' changed, reloading");
                LoadPreset(PresetName);
                changed = true;
            }
            return changed;
        }

        private static DateTime Mtime(string p)
        {
            try { return p != null && File.Exists(p) ? File.GetLastWriteTimeUtc(p) : default; }
            catch { return default; }
        }
    }
}
