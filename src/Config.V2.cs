using System;
using UnityEngine;

namespace QuestShade
{
    public enum Overlay { Off, War, Concussed, NightVision, Frost, Underwater, OldFilm, Blood, Bodycam, GoPro }
    public enum HeadsetOverlay { Off, War, Concussed, NightVision, Frost, Underwater, OldFilm, Blood } // the same ones, without those that are only for the camera
    public enum PerfMode { Custom, MaxFps, Balanced, BestLooking }
    public enum ShadowRes { Low, Medium, High, Ultra }

    // Settings added in 2.0.
    internal sealed partial class Config
    {
        // Camera
        public bool PinchZoom = true, ThrowCamera, CamLight, QuickRecord, WristPreview, WristPreviewRight = true, ResumeRecording = true;
        public float CamLightPower = 1f, Steady = 0f, GunShake = 0.5f;
        public float GunCamUp = 0.07f, GunCamBack = 0.14f, GunCamSide = 0f;
        // Headset
        public bool HeadsetEffects = true, HeadsetDof, HideSelf, HeadOnNeck = true;
        public float HeadsetBlur = 0f, HeadsetDirt = 0f, HeadsetZoom = 1f, HeadsetGlow = 1f;
        public Overlay OverlayHeadset = Overlay.Off, OverlayCamera = Overlay.Off;
        public float OverlayStrength = 0.7f;
        public string OverlayName = "Alex Rivera", OverlayNumber = "X81079338"; // the writing on the GoPro and bodycam overlays
        public static string OverlayLine(string s) // plain letters only, and nothing that would end the line in the ini
        {
            var b = new System.Text.StringBuilder();
            foreach (char c in s ?? "") if (c >= ' ' && c <= '~' && c != ';' && c != '#' && b.Length < 24) b.Append(c);
            return b.ToString().Trim();
        }
        // World
        public float Wet = 0f, Reflections = 1f, Clouds = 0f, CloudSpeed = 1f;
        public bool LateDepth = true; // ini only: false = the old, slower way of getting the headset's depth
        public bool PlayerShadows = true, WallShadows = true, GuessSun = true;
        public bool BloodOn; public Color BloodColor = new Color(0.15f, 0.9f, 1f); public float BloodGlow = 0f; public string BloodTexture = "";
        // Menu
        public bool MenuSkin = true, DynamicPerf = true, SmoothTurning = true; public ShadowRes ShadowQuality = ShadowRes.High; public PerfMode Perf = PerfMode.Custom;

        // "#RRGGBB". Unity's ColorUtility.ToHtmlStringRGB was stripped from the Quest game and throws.
        public static string Hex(Color c)
        {
            static int P(float f) => Math.Clamp((int)MathF.Round(f * 255f), 0, 255);
            return $"#{P(c.r):X2}{P(c.g):X2}{P(c.b):X2}";
        }

        private static string B(bool b) => b ? "true" : "false";

