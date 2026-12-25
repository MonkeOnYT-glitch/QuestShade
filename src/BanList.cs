using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace QuestShade
{
    // The thinking part of the bans, without anything of the game in it (tested on the PC). The server hands out a scrambled list; this looks if
    // one of the player's own names, or their own number, gives the same scramble.
    internal static class BanList
    {
        internal sealed class Ban { public string Key, Why = ""; public int What; public long Made, Until; } // times in seconds since 1970, Until 0 = forever
        internal sealed class Used { public string Key; public long Since; }

        // What everybody starts with. Can never be banned, whatever a list says.
        private static readonly HashSet<string> Everybody = new HashSet<string> { "alexrivera", "anonymous", "x81079338" };

        // The same in server/src/bans.js: "Bad_Guy 1", "badguy1" and "BADGUY1" are one name.
        internal static string Plain(string name)
        {
            var b = new StringBuilder();
            foreach (char c in name ?? "")
                if (c >= 'A' && c <= 'Z') b.Append((char)(c + 32)); else if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c >= 128) b.Append(c);
            return b.ToString();
        }

        internal static string Key(string name)
        {
            var p = Plain(name);
            return p.Length < 3 || Everybody.Contains(p) ? null : Mix("questshade-ban|" + p);
        }
        private static string Mix(string s)
        {
            using var h = System.Security.Cryptography.SHA256.Create();
            return Convert.ToHexString(h.ComputeHash(Encoding.UTF8.GetBytes(s))).Substring(0, 32).ToLowerInvariant();
        }

        // The player's own number on the server, from the one the game made up at its first start. It says nothing about the headset.
        internal static string Person(string install) => string.IsNullOrEmpty(install) || install.Length < 16 ? null : Mix("person|" + install.ToLowerInvariant());
        // A Meta account, whatever its owner calls themselves elsewhere. Somebody who only copies that name on their overlay has another key.
        internal static string MetaKey(string name) { var p = Plain(name); return p.Length < 3 ? null : Mix("questshade-ban|meta|" + p); }
        internal static string PersonKey(string person) => person == null ? null : Mix("questshade-ban|person|" + person);

        // What goes along when the game gets the list, so the owner can find somebody by name: names in use now, and ones changed since the last time.
        internal static string Hello(string person, string overlay, string maker, string meta, List<string> old)
        {
            var o = new Dictionary<string, string> { ["o"] = Key(overlay) != null ? overlay : "", ["m"] = Key(maker) != null ? maker : "", ["old"] = string.Join("\n", old) };
            if (Key(meta) != null) o["a"] = meta;
            return person + "." + Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(o)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        // Null when the answer isn't a whole, proper list: then nothing changes. A broken answer must never ban or unban anybody.
        internal static List<Ban> Read(string body, out long now, out string version)
        {
            now = 0; version = null;
            try
            {
                using var d = JsonDocument.Parse(body ?? ""); var r = d.RootElement;
                if (r.ValueKind != JsonValueKind.Object || !r.TryGetProperty("ok", out var ok) || ok.ValueKind != JsonValueKind.True) return null;
                long at = r.GetProperty("now").GetInt64() / 1000; var v = r.GetProperty("v").GetString();
                if (at < 1700000000 || string.IsNullOrEmpty(v)) return null;
                var l = new List<Ban>();
                foreach (var e in r.GetProperty("bans").EnumerateArray())
                {
                    var b = new Ban { Key = e.GetProperty("h").GetString(), What = e.GetProperty("w").GetInt32(), Made = e.GetProperty("t").GetInt64() / 1000, Until = (e.GetProperty("u").GetInt64() + 999) / 1000, Why = One(e.GetProperty("y").GetString()) };
                    if (b.Key == null || b.Key.Length != 32 || b.What < 1 || b.What > 2 || b.Until < 0) return null;
                    l.Add(b);
                }
                now = at; version = v;
                return l;
            }
            catch { return null; }
        }

        internal static bool Over(Ban b, long now) => b.Until > 0 && now >= b.Until;

        // A name counts when it was in use before the ban was made (also when it was changed since), or when it's in use right now.
        internal static Ban Find(List<Ban> bans, List<Used> used, ICollection<string> current, long now)
        {
            Ban best = null;
            foreach (var b in bans)
            {
                if (Over(b, now)) continue;
                bool hit = current.Contains(b.Key);
                foreach (var u in used) if (u.Key == b.Key && u.Since <= b.Made) hit = true;
                if (!hit) continue;
                if (best == null || b.What > best.What || (b.What == best.What && best.Until != 0 && (b.Until == 0 || b.Until > best.Until))) best = b;
            }
            return best;
        }

        internal static string One(string s) { s = (s ?? "").Replace('\n', ' ').Replace('\r', ' ').Replace('<', ' ').Replace('>', ' ').Trim(); return s.Length > 80 ? s.Substring(0, 80) : s; }

        internal static string Says(Ban b)
        {
            string until = "for good";
            if (b.Until > 0) { var t = DateTimeOffset.FromUnixTimeSeconds(b.Until); DateTime l; try { l = t.LocalDateTime; } catch { l = t.UtcDateTime; } until = "until " + l.ToString("MMM d, h:mm tt", CultureInfo.InvariantCulture); }
            return (b.What == 2 ? "You're banned from QuestShade " : "You're banned from QuestShade's online stuff ") + until;
        }

        // The small file next to the settings: scrambled names this headset has used, changed names the server hasn't heard yet, and the ban if there is one.
        internal static string Write(List<Used> used, Ban b, List<string> unsent = null)
        {
            var s = new StringBuilder("Names used on this headset, for the ban list.\n");
            if (unsent != null) foreach (var n in unsent) s.Append("s ").Append(One(n)).Append('\n');
            foreach (var u in used) s.Append("n ").Append(u.Key).Append(' ').Append(u.Since.ToString(CultureInfo.InvariantCulture)).Append('\n');
            if (b != null) s.Append("b ").Append(b.Key).Append(' ').Append(b.What).Append(' ').Append(b.Made.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(b.Until.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(One(b.Why)).Append('\n');
            return s.ToString();
        }
        internal static Ban Load(string text, List<Used> used, List<string> unsent = null)
        {
            Ban b = null;
            foreach (var line in (text ?? "").Split('\n'))
            {
                var p = line.TrimEnd('\r').Split(new[] { ' ' }, 6);
                if (unsent != null && p[0] == "s" && line.Length > 2 && unsent.Count < 10) unsent.Add(line.TrimEnd('\r').Substring(2));
                if (p.Length >= 3 && p[0] == "n" && p[1].Length == 32 && long.TryParse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var since)) used.Add(new Used { Key = p[1], Since = since });
                if (p.Length >= 5 && p[0] == "b" && p[1].Length == 32 && int.TryParse(p[2], out var what) && what >= 1 && what <= 2 && long.TryParse(p[3], out var made) && long.TryParse(p[4], out var until) && until >= 0)
                    b = new Ban { Key = p[1], What = what, Made = made, Until = until, Why = p.Length > 5 ? p[5] : "" };
            }
            return b;
        }
    }
}
