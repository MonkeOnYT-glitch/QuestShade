using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Threading;
using UnityEngine;

namespace QuestShade
{
    // "Patch here": sets up streaming from a web page instead of a settings file, while the game runs.
    //  1. The game makes a one-time code and opens the QuestShade site with it (or you type the code in on a phone or PC).
    //  2. The site locks your stream key with that code in your own browser. Only the locked version is sent, so the server can't read it.
    //  3. The game picks it up, unlocks it and uses it straight away. The server then forgets it (after 15 minutes at the latest).
    // Plain C# for the locking: the crypto library isn't there on every Quest. The site has the same thing in patch.html.
    internal static class StreamSetup
    {
        public const string Page = "https://monkeonyt-glitch.github.io/QuestShade/patch.html";
        private const string Alphabet = "23456789ABCDEFGHJKMNPQRSTUVWXYZ"; // no 0/O, 1/I/L
        private const int Rounds = 100000, Minutes = 15;

        private enum Stage { Idle, Working, Opening, Waiting }
        private static Stage _stage;
        private static string _code, _id; private static byte[] _enc, _mac;
        private static volatile bool _ready; private static bool _browser, _busy;
        private static float _until, _nextPoll; private static int _fails;

        public static string Code => _stage == Stage.Idle ? null : _code;
        public static Action<string, float> Say;
        public static Action Changed;
        public static Action<Dictionary<string, string>> Apply;

        // browser: open the site on the headset. Otherwise only show the code.
        public static void Start(bool browser)
        {
            _browser = browser;
            if (_stage == Stage.Waiting && Time.unscaledTime < _until - 60f) { Show(); return; }
            _code = NewCode(); _ready = false; _busy = false; _fails = 0; _stage = Stage.Working;
            var code = _code;
            new Thread(() =>
            {
                try { Derive(code, out var id, out var enc, out var mac); if (code == _code) { _id = id; _enc = enc; _mac = mac; _ready = true; } }
                catch (Exception e) { Mod.Log.Warning("Stream setup: " + e.Message); }
            }) { IsBackground = true, Name = "QuestShade stream setup" }.Start();
            Changed?.Invoke();
        }

        private static void Show()
        {
            if (_browser)
            {
                Application.OpenURL(Page + "#" + _code);
                Say?.Invoke("Opening the setup page in the Quest browser. Come back here when it says it's done.", 5f);
            }
            else Say?.Invoke("On your phone or PC go to\nmonkeonyt-glitch.github.io/QuestShade/patch\nand type the code  " + _code, 15f);
        }

