using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MelonLoader;
using MelonLoader.Utils;

#if QS_EXTRAS
[assembly: MelonInfo(typeof(QuestShadeUpdater.Plugin), "QS Extras Updater", "1.0.0", "MonkeOnYT")]
#elif QS_TEST_CHANNEL
[assembly: MelonInfo(typeof(QuestShadeUpdater.Plugin), "QuestShade Updater (test builds)", "1.0.6", "MonkeOnYT")]
#else
[assembly: MelonInfo(typeof(QuestShadeUpdater.Plugin), "QuestShade Updater", "1.0.6", "MonkeOnYT")]
#endif
[assembly: MelonGame("Stress Level Zero", "BONELAB")]

namespace QuestShadeUpdater
{
    public sealed class Plugin : MelonPlugin
    {
        private const string Repo = "MonkeOnYT-glitch/QuestShade";
#if QS_EXTRAS
        // The same plugin for QS Extras (extras/updater): both mods come out together, in one release with one version number.
        private const string Name = "QuestShadeExtras", Title = "QS Extras", Files = "extras-";
        private const int BudgetMs = 5000, Smallest = 16 * 1024;
#else
        private const string Name = "QuestShade", Title = "QuestShade", Files = "";
        private const int BudgetMs = 8000, Smallest = 64 * 1024;
#endif
        private const string Asset = Name + ".dll";

        private static MelonLogger.Instance Log;
        private static volatile bool _givenUp, _back;

        public override void OnPreInitialization()
        {
            Log = LoggerInstance;
            try
            {
                string dir = Path.Combine(MelonEnvironment.UserDataDirectory, "QuestShade");
#if QS_EXTRAS
                if (!AutoUpdateOn()) { Log.Msg("Auto-update is off ([General] AutoUpdate in Extras.ini or QuestShade.ini)"); return; }
                // Taken out of the Mods folder by hand: don't put it back in.
                if (!File.Exists(ModPath) && File.Exists(Path.Combine(dir, "Extras.ini"))) { Log.Msg("QS Extras isn't in the Mods folder any more, not updating"); return; }
#else
                // No QuestShade.dll in Mods = somebody uninstalled it. This only updates, it never puts the mod back in.
                if (!File.Exists(ModPath)) { Log.Msg("QuestShade isn't in the Mods folder, nothing to update. This file (Plugins/QuestShadeUpdater.dll) can be deleted too"); return; }
                if (!AutoUpdateOn())
                {
                    // Auto-update off means staying on a version, not going back: an older one than what ran here before is replaced by the newest.
                    var had = Newest(dir); var has = Installed();
                    if (had == null || has >= had) { Log.Msg("Auto-update is off ([General] AutoUpdate in QuestShade.ini)"); return; }
                    Log.Msg($"QuestShade {has} is older than the {had} you had. Going back isn't possible, getting the newest");
                    _back = true;
                }
#endif
                string lockFile = Path.Combine(dir, Files + "updater-boot.lock"), strikesFile = Path.Combine(dir, Files + "updater-strikes.txt");
                Directory.CreateDirectory(dir);
#if !QS_EXTRAS
                // Old builds turned boot updates off for good after one interrupted boot, so every update then needed a restart.
                TryDelete(Path.Combine(dir, "updater-disabled.txt"));
#endif
                int strikes = 0; DateTime lastStrike = DateTime.MinValue;
                try { var s = File.ReadAllText(strikesFile).Split('|'); int.TryParse(s[0], out strikes); if (s.Length > 1) DateTime.TryParse(s[1], null, System.Globalization.DateTimeStyles.RoundtripKind, out lastStrike); } catch { }
                if (File.Exists(lockFile))
                {
                    // The last boot ended during the check (crash, quit, headset slept...). Skip just this boot.
                    TryDelete(lockFile);
                    strikes++;
                    try { File.WriteAllText(strikesFile, strikes + "|" + DateTime.UtcNow.ToString("o")); } catch { }
                    Log.Warning($"The last boot stopped during the update check ({strikes} in a row), skipping it this launch.");
                    return;
                }
                if (strikes >= 3 && DateTime.UtcNow - lastStrike < TimeSpan.FromDays(1))
                { Log.Warning("Boot-time updates paused for a day after 3 interrupted boots in a row."); return; }
                File.WriteAllText(lockFile, DateTime.UtcNow.ToString("o"));
                var work = Task.Run(Run);
                bool finished; try { finished = work.Wait(BudgetMs); } catch (AggregateException) { finished = true; } // no internet: that is not an interrupted start, so the marker below has to go too
                if (!finished) { _givenUp = true; Log.Warning("GitHub is slow to answer, skipping the update check this launch"); }
                TryDelete(lockFile);
                TryDelete(strikesFile);
                if (finished && work.IsFaulted) throw work.Exception;
            }
            catch (Exception e) { Log.Warning("Update check failed: " + (e.InnerException ?? e).Message); }
        }

