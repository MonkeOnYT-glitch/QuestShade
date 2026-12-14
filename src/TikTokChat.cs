using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;

namespace QuestShade
{
    // TikTok LIVE chat, read-only and without a login. TikTok has no official way to read chat, so this is the unofficial one stream tools use:
    //  1. TikTok's own page data says whether the channel is live (asked every 20 s, costs nothing).
    //  2. Euler Stream (eulerstream.com) hands out the address of the chat connection. Only the public username is sent. About 100 a day are free
    //     per player, so it's only asked once the channel really is live, and less and less often when it keeps failing.
    //  3. The chat itself comes straight from TikTok over a websocket. The messages are protobuf: only the few fields needed are read.
    internal static class TikTokChat
    {
        private const string Agent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36";

        // "@name", "name" or a link to the profile / live.
        internal static string Name(string s)
        {
            s = (s ?? "").Trim();
            var m = Regex.Match(s, @"@([A-Za-z0-9._]{2,30})"); if (m.Success) return m.Groups[1].Value.ToLowerInvariant();
            return Regex.IsMatch(s, @"^[A-Za-z0-9._]{2,30}$") ? s.ToLowerInvariant() : null;
        }

        internal static void Loop(Func<bool> run, string target, HttpClient http, Action<string> status, Action<string, string, bool> post)
        {
            void Nap(int ms) { for (int t = 0; t < ms && run(); t += 100) Thread.Sleep(100); }
            string user = Name(target);
            if (user == null) { status("that TikTok name doesn't look right"); return; }
            int wait = 15000;
            while (run())
            {
                try
                {
                    string room = Live(http, user);
                    if (room == null) { status("not live right now (checking again in 20 s)"); wait = 15000; Nap(20000); continue; }
                    status("connecting");
                    long t0 = Environment.TickCount64;
                    Read(run, user, room, http, () => { status("connected"); Mod.Log.Msg("Chat: TikTok connected (@" + user + ")"); }, post);
                    if (Environment.TickCount64 - t0 > 120000) wait = 15000; // it worked for a while
                    if (run()) status("reconnecting");
                }
                catch (Exception e)
                {
                    if (!run()) break;
                    string why = (e.InnerException ?? e).Message;
                    status("reconnecting (" + why + ")"); Mod.Log.Warning("Chat: TikTok: " + why);
                }
                Nap(wait); wait = Math.Min(wait * 2, 600000);
            }
        }

        // The room number when the channel is live right now, otherwise null.
        private static string Live(HttpClient http, string user)
        {
            string s = http.GetStringAsync("https://www.tiktok.com/api-live/user/room/?aid=1988&app_name=tiktok_web&device_platform=web_pc&sourceType=54&uniqueId=" + Uri.EscapeDataString(user)).GetAwaiter().GetResult();
            using var d = JsonDocument.Parse(s);
            if (!d.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("user", out var u) || u.ValueKind != JsonValueKind.Object) return null;
            string room = u.TryGetProperty("roomId", out var r) ? r.ToString() : null;
            return u.TryGetProperty("status", out var st) && st.ToString() == "2" && !string.IsNullOrEmpty(room) && room != "0" ? room : null;
        }

