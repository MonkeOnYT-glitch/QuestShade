using System;
using System.Globalization;
using System.IO;
using System.Text;
using MelonLoader.Utils;
using QuestShade;
using UnityEngine;

namespace QuestShadeExtras
{
    // Settings, in UserData/QuestShade/Extras.ini. The names are the ones they had in QuestShade.ini, so the first start can take over what somebody
    // had set there while all of this was still part of QuestShade.
    internal sealed class Config
    {
        public bool BloodOn; public Color BloodColor = new Color(0.15f, 0.9f, 1f); public float BloodGlow; public string BloodTexture = "";
        public bool NullbodyGlow = true; public Color NullbodyColor = new Color(0.72f, 0.32f, 1f, 1f);
        public bool FlashlightBeams = true, HideSelf;
        // From here on QuestShade does the drawing.
        public float Wet, Clouds, CloudSpeed = 1f, FlashlightBoost = 1f;
        public bool HeadsetHurt = true, SlowMoZoom = true, SlowFx = true;
        public float SlowFxFringe = 0.4f, SlowFxSaturation = -0.35f, SlowFxGrain, SlowFxVignette = 0.35f;
        public bool AutoUpdate = true;

        public static string Root = "";
        private static string File_ => Path.Combine(Root, "Extras.ini");

        // By hand: Unity's own way of doing this isn't in the Quest version of the game.
        public static string Hex(Color c)
        {
            static int B(float v) => Mathf.Clamp(Mathf.RoundToInt(v * 255f), 0, 255);
            return $"#{B(c.r):X2}{B(c.g):X2}{B(c.b):X2}";
        }

        public void Load()
        {
            Root = Path.Combine(MelonEnvironment.UserDataDirectory, "QuestShade");
            Directory.CreateDirectory(Root);
            string own = File_, main = Path.Combine(Root, "QuestShade.ini");
            if (File.Exists(own)) { Read(Ini.Parse(File.ReadAllText(own))); return; }
            if (File.Exists(main))
            {
                var ini = Ini.Parse(File.ReadAllText(main));
                Read(ini);
                AutoUpdate = true; // QuestShade's own switch counts for both, see the updater
                if (ini.HasKey("Lighting", "NullbodyGlow")) Mod.Log.Msg("Took over your settings from QuestShade.ini");
            }
            Save();
        }

        private void Read(Ini i)
        {
            BloodOn = i.Bool("Blood", "Enabled", false);
            BloodColor = Colour(i.Str("Blood", "Color"), BloodColor);
            BloodGlow = Mathf.Clamp(i.Float("Blood", "Glow", 0f), 0f, 5f);
            BloodTexture = (i.Str("Blood", "Texture", "") ?? "").Trim();
            NullbodyGlow = i.Bool("Lighting", "NullbodyGlow", true);
            NullbodyColor = Colour(i.Str("Lighting", "NullbodyGlowColor"), NullbodyColor);
            Wet = Mathf.Clamp01(i.Float("Lighting", "WetFloors", 0f));
            Clouds = Mathf.Clamp01(i.Float("Lighting", "Clouds", 0f)); CloudSpeed = Mathf.Clamp(i.Float("Lighting", "CloudSpeed", 1f), 0f, 5f);
            FlashlightBeams = i.Bool("Lighting", "FlashlightBeams", true); FlashlightBoost = Mathf.Clamp(i.Float("General", "FlashlightBoost", 1f), 0f, 2f);
            HeadsetHurt = i.Bool("General", "HeadsetHurt", true); HideSelf = i.Bool("General", "HideOwnBody", false);
            SlowMoZoom = i.Bool("Camera", "SlowMoZoom", true); SlowFx = i.Bool("Camera", "SlowFx", true);
            SlowFxVignette = Mathf.Clamp01(i.Float("Camera", "SlowFxVignette", 0.35f)); SlowFxFringe = Mathf.Clamp01(i.Float("Camera", "SlowFxFringe", 0.4f));
            SlowFxSaturation = Mathf.Clamp(i.Float("Camera", "SlowFxSaturation", -0.35f), -1f, 1f); SlowFxGrain = Mathf.Clamp01(i.Float("Camera", "SlowFxGrain", 0f));
            AutoUpdate = i.Bool("General", "AutoUpdate", true);
        }

        private static Color Colour(string s, Color was) => s != null && ColorUtility.TryParseHtmlString(s.Trim(), out var c) ? c : was;

        // Written as a whole, next to the old file first: a crash in the middle never leaves half a file.
        public void Save()
        {
            string B(bool v) => v ? "true" : "false"; string F(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
            var s = new StringBuilder();
            void L(string t) => s.Append(t).Append('\n');
            L("; QS Extras. Everything here is in the menu too: BoneMenu, QS Extras. Read when the game starts.");
            L("[General]"); L("AutoUpdate = " + B(AutoUpdate) + "          ; for the QS Extras updater (AutoUpdate = false in QuestShade.ini turns it off as well)");
            L("HeadsetHurt = " + B(HeadsetHurt) + "         ; red pulse when you're hurt, colours drain when you die"); L("HideOwnBody = " + B(HideSelf)); L("FlashlightBoost = " + F(FlashlightBoost));
            L("[Blood]"); L("Enabled = " + B(BloodOn)); L("Color = " + Hex(BloodColor)); L("Glow = " + F(BloodGlow)); L("Texture = " + BloodTexture);
            L("[Lighting]"); L("NullbodyGlow = " + B(NullbodyGlow)); L("NullbodyGlowColor = " + Hex(NullbodyColor)); L("FlashlightBeams = " + B(FlashlightBeams));
            L("WetFloors = " + F(Wet)); L("Clouds = " + F(Clouds)); L("CloudSpeed = " + F(CloudSpeed));
            L("[Camera]"); L("SlowMoZoom = " + B(SlowMoZoom)); L("SlowFx = " + B(SlowFx)); L("SlowFxVignette = " + F(SlowFxVignette)); L("SlowFxFringe = " + F(SlowFxFringe));
            L("SlowFxSaturation = " + F(SlowFxSaturation)); L("SlowFxGrain = " + F(SlowFxGrain));
            try { File.WriteAllText(File_ + ".new", s.ToString()); File.Move(File_ + ".new", File_, true); }
            catch (Exception e) { Mod.Log.Warning("Couldn't save Extras.ini: " + e.Message); }
        }
    }
}