        public static void Tick()
        {
            if (_stage == Stage.Idle || _busy) return;
            float now = Time.unscaledTime;
            if (_stage == Stage.Working)
            {
                if (!_ready) return;
                _stage = Stage.Opening; _busy = true; string id = _id;
                Sharing.Ask("/api/stream/" + id + "/open", (body, err) =>
                {
                    _busy = false;
                    if (id != _id || _stage != Stage.Opening) return;
                    if (err != null) { Stop(); Say?.Invoke("Couldn't reach the setup page: " + err, 4f); return; }
                    _stage = Stage.Waiting; _until = Time.unscaledTime + Minutes * 60f; _nextPoll = Time.unscaledTime + 3f;
                    Show(); Changed?.Invoke();
                });
                return;
            }
            if (_stage != Stage.Waiting) return;
            if (now > _until) { Stop(); Say?.Invoke("The stream setup code ran out. Press Patch here again for a new one.", 4f); return; }
            if (now < _nextPoll) return;
            _nextPoll = now + 3f; _busy = true; string want = _id;
            Sharing.Ask("/api/stream/" + want + "/take", (body, err) =>
            {
                _busy = false;
                if (want != _id || _stage != Stage.Waiting) return;
                if (err != null) { if (++_fails == 10) Mod.Log.Msg("Stream setup: still trying (" + err + ")"); return; }
                _fails = 0;
                string d;
                using (var doc = JsonDocument.Parse(body)) d = doc.RootElement.TryGetProperty("d", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                if (string.IsNullOrEmpty(d)) return;
                Dictionary<string, string> set = null;
                try { set = Read(Open(d, _enc, _mac)); } catch (Exception e) { Mod.Log.Warning("Stream setup: couldn't read what the site sent (" + e.GetType().Name + ")"); }
                Stop();
                if (set == null) { Say?.Invoke("That didn't arrive right. Press Patch here and try again.", 4f); return; }
                Apply?.Invoke(set); Changed?.Invoke();
            });
        }

        private static void Stop() { _stage = Stage.Idle; _code = _id = null; _enc = _mac = null; _ready = false; Changed?.Invoke(); }

        private static string NewCode()
        {
            // Guids come from the system's own random source.
            var seed = new List<byte>();
            for (int i = 0; i < 4; i++) seed.AddRange(Guid.NewGuid().ToByteArray());
            var r = Sha256.Hash(seed.ToArray());
            var sb = new StringBuilder();
            for (int i = 0; i < r.Length && sb.Length < 11; i++)
            {
                if (r[i] >= 248) continue; // 8 x 31: every letter equally likely
                if (sb.Length == 5) sb.Append('-');
                sb.Append(Alphabet[r[i] % 31]);
            }
            return sb.Length == 11 ? sb.ToString() : NewCode();
        }

        // Only known names, one line each, nothing that could break the settings file.
        private static Dictionary<string, string> Read(byte[] plain)
        {
            var set = new Dictionary<string, string>();
            using var doc = JsonDocument.Parse(Encoding.UTF8.GetString(plain));
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                if (p.Value.ValueKind != JsonValueKind.String) continue;
                string v = p.Value.GetString().Trim();
                if (v.Length > 300) continue;
                bool ok = true; foreach (char c in v) if (c < 32 || c == ';') ok = false;
                if (ok) set[p.Name] = v;
            }
            return set;
        }

        internal static void Derive(string code, out string id, out byte[] enc, out byte[] mac)
        {
            var k = Sha256.Pbkdf2(Encoding.ASCII.GetBytes(code.Replace("-", "")), Encoding.ASCII.GetBytes("QuestShade stream setup v1"), Rounds, 80);
            var sb = new StringBuilder(); for (int i = 0; i < 16; i++) sb.Append(k[i].ToString("x2"));
            id = sb.ToString(); enc = Part(k, 16, 32); mac = Part(k, 48, 32);
        }

        // nonce (16) + text + check (32)
        internal static byte[] Open(string b64, byte[] enc, byte[] mac)
        {
            var s = b64.Replace('-', '+').Replace('_', '/'); while (s.Length % 4 != 0) s += "=";
            var all = Convert.FromBase64String(s);
            if (all.Length < 49) throw new FormatException();
            int n = all.Length - 48;
            var want = new Sha256.Hmac(mac).Sum(Part(all, 0, 16 + n));
            int diff = 0; for (int i = 0; i < 32; i++) diff |= want[i] ^ all[16 + n + i];
            if (diff != 0) throw new FormatException();
            var h = new Sha256.Hmac(enc); var block = new byte[20]; Array.Copy(all, block, 16); var plain = new byte[n];
            for (int b = 0; b * 32 < n; b++)
            {
                block[16] = (byte)(b >> 24); block[17] = (byte)(b >> 16); block[18] = (byte)(b >> 8); block[19] = (byte)b;
                var ks = h.Sum(block);
                for (int i = 0; i < 32 && b * 32 + i < n; i++) plain[b * 32 + i] = (byte)(all[16 + b * 32 + i] ^ ks[i]);
            }
            return plain;
        }

        private static byte[] Part(byte[] a, int at, int n) { var r = new byte[n]; Array.Copy(a, at, r, 0, n); return r; }
    }
}