        private static string ModPath => Path.Combine(MelonEnvironment.ModsDirectory, Asset);
        private static Version Installed()
        {
            try { var v = File.Exists(ModPath) ? AssemblyName.GetAssemblyName(ModPath).Version : null; if (v != null) return new Version(v.Major, v.Minor, Math.Max(0, v.Build)); } catch { }
            return new Version(0, 0, 0);
        }
        // The newest version that ran for a minute here, written down by the mod. Null = not known.
        private static Version Newest(string dir)
        {
            try { var f = Path.Combine(dir, "newest.txt"); if (File.Exists(f) && File.Exists(ModPath) && Version.TryParse(File.ReadAllText(f).Trim(), out var v)) return v; } catch { }
            return null;
        }

        private static void Run()
        {
            string modPath = ModPath;
            Version current = Installed();

#if QS_TEST_CHANNEL
            // Test channel: the newest published release, pre-releases included (drafts skipped).
            string json = Http.GetString($"https://api.github.com/repos/{Repo}/releases?per_page=15");
            using var list = JsonDocument.Parse(json);
            JsonElement root = default; Version best = null;
            foreach (var r in list.RootElement.EnumerateArray())
            {
                if (r.TryGetProperty("draft", out var dr) && dr.GetBoolean()) continue;
                if (!Version.TryParse((r.GetProperty("tag_name").GetString() ?? "").TrimStart('v', 'V'), out var v)) continue;
                if (best == null || v > best) { best = v; root = r; }
            }
            if (best == null) { Log.Warning("No releases found"); return; }
            Log.Msg($"Test channel: newest build is {best}{(root.TryGetProperty("prerelease", out var pr) && pr.GetBoolean() ? " (pre-release)" : "")}");
#else
            string json = Http.GetString($"https://api.github.com/repos/{Repo}/releases/latest");
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
#endif
            string tag = root.GetProperty("tag_name").GetString() ?? "";
            if (!Version.TryParse(tag.TrimStart('v', 'V'), out var latest)) { Log.Warning($"Can't read the release version '{tag}'"); return; }
            if (latest <= current) { Log.Msg($"{Title} is up to date ({current})"); return; }

            string url = null, digest = null;
            foreach (var a in root.GetProperty("assets").EnumerateArray())
            {
                if (a.GetProperty("name").GetString() != Asset) continue;
                url = a.GetProperty("browser_download_url").GetString();
                digest = a.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
            }
            if (url == null || !url.StartsWith($"https://github.com/{Repo}/releases/download/", StringComparison.OrdinalIgnoreCase))
            { Log.Warning($"Release {tag} has no {Asset}"); return; }

            Log.Msg($"Downloading {Title} {latest} (you have {(current.Major == 0 && current.Minor == 0 ? "none / an older build" : current.ToString())})...");
            byte[] bytes = Http.GetBytes(url);
            if (bytes == null || bytes.Length < Smallest) throw new Exception($"download too small ({bytes?.Length ?? 0} bytes)");
            if (digest != null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                string got = Convert.ToHexString(SHA256.HashData(bytes));
                if (!got.Equals(digest.Substring(7), StringComparison.OrdinalIgnoreCase)) throw new Exception("download doesn't match GitHub's checksum");
            }

            string tmp = modPath + ".boot.download";
            File.WriteAllBytes(tmp, bytes);
            try { if (AssemblyName.GetAssemblyName(tmp).Name != Name) throw new Exception("downloaded file isn't " + Title); }
            catch { TryDelete(tmp); throw; }
            // Too late for this start. With auto-update on, the game's own updater does it; somebody who went back has nothing else, so it goes in for the next start.
            bool late = _givenUp;
            if (late && !_back) { TryDelete(tmp); return; }
            File.Move(tmp, modPath, true);
#if !QS_EXTRAS
            try { File.WriteAllText(Path.Combine(MelonEnvironment.UserDataDirectory, "QuestShade", "just-updated.txt"), latest.ToString()); } catch { }
#endif
            Log.Msg($"{Title} updated to {latest}, it loads {(late ? "next time you start the game" : "now")}");
        }

#if QS_EXTRAS
        private static bool AutoUpdateOn() => On("Extras.ini") && On("QuestShade.ini");
#else
        private static bool AutoUpdateOn() => On("QuestShade.ini");
#endif
        private static bool On(string file)
        {
            try
            {
                var ini = Path.Combine(MelonEnvironment.UserDataDirectory, "QuestShade", file);
                if (!File.Exists(ini)) return true;
                foreach (var raw in File.ReadAllLines(ini))
                {
                    var line = raw.Split(';')[0].Trim();
                    int eq = line.IndexOf('=');
                    if (eq > 0 && line.Substring(0, eq).Trim().Equals("AutoUpdate", StringComparison.OrdinalIgnoreCase))
                        return !line.Substring(eq + 1).Trim().Equals("false", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { }
            return true;
        }

        private static void TryDelete(string f) { try { if (File.Exists(f)) File.Delete(f); } catch { } }
    }
}