        private static void Read(Func<bool> run, string user, string room, HttpClient http, Action connected, Action<string, string, bool> post)
        {
            byte[] first; string cookie = "";
            using (var q = new HttpRequestMessage(HttpMethod.Get, "https://api.eulerstream.com/webcast/rooms/" + room + "/connect?client=questshade&client_enter=true&platform=web&user_agent=" + Uri.EscapeDataString(Agent)))
            {
                q.Headers.TryAddWithoutValidation("Accept", "application/protobuf,application/json");
                using var a = http.SendAsync(q).GetAwaiter().GetResult();
                first = a.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
                if ((int)a.StatusCode == 429) throw new Exception("too many chat connections today, trying again later");
                if (!a.IsSuccessStatusCode) throw new Exception("the chat service said no (" + (int)a.StatusCode + ")");
                if (a.Headers.TryGetValues("x-set-tt-cookie", out var cs))
                    foreach (var c in cs) foreach (Match m in Regex.Matches(c, @"(?:^|[,;]\s*)((?:ttwid|msToken|tt_[a-z_]+|odin_tt)=[^;,]+)")) cookie += (cookie.Length > 0 ? "; " : "") + m.Groups[1].Value;
            }
            string cursor = "", ext = "", push = null; var extra = new StringBuilder();
            foreach (var f in Fields(first, 0, first.Length))
            {
                if (f.No == 2) cursor = f.Text; else if (f.No == 5) ext = f.Text; else if (f.No == 10) push = f.Text;
                else if (f.No == 7) { string k = null, v = null; foreach (var e in f.Inside()) if (e.No == 1) k = e.Text; else if (e.No == 2) v = e.Text; if (!string.IsNullOrEmpty(k) && !string.IsNullOrEmpty(v)) extra.Append('&').Append(Uri.EscapeDataString(k)).Append('=').Append(Uri.EscapeDataString(v)); }
            }
            if (string.IsNullOrEmpty(push) || !push.StartsWith("wss://")) throw new Exception("no chat address came back");
            Messages(first, post, 5);
            string url = push + "?aid=1988&app_name=tiktok_web&app_language=en&webcast_language=en&browser_language=en&browser_name=Mozilla&browser_online=true&browser_platform=Win32&browser_version=" + Uri.EscapeDataString(Agent.Substring(8)) +
                "&cookie_enabled=true&device_platform=web&identity=audience&live_id=12&client_enter=1&did_rule=3&heartbeat_duration=0&resp_content_type=protobuf&history_comment_count=6&screen_height=1080&screen_width=1920&sup_ws_ds_opt=1&tz_name=America%2FChicago&update_version_code=2.0.0&ws_direct=0&compress=gzip&room_id=" + room +
                "&internal_ext=" + Uri.EscapeDataString(ext) + "&cursor=" + Uri.EscapeDataString(cursor) + extra + "&version_code=270000";
            using var ws = new Socket(new Uri(url), cookie);
            // The connection is shared between rooms: nothing is sent until you say which one you're entering.
            var enter = new MemoryStream(); Num(enter, 1, ulong.Parse(room)); Num(enter, 4, 12); Blob(enter, 5, Encoding.ASCII.GetBytes("audience")); Num(enter, 8, (ulong)new Random().NextInt64(1, long.MaxValue)); Blob(enter, 9, Encoding.ASCII.GetBytes("0"));
            ws.Send(2, Frame(0, "im_enter_room", enter.ToArray()));
            connected();
            long nextBeat = 0, last = Environment.TickCount64; long seq = 1;
            while (run())
            {
                long now = Environment.TickCount64;
                if (now >= nextBeat)
                {
                    var hb = new MemoryStream(); Num(hb, 1, ulong.Parse(room)); Num(hb, 2, (ulong)seq++);
                    ws.Send(2, Frame(0, "hb", hb.ToArray())); nextBeat = now + 10000;
                }
                if (now - last > 45000) throw new Exception("the connection went quiet");
                var msg = ws.Next(1000); // null = nothing within a second
                if (msg == null) continue;
                last = now;
                ulong log = 0; string type = "", pack = ""; byte[] body = null;
                foreach (var f in Fields(msg, 0, msg.Length))
                {
                    if (f.No == 2) log = f.Value; else if (f.No == 7) type = f.Text; else if (f.No == 8) body = f.Bytes();
                    else if (f.No == 5) { string k = null, v = null; foreach (var e in f.Inside()) if (e.No == 1) k = e.Text; else if (e.No == 2) v = e.Text; if (k == "compress_type") pack = v; }
                }
                if (type != "msg" || body == null) continue;
                if (pack == "gzip" || (body.Length > 2 && body[0] == 0x1f && body[1] == 0x8b)) { using var g = new GZipStream(new MemoryStream(body), CompressionMode.Decompress); using var o = new MemoryStream(); g.CopyTo(o); body = o.ToArray(); }
                bool ack = false; string ie = "";
                foreach (var f in Fields(body, 0, body.Length)) if (f.No == 9) ack = f.Value != 0; else if (f.No == 5) ie = f.Text;
                if (ack) ws.Send(2, Frame(log, "ack", Encoding.UTF8.GetBytes(ie)));
                Messages(body, post, int.MaxValue);
            }
        }

        private static readonly HashSet<ulong> Seen = new HashSet<ulong>();

