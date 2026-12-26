#if !THUNDERSTORE
using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using MelonLoader.Utils;
using UnityEngine.Networking;

namespace QuestShade
{
    // "Download QS Extras" in the menu: gets that mod and its updater from QuestShade's newest release. Only when somebody presses it.
    internal static class ExtrasGet
    {
        private const string Repo = "MonkeOnYT-glitch/QuestShade", Mod_ = "QuestShadeExtras", Plugin = "QuestShadeExtrasUpdater";
        private static UnityWebRequest _req; private static int _stage; // 0 nothing, 1 asking, 2 the mod, 3 its updater, 4 done
        private static (string url, string sum) _mod, _plugin;
        private static Action<string> _row;

        public static void Start(Action<string> row)
        {
            _row = row;
            if (_stage == 4) { BoneMenuUi.Notify("QS Extras is in. Restart BONELAB to use it.", 4f); return; }
            if (_stage != 0) return;
            _stage = 1;
            Say("Downloading QS Extras...");
            Send("https://api.github.com/repos/" + Repo + "/releases/latest");
        }

        public static void Tick()
        {
            if (_req == null || !_req.isDone) return;
            try
            {
                if (_req.result != UnityWebRequest.Result.Success) throw new Exception(_req.responseCode == 0 ? "no internet" : "GitHub answered " + _req.responseCode);
                if (_stage == 1)
                {
                    Read(_req.downloadHandler.text); Drop();
                    _stage = 2; Send(_mod.url);
                    return;
                }
                var bytes = _req.downloadHandler.data; Drop();
                if (_stage == 2)
                {
                    Put(bytes, _mod.sum, Mod_, MelonEnvironment.ModsDirectory);
                    if (_plugin.url != null) { _stage = 3; Send(_plugin.url); return; }
                }
                else Put(bytes, _plugin.sum, Plugin, MelonEnvironment.PluginsDirectory);
                Done();
            }
            catch (Exception e)
            {
                Drop();
                if (_stage == 3) { Mod.Log.Warning("QS Extras: its updater didn't come along: " + e.Message); Done(); return; } // the mod itself is there
                _stage = 0;
                Mod.Log.Warning("QS Extras: " + e.Message);
                Say("Download QS Extras (try again)");
                BoneMenuUi.Notify("Couldn't get QS Extras: " + e.Message, 4f);
            }
        }

        private static void Done()
        {
            _stage = 4;
            Mod.Log.Msg("QS Extras downloaded, it loads next time you start the game");
            Say("QS Extras: restart BONELAB");
            BoneMenuUi.Notify("QS Extras is in. Restart BONELAB to use it.", 5f);
        }

        private static void Read(string json)
        {
            _mod = _plugin = default;
            using var doc = JsonDocument.Parse(json);
            foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
            {
                string n = a.GetProperty("name").GetString(), u = a.GetProperty("browser_download_url").GetString();
                if (u == null || !u.StartsWith("https://github.com/" + Repo + "/releases/download/", StringComparison.OrdinalIgnoreCase)) continue;
                var one = (u, a.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null);
                if (n == Mod_ + ".dll") _mod = one; else if (n == Plugin + ".dll") _plugin = one;
            }
            if (_mod.url == null) throw new Exception("the newest release doesn't have it");
        }

        private static void Put(byte[] bytes, string sum, string name, string folder)
        {
            if (bytes == null || bytes.Length < 4 * 1024) throw new Exception("download too small");
            if (sum != null && sum.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) && !Convert.ToHexString(SHA256.HashData(bytes)).Equals(sum.Substring(7), StringComparison.OrdinalIgnoreCase))
                throw new Exception("the download doesn't match GitHub's checksum");
            Directory.CreateDirectory(folder);
            string to = Path.Combine(folder, name + ".dll"), tmp = to + ".download";
            File.WriteAllBytes(tmp, bytes);
            try { if (AssemblyName.GetAssemblyName(tmp).Name != name) throw new Exception("not the right file"); File.Move(tmp, to, true); }
            catch { try { File.Delete(tmp); } catch { } throw; }
        }

        private static void Send(string url)
        {
            _req = UnityWebRequest.Get(url); _req.timeout = 60;
            _req.SetRequestHeader("User-Agent", "QuestShade-Updater");
            _req.SendWebRequest();
        }
        private static void Drop() { try { _req?.Dispose(); } catch { } _req = null; }
        private static void Say(string s) { try { _row?.Invoke(s); } catch { } }
    }
}
#endif
