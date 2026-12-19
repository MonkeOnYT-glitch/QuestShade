using System;

namespace QuestShade
{
    internal enum GameBuild { Old, Hotfix }

    // Which BONELAB is running. Players are on two builds at once (the December 2026 Patch 6 hotfix and the one before it), and one QuestShade.dll
    // has to work on both. The last number is the code revision and is the same on every platform: Quest 1.3590.65350, Steam 1.1192.65350.
    // Anything that has to differ between the two asks GameVersion.Hotfix.
    internal static class GameVersion
    {
        public const int HotfixRevision = 65350; // before it: 57485 on Quest, 58126 on Steam

        public static string Text = "?";
        public static GameBuild Build = GameBuild.Old;
        public static bool Hotfix => Build == GameBuild.Hotfix;
        public static string Name => Hotfix ? "hotfix" : "old";

        // forced: [General] GameVersion in QuestShade.ini (auto, old or hotfix).
        public static void Set(string version, string forced)
        {
            Text = string.IsNullOrWhiteSpace(version) ? "?" : version.Trim();
            string f = (forced ?? "").Trim().ToLowerInvariant();
            Build = f == "old" ? GameBuild.Old : f == "hotfix" ? GameBuild.Hotfix : Detect(Text);
        }

        // Newer builds than the ones known here, and versions that can't be read, count as the hotfix: that path is the careful one.
        public static GameBuild Detect(string version)
        {
            int dot = (version ?? "").LastIndexOf('.');
            if (dot < 0 || !int.TryParse(version.Substring(dot + 1), out int rev)) return GameBuild.Hotfix;
            return rev >= HotfixRevision ? GameBuild.Hotfix : GameBuild.Old;
        }
    }
}