        private void LoadV2(Ini ini)
        {
            PinchZoom = ini.Bool("Camera", "PinchZoom", true);
            ThrowCamera = ini.Bool("Camera", "ThrowCamera", false);
            CamLight = ini.Bool("Camera", "CameraLight", false);
            _lightMigrated = !ini.HasKey("Camera", "CameraLightDefaultOff"); // 2.0.18: off once for everyone, after that it stays how you set it
            if (_lightMigrated) CamLight = false;
            CamLightPower = Mathf.Clamp(ini.Float("Camera", "CameraLightPower", 1f), 0.2f, 3f);
            QuickRecord = ini.Bool("Camera", "QuickRecord", false);
            WristPreview = ini.Bool("Camera", "WristPreview", false);
            WristPreviewRight = ini.Bool("Camera", "WristPreviewRight", true);
            ResumeRecording = ini.Bool("Camera", "ResumeRecordingAfterLoading", true);
            Steady = Mathf.Clamp01(ini.Float("Camera", "Steady", 0f));
            GunShake = Mathf.Clamp(ini.Float("Camera", "GunShake", 0.5f), 0f, 2f);
            GunCamUp = Mathf.Clamp(ini.Float("Camera", "GunCamUp", 0.07f), -0.3f, 0.4f);
            GunCamBack = Mathf.Clamp(ini.Float("Camera", "GunCamBack", 0.14f), -0.3f, 0.8f);
            GunCamSide = Mathf.Clamp(ini.Float("Camera", "GunCamSide", 0f), -0.3f, 0.3f);
            HeadsetEffects = ini.Bool("General", "HeadsetEffects", true);
            HeadsetDof = ini.Bool("General", "HeadsetDepthOfField", false);
            HideSelf = ini.Bool("General", "HideOwnBody", false);
            HeadOnNeck = ini.Bool("Camera", "HeadOnNeck", true);
            HeadsetBlur = _blurMigrated ? 0f : Mathf.Clamp01(ini.Float("General", "HeadsetMotionBlur", 0f));
            HeadsetDirt = Mathf.Clamp(ini.Float("General", "HeadsetLensDirt", 0f), 0f, 2f);
            HeadsetZoom = Mathf.Clamp(ini.Float("General", "HeadsetZoom", 1f), 0.5f, 3.3f);
            HeadsetGlow = Mathf.Clamp(ini.Float("General", "HeadsetGlow", 1f), 0f, 6f);
            OverlayHeadset = Enum.TryParse<Overlay>(ini.Str("General", "OverlayHeadset", "Off"), true, out var oh) ? oh : Overlay.Off;
            if (OverlayHeadset >= Overlay.Bodycam) OverlayHeadset = Overlay.Off; // camera only
            OverlayName = OverlayLine(ini.Str("General", "OverlayName", "Alex Rivera")); OverlayNumber = OverlayLine(ini.Str("General", "OverlayNumber", "X81079338"));
            OverlayCamera = Enum.TryParse<Overlay>(ini.Str("General", "OverlayCamera", "Off"), true, out var oc) ? oc : Overlay.Off;
            OverlayStrength = Mathf.Clamp01(ini.Float("General", "OverlayStrength", 0.7f));
            Wet = Mathf.Clamp01(ini.Float("Lighting", "WetFloors", 0f));
            Reflections = Mathf.Clamp(ini.Float("Lighting", "Reflections", 1f), 0f, 3f);
            Clouds = Mathf.Clamp01(ini.Float("Lighting", "Clouds", 0f));
            CloudSpeed = Mathf.Clamp(ini.Float("Lighting", "CloudSpeed", 1f), 0f, 5f);
            LateDepth = ini.Bool("Lighting", "LateDepth", true);
            PlayerShadows = ini.Bool("Lighting", "PlayerShadows", true); WallShadows = ini.Bool("Lighting", "WallShadows", true); GuessSun = ini.Bool("Lighting", "GuessSun", true);
            BloodOn = ini.Bool("Blood", "Enabled", false);
            if (ColorUtility.TryParseHtmlString((ini.Str("Blood", "Color", "#26E6FF") ?? "").Trim(), out var bc)) BloodColor = bc;
            BloodGlow = Mathf.Clamp(ini.Float("Blood", "Glow", 0f), 0f, 5f);
            BloodTexture = (ini.Str("Blood", "Texture", "") ?? "").Trim();
            MenuSkin = ini.Bool("General", "NewMenuLook", true);
            DynamicPerf = ini.Bool("General", "DynamicPerformance", true);
            SmoothTurning = ini.Bool("General", "SmoothTurning", true);
            ShadowQuality = Enum.TryParse<ShadowRes>(ini.Str("Lighting", "ShadowQuality", "High"), true, out var sq) && Enum.IsDefined(typeof(ShadowRes), sq) ? sq : ShadowRes.High;
            Perf = Enum.TryParse<PerfMode>(ini.Str("General", "PerformanceMode", "Custom"), true, out var pm) ? pm : PerfMode.Custom;
        }

