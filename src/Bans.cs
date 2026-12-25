using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine.Networking;

namespace QuestShade
{
    // Bans the owner made on the website. The game gets the list of scrambled names at the start, again when the server says it changed, and
    // looks by itself if one of the names used on this headset is on it (BanList.cs). Nothing about the player goes to the server.
    // No internet: a ban that was already there stays until it runs out, and nobody new gets banned.
    internal static class Bans
    {
        private const float First = 20f, Again = 1800f, Fail = 300f;
        private static readonly List<BanList.Used> _used = new List<BanList.Used>();
        private static List<BanList.Ban> _list = new List<BanList.Ban>();
        private static BanList.Ban _ban;
        private static UnityWebRequest _req;
        private static float _next = First, _look;
        private static string _file, _version, _overlay, _maker;
        private static long _off; // server clock minus headset clock
        private static bool _fresh, _told;

        public static bool Online => _ban != null;            // presets of others and DLSS 5
        public static bool All => _ban != null && _ban.What == 2;
        public static string Text => _ban == null ? null : BanList.Says(_ban) + (_ban.Why.Length > 0 ? ". Reason: " + _ban.Why : "");
        public static string Why => _ban?.Why ?? "";
        public static string Short => _ban == null ? null : BanList.Says(_ban);
        public static string News;                            // something to tell the player, once

        private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds() + _off;

        public static void Load(string folder, Config cfg)
        {
            try
            {
                _file = Path.Combine(folder, "names.txt");
                _fresh = !File.Exists(_file); // names that are in the settings before the first look were used before today
                if (!_fresh) _ban = BanList.Load(File.ReadAllText(_file), _used);
                if (_ban != null && BanList.Over(_ban, Now)) { _ban = null; Save(); }
                Note(cfg);
                if (_ban != null) Mod.Log.Msg(Text);
            }
            catch (Exception e) { _ban = null; Mod.Log.Msg("Names: " + e.Message); }
        }

        // Null = fine. Otherwise what to tell a player who types this name.
        public static string Refuses(string name)
        {
            var k = BanList.Key(name); if (k == null) return null;
            foreach (var b in _list) if (b.Key == k && !BanList.Over(b, Now)) return "That name is banned from QuestShade. Pick another one";
            return null;
        }

        // The server said the list is another one now (it comes with the player count).
        public static void Heard(string version) { if (!string.IsNullOrEmpty(version) && _version != null && version != _version) _next = 0f; }

        public static void Tick(Config cfg, float now)
        {
            if (cfg == null) return;
            if (now >= _look)
            {
                _look = now + 5f;
                if ((cfg.OverlayName != _overlay || cfg.ShareAuthor != _maker) && Note(cfg)) Judge(cfg);
                if (_ban != null && BanList.Over(_ban, Now)) Judge(cfg);
            }
            if (_req == null)
            {
                if (now < _next) return;
                _next = now + Fail;
                try { _req = UnityWebRequest.Get(Sharing.DefaultServer + "/api/bans"); _req.timeout = 20; _req.SetRequestHeader("User-Agent", "QuestShade"); _req.SendWebRequest(); }
                catch (Exception e) { Drop(); if (!_told) { _told = true; Mod.Log.Msg("Ban list: " + e.Message); } }
                return;
            }
            if (!_req.isDone) return;
            try
            {
                long at = 0; string v = null;
                var l = _req.result == UnityWebRequest.Result.Success ? BanList.Read(_req.downloadHandler?.text, out at, out v) : null;
                if (l != null)
                {
                    _off = at - DateTimeOffset.UtcNow.ToUnixTimeSeconds(); _version = v; _list = l; _next = now + Again;
                    Judge(cfg);
                }
                if (!_told) { _told = true; Mod.Log.Msg(l != null ? "Ban list: checked, " + (_ban == null ? "all fine" : "banned") : "Ban list: no answer, code " + _req.responseCode); }
            }
            catch (Exception e) { if (!_told) { _told = true; Mod.Log.Msg("Ban list: " + e.Message); } }
            Drop();
        }

        // Remembers the names in use now, scrambled. True when there was a new one.
        private static bool Note(Config cfg)
        {
            _overlay = cfg.OverlayName; _maker = cfg.ShareAuthor;
            bool any = false;
            foreach (var n in new[] { _overlay, _maker })
            {
                var k = BanList.Key(n);
                if (k == null || _used.Exists(u => u.Key == k)) continue;
                _used.Add(new BanList.Used { Key = k, Since = _fresh ? 0 : Now }); any = true;
                while (_used.Count > 40) _used.RemoveAt(0);
            }
            if (any || _fresh) Save();
            _fresh = false;
            return any || _ban != null;
        }

        private static void Judge(Config cfg)
        {
            if (_version == null) { if (_ban != null && BanList.Over(_ban, Now)) Set(null); return; } // no list yet: only a ban that ran out can change
            var mine = new List<string>(); foreach (var n in new[] { cfg.OverlayName, cfg.ShareAuthor }) { var k = BanList.Key(n); if (k != null) mine.Add(k); }
            Set(BanList.Find(_list, _used, mine, Now));
        }

        private static void Set(BanList.Ban b)
        {
            var was = _ban;
            if (was == null && b == null) return;
            if (was != null && b != null && was.Key == b.Key && was.What == b.What && was.Until == b.Until && was.Why == b.Why) return;
            _ban = b; Save();
            News = b != null ? Text : was.What == 2 ? "Your QuestShade ban is over. Restart BONELAB to get everything back" : "Your QuestShade ban is over";
        }

        private static void Save() { try { if (_file != null) File.WriteAllText(_file, BanList.Write(_used, _ban)); } catch { } }
        private static void Drop() { try { _req?.Dispose(); } catch { } _req = null; }
    }
}