        private static void Messages(byte[] body, Action<string, string, bool> post, int max)
        {
            var found = new List<(string, string, bool)>();
            foreach (var f in Fields(body, 0, body.Length))
            {
                if (f.No != 1) continue;
                string kind = null; Field p = default; ulong id = 0;
                foreach (var e in f.Inside()) if (e.No == 1) kind = e.Text; else if (e.No == 2) p = e; else if (e.No == 3) id = e.Value;
                if (p.Data == null || (kind != "WebcastChatMessage" && kind != "WebcastGiftMessage")) continue;
                lock (Seen) { if (Seen.Count > 5000) Seen.Clear(); if (id != 0 && !Seen.Add(id)) continue; } // the last few come again after connecting
                try
                {
                    if (kind == "WebcastChatMessage")
                    {
                        string who = null, text = null;
                        foreach (var e in p.Inside()) if (e.No == 2) who = Who(e); else if (e.No == 3) text = e.Text;
                        if (!string.IsNullOrWhiteSpace(text)) found.Add((who, text, false));
                    }
                    else if (kind == "WebcastGiftMessage")
                    {
                        string who = null, gift = null; ulong n = 1, end = 0, gtype = 0;
                        foreach (var e in p.Inside())
                        {
                            if (e.No == 7) who = Who(e); else if (e.No == 5) n = e.Value; else if (e.No == 9) end = e.Value;
                            else if (e.No == 15) foreach (var g in e.Inside()) if (g.No == 16) gift = g.Text; else if (g.No == 11) gtype = g.Value;
                        }
                        if (gtype == 1 && end == 0) continue; // a streak still going: say it once, at the end
                        if (!string.IsNullOrEmpty(gift)) found.Add((who, "sent " + gift + (n > 1 ? " x" + n : ""), true));
                    }
                }
                catch (FormatException) { }
            }
            for (int i = Math.Max(0, found.Count - max); i < found.Count; i++) post(found[i].Item1, found[i].Item2, found[i].Item3);
        }

        private static string Who(Field u)
        {
            string nick = null, id = null;
            foreach (var e in u.Inside()) if (e.No == 3) nick = e.Text; else if (e.No == 38) id = e.Text;
            return string.IsNullOrWhiteSpace(nick) ? id : nick;
        }

        // ---------- protobuf, just enough ----------

        private struct Field
        {
            public int No, At, Len; public ulong Value; public byte[] Data;
            public string Text => Data == null ? "" : Encoding.UTF8.GetString(Data, At, Len);
            public byte[] Bytes() { if (Data == null) return null; var b = new byte[Len]; Buffer.BlockCopy(Data, At, b, 0, Len); return b; }
            public IEnumerable<Field> Inside() => Data == null ? Array.Empty<Field>() : Fields(Data, At, Len);
        }

        private static IEnumerable<Field> Fields(byte[] d, int at, int len)
        {
            int end = at + len;
            while (at < end)
            {
                ulong tag = Var(d, ref at, end); int no = (int)(tag >> 3);
                switch ((int)(tag & 7))
                {
                    case 0: yield return new Field { No = no, Value = Var(d, ref at, end) }; break;
                    case 1: at += 8; break;
                    case 5: at += 4; break;
                    case 2:
                        ulong n = Var(d, ref at, end); if (n > (ulong)(end - at)) throw new FormatException("bad chat data");
                        yield return new Field { No = no, Data = d, At = at, Len = (int)n }; at += (int)n; break;
                    default: throw new FormatException("bad chat data");
                }
            }
        }

        private static ulong Var(byte[] d, ref int at, int end)
        {
            ulong v = 0;
            for (int s = 0; s < 70; s += 7) { if (at >= end) throw new FormatException("bad chat data"); byte b = d[at++]; v |= (ulong)(b & 127) << s; if (b < 128) return v; }
            throw new FormatException("bad chat data");
        }

        private static void PutVar(Stream o, ulong v) { while (v > 127) { o.WriteByte((byte)(v | 128)); v >>= 7; } o.WriteByte((byte)v); }
        private static void Num(Stream o, int no, ulong v) { PutVar(o, (ulong)no << 3); PutVar(o, v); }
        private static void Blob(Stream o, int no, byte[] b) { PutVar(o, (ulong)no << 3 | 2); PutVar(o, (ulong)b.Length); o.Write(b, 0, b.Length); }
        private static byte[] Frame(ulong log, string type, byte[] body)
        {
            var o = new MemoryStream(); if (log != 0) Num(o, 2, log);
            Blob(o, 6, Encoding.ASCII.GetBytes("pb")); Blob(o, 7, Encoding.ASCII.GetBytes(type)); Blob(o, 8, body); return o.ToArray();
        }

        // ---------- websocket, just enough (the built-in one needs a crypto library some headsets don't have) ----------

        private sealed class Socket : IDisposable
        {
            private readonly TcpClient _tcp; private readonly SslStream _s; private readonly Random _rnd = new Random();
            private readonly byte[] _in = new byte[1 << 16]; private int _at, _have; private readonly MemoryStream _msg = new MemoryStream();