        private void SaveV2()
        {
            SetKey("Camera", "PinchZoom", B(PinchZoom)); SetKey("Camera", "ThrowCamera", B(ThrowCamera));
            SetKey("Camera", "CameraLight", B(CamLight)); SetKey("Camera", "CameraLightDefaultOff", "true"); SetKey("Camera", "CameraLightPower", F(CamLightPower));
            SetKey("Camera", "QuickRecord", B(QuickRecord));
            SetKey("Camera", "WristPreview", B(WristPreview)); SetKey("Camera", "WristPreviewRight", B(WristPreviewRight));
            SetKey("Camera", "ResumeRecordingAfterLoading", B(ResumeRecording));
            SetKey("Camera", "Steady", F(Steady)); SetKey("Camera", "GunShake", F(GunShake));
            SetKey("Camera", "GunCamUp", F(GunCamUp)); SetKey("Camera", "GunCamBack", F(GunCamBack)); SetKey("Camera", "GunCamSide", F(GunCamSide));
            SetKey("General", "HeadsetEffects", B(HeadsetEffects)); SetKey("General", "HeadsetDepthOfField", B(HeadsetDof));
            SetKey("General", "HideOwnBody", B(HideSelf));
            SetKey("General", "HeadsetMotionBlur", F(HeadsetBlur)); SetKey("General", "HeadsetLensDirt", F(HeadsetDirt)); SetKey("General", "HeadsetZoom", F(HeadsetZoom)); SetKey("General", "HeadsetGlow", F(HeadsetGlow));
            SetKey("General", "OverlayHeadset", OverlayHeadset.ToString()); SetKey("General", "OverlayCamera", OverlayCamera.ToString());
            SetKey("General", "OverlayStrength", F(OverlayStrength));
            SetKey("General", "OverlayName", OverlayName); SetKey("General", "OverlayNumber", OverlayNumber);
            SetKey("Lighting", "WetFloors", F(Wet)); SetKey("Lighting", "Reflections", F(Reflections));
            SetKey("Lighting", "Clouds", F(Clouds)); SetKey("Lighting", "CloudSpeed", F(CloudSpeed));
            SetKey("Lighting", "PlayerShadows", B(PlayerShadows)); SetKey("Lighting", "WallShadows", B(WallShadows)); SetKey("Lighting", "GuessSun", B(GuessSun));
            SetKey("Blood", "Enabled", B(BloodOn)); SetKey("Blood", "Color", Hex(BloodColor));
            SetKey("Blood", "Glow", F(BloodGlow)); SetKey("Blood", "Texture", BloodTexture);
            SetKey("General", "NewMenuLook", B(MenuSkin)); SetKey("General", "PerformanceMode", Perf.ToString());
            SetKey("General", "DynamicPerformance", B(DynamicPerf)); SetKey("General", "SmoothTurning", B(SmoothTurning)); SetKey("Lighting", "ShadowQuality", ShadowQuality.ToString());
        }

        // One press instead of twenty switches.
        public void ApplyPerfMode(PerfMode m)
        {
            Perf = m;
            if (m == PerfMode.Custom) { SaveMenuSettings(); return; }
            bool max = m == PerfMode.MaxFps, best = m == PerfMode.BestLooking;
            PreviewFps = max ? 10 : best ? 30 : 20;
            PreviewShadows = false;
            BloomDofPreview = !max;
            BloomDofCapture = true;
            HeadsetBloom = best;
            HeadsetBlur = 0f; HeadsetDof = false;
            RealLights = !max; FlashlightBeams = !max;
            FlashlightWorldShadows = !max; NullbodyGlow = !max;
            Shadows = !max;
            ShadowQuality = max ? ShadowRes.Low : ShadowRes.High;
            if (max) { Wet = 0f; Clouds = 0f; OverlayHeadset = Overlay.Off; }
            SetKey("Lighting", "FlashlightWorldShadows", B(FlashlightWorldShadows));
            SaveMenuSettings();
        }
    }
}
