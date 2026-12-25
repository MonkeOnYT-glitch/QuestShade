using System;
using System.Text.Json;
using UnityEngine.Networking;

namespace QuestShade
{
    // "37 are shading right now" on the website. Every few minutes the game says "one player here" with a number that is another one every day
    // (the same after a restart, so nobody counts twice). Nothing about the player, the game or the headset goes along. CountMe = false in the ini turns it off.
    // Runs on the game's frames: a sleeping headset stops saying it by itself.
    internal static class Presence
    {
        private const float First = 60f, Fail = 900f;
        private static UnityWebRequest _req;
        private static float _next = First;
        private static bool _told;
        private static string _id;

        internal static string Number(string install, DateTime day)
        {
            using var h = System.Security.Cryptography.SHA256.Create();
            return Convert.ToHexString(h.ComputeHash(System.Text.Encoding.UTF8.GetBytes("here|" + install + "|" + day.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture)))).Substring(0, 16).ToLowerInvariant();
        }

        public static void Tick(Config cfg, float now)
        {
            if (_req == null)
            {
                if (now < _next || cfg == null || !cfg.CountMe) return;
                _next = now + Fail;
                try
                {
                    _req = UnityWebRequest.Get(Sharing.DefaultServer + "/api/here/" + (_id ??= Number(cfg.ShareClientId, DateTime.UtcNow)));
                    _req.timeout = 20; _req.SetRequestHeader("User-Agent", "QuestShade"); _req.SendWebRequest();
                }
                catch (Exception e) { Drop(); if (!_told) { _told = true; Mod.Log.Msg("Player count: " + e.Message); } }
                return;
            }
            if (!_req.isDone) return;
            try
            {
                // The server says when to come back: later when a lot of people play, because it's free up to a number of requests a day.
                if (_req.result == UnityWebRequest.Result.Success) { var t = _req.downloadHandler?.text; _next = now + Again(t); Bans.Heard(BansVersion(t)); }
                if (!_told) { _told = true; Mod.Log.Msg(_req.result == UnityWebRequest.Result.Success ? "Player count: counted (CountMe = false in QuestShade.ini turns it off)" : "Player count: no answer, code " + _req.responseCode); }
            }
            catch { }
            Drop();
        }

        internal static float Again(string body)
        {
            try { using var d = JsonDocument.Parse(body); return Math.Clamp(d.RootElement.GetProperty("again").GetSingle(), 120f, 3600f); }
            catch { return Fail; }
        }

        internal static string BansVersion(string body)
        {
            try { using var d = JsonDocument.Parse(body); return d.RootElement.TryGetProperty("bans", out var v) ? v.GetString() : null; }
            catch { return null; }
        }

        private static void Drop() { try { _req?.Dispose(); } catch { } _req = null; }
    }
}