            public Socket(Uri u, string cookie)
            {
                _tcp = new TcpClient { NoDelay = true, SendTimeout = 15000, ReceiveTimeout = 15000 };
                try
                {
                    var c = _tcp.BeginConnect(u.Host, u.Port > 0 ? u.Port : 443, null, null);
                    if (!c.AsyncWaitHandle.WaitOne(10000)) throw new Exception("couldn't reach TikTok's chat");
                    _tcp.EndConnect(c);
                    _s = new SslStream(_tcp.GetStream(), false); _s.AuthenticateAsClient(Certs.Options(u.Host));
                    var key = new byte[16]; _rnd.NextBytes(key);
                    var h = Encoding.ASCII.GetBytes("GET " + u.PathAndQuery + " HTTP/1.1\r\nHost: " + u.Host + "\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Version: 13\r\nSec-WebSocket-Key: " + Convert.ToBase64String(key) +
                        "\r\nOrigin: https://www.tiktok.com\r\nUser-Agent: " + Agent + (cookie.Length > 0 ? "\r\nCookie: " + cookie : "") + "\r\n\r\n");
                    _s.Write(h, 0, h.Length); _s.Flush();
                    var head = new StringBuilder();
                    while (head.Length < 16384 && !head.ToString().EndsWith("\r\n\r\n")) head.Append((char)Byte());
                    string r = head.ToString();
                    if (!r.StartsWith("HTTP/1.1 101")) { var m = Regex.Match(r, @"^HTTP/1\.1 (\d+)"); var why = Regex.Match(r, @"(?im)^handshake-msg:\s*(.+?)\r"); throw new Exception("TikTok refused the chat connection (" + (why.Success ? why.Groups[1].Value : m.Success ? m.Groups[1].Value : "no answer") + ")"); }
                }
                catch { Dispose(); throw; }
            }

            private byte Byte()
            {
                if (_at >= _have) { _have = _s.Read(_in, 0, _in.Length); _at = 0; if (_have <= 0) throw new IOException("the chat connection closed"); }
                return _in[_at++];
            }

            // A whole message, or null when nothing starts arriving in time.
            public byte[] Next(int ms)
            {
                while (true)
                {
                    if (_at >= _have) { var until = Environment.TickCount64 + ms; while (_tcp.Available == 0) { if (Environment.TickCount64 > until) { if (_tcp.Client.Poll(0, SelectMode.SelectRead) && _tcp.Available == 0) throw new IOException("the chat connection closed"); return null; } Thread.Sleep(25); } }
                    int a = Byte(), b = Byte(), op = a & 15; long n = b & 127;
                    if (n == 126) n = Byte() << 8 | Byte(); else if (n == 127) { n = 0; for (int i = 0; i < 8; i++) n = n << 8 | Byte(); }
                    if (n < 0 || n > 16 << 20 || _msg.Length + n > 32 << 20) throw new IOException("chat message too big");
                    var part = new byte[n]; int got = 0;
                    while (got < n) { if (_at < _have) { int k = (int)Math.Min(n - got, _have - _at); Buffer.BlockCopy(_in, _at, part, got, k); _at += k; got += k; } else part[got++] = Byte(); }
                    if (op == 8) throw new IOException("TikTok closed the chat (stream ended?)");
                    if (op == 9) { Send(10, part); continue; }
                    if (op == 10) continue;
                    if (op != 0) _msg.SetLength(0);
                    _msg.Write(part, 0, part.Length);
                    if ((a & 128) != 0) { var whole = _msg.ToArray(); _msg.SetLength(0); return whole; }
                }
            }

            public void Send(int op, byte[] d)
            {
                var o = new MemoryStream(); o.WriteByte((byte)(128 | op));
                if (d.Length < 126) o.WriteByte((byte)(128 | d.Length)); else if (d.Length < 65536) { o.WriteByte(254); o.WriteByte((byte)(d.Length >> 8)); o.WriteByte((byte)d.Length); }
                else { o.WriteByte(255); for (int i = 7; i >= 0; i--) o.WriteByte((byte)((long)d.Length >> (8 * i))); }
                var mask = new byte[4]; _rnd.NextBytes(mask); o.Write(mask, 0, 4);
                for (int i = 0; i < d.Length; i++) o.WriteByte((byte)(d[i] ^ mask[i & 3]));
                var all = o.ToArray(); _s.Write(all, 0, all.Length); _s.Flush();
            }

            public void Dispose() { try { _s?.Dispose(); } catch { } try { _tcp.Dispose(); } catch { } }
        }
    }
}
