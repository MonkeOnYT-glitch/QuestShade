using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace QuestShade
{
    // DLSS 5 on the player's own PC. A Quest can't run it, so the DLSS 5 PC Remote Controller does (remote/ in the repository): it gets a finished video or photo over the home
    // network, runs DLSS 5 on the PC's graphics card and gives it back. Nothing goes online. The PC calls, the headset answers and then does the asking. Who may call is decided
    // by the 12 digits on the DLSS 5 page, after the first time by a key that only the two of them know (PcWire.cs). While it's off, nothing in here runs and nobody can call.
    // All of it is plain .NET on threads of its own: no Unity or game calls allowed in here.
    internal static class PcLink
    {
        public sealed class Away : Exception { public Away(string m) : base(m) { } }       // the PC can't right now: again when it can
        private sealed class Lost : Exception { public Lost(string m) : base(m) { } }       // the line broke

        private const int Piece = 2000000, PerSecond = 25000000, Tries = 5;
        private static readonly object Gate = new object(), Store = new object();           // Gate: one question at a time. Store: what it remembers
        private static byte[] _me, _pc, _key, _salt, _secret; private static volatile string _code; private static int _wrong;
        private static volatile bool _on, _paired, _ready; private static volatile int _go; private static volatile PcWire.Line _line; private static volatile string _say = "", _address = "";
        private static long _asked; private static int _changed;
        public static string Model = "Quest";
#if QS_REMOTE_TEST
        internal static IPAddress Where = IPAddress.Loopback;   // (the Quest page on a PC, for testing: nobody else can call)
#else
        internal static IPAddress Where = IPAddress.Any;
#endif

        // ---------- for the menu ----------

        public static int Changed => Volatile.Read(ref _changed);       // counts up when the page has to be drawn again
        public static bool Paired => _paired;
        public static bool Ready => _line != null && _ready;
        public static string Code { get { var c = _code; return c == null ? "" : PcWire.Nice(c); } }
        public static string Address => _address;
        public static string State => _line == null ? "Your PC isn't there. Open the app on it" : _ready ? "Connected to your PC" : _say.Length > 0 ? _say : "Your PC isn't ready yet";

        public static void Switch(bool on)
        {
            if (_on == on) return;
            _on = on; int go = ++_go; if (!on) { Hang(_line); return; }
            lock (Store) Load();
            new Thread(() => Run(go)) { IsBackground = true, Name = "QuestShade PC", Priority = ThreadPriority.BelowNormal }.Start();
        }
        public static void NewCode() { lock (Store) { if (_key != null) return; Fresh(); Save(); } News(); }
        public static void Forget()
        {
            var l = _line; _line = null; _ready = false; lock (Store) { _key = _pc = null; Fresh(); Save(); } News();
            if (l != null) new Thread(() => { try { lock (Gate) { l.Patience = 3000; l.Ask(new PcWire.Note("bye")); } } catch { } l.Dispose(); }) { IsBackground = true, Name = "QuestShade PC bye" }.Start();
        }
        private static void News() => Interlocked.Increment(ref _changed);

        // ---------- what it remembers ----------

        private static string At => Path.Combine(Config.Root, "dlss5-pc.txt");
        private static void Load()
        {
            if (_me != null) return;
            var n = new PcWire.Note(); try { if (File.Exists(At)) n = PcWire.Note.From(File.ReadAllText(At)); } catch (Exception e) { Mod.Log.Warning("DLSS 5: couldn't read which PC it was: " + e.Message); }
            byte[] Get(string k, int size) { var b = PcWire.Hex(n[k]); return b != null && b.Length == size ? b : null; }
            _me = Get("me", 16) ?? PcWire.Random(16); _pc = Get("pc", 16); _key = Get("key", 32); _salt = Get("salt", 16); _code = n["code"]; _wrong = 0;
            if (_pc == null || _key == null) { _pc = _key = null; if (_salt == null || _code == null || _code.Length != PcWire.Digits || !long.TryParse(_code, out _)) Fresh(); } else _code = null;
            _paired = _key != null; Save();
        }
        private static void Save()
        {
            _paired = _key != null;
            try
            {
                var n = new PcWire.Note().With("me", PcWire.Hex(_me)); if (_key != null) n.With("pc", PcWire.Hex(_pc)).With("key", PcWire.Hex(_key)); else n.With("code", _code).With("salt", PcWire.Hex(_salt));
                File.WriteAllText(At + ".new", n.ToString()); File.Move(At + ".new", At, true);
            }
            catch (Exception e) { Mod.Log.Warning("DLSS 5: couldn't save which PC it is: " + e.Message); }
        }
        private static void Fresh() { _code = PcWire.NewCode(); _salt = PcWire.Random(16); _secret = null; _wrong = 0; }

        // ---------- waiting for the PC to call ----------

        private static void Run(int go)
        {
            Socket tcp = null, udp = null; int port = 0; long look = 0; bool told = false; var ask = new byte[256];
            while (_on && go == _go)
                try
                {
                    if (tcp == null)
                    {
                        udp = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp); udp.Bind(new IPEndPoint(Where, PcWire.Port));
                        var t = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                        try { t.Bind(new IPEndPoint(Where, PcWire.Port)); } catch (SocketException) { t.Close(); t = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp); t.Bind(new IPEndPoint(Where, 0)); } // (taken: the PC gets told the other one)
                        t.Listen(4); tcp = t; port = ((IPEndPoint)t.LocalEndPoint).Port; told = false;
                        Mod.Log.Msg("DLSS 5: waiting for " + (_paired ? "your PC" : "a PC with the code") + " on port " + port);
                    }
                    long now = Environment.TickCount64;
                    if (now >= look) { look = now + 10000; var a = Mine(); if (a != _address) { _address = a; News(); } }
                    Warm();
                    var r = new List<Socket> { tcp, udp }; Socket.Select(r, null, null, 500000); if (!_on || go != _go) break;
                    if (r.Contains(udp))
                        try { EndPoint from = new IPEndPoint(IPAddress.Any, 0); int n = udp.ReceiveFrom(ask, ref from); var a = PcWire.Answer(ask, n, _me, !_paired, port); if (a != null) udp.SendTo(a, from); } catch (SocketException) { }
                    if (r.Contains(tcp)) Take(tcp.Accept());
                    if (_line != null && Environment.TickCount64 - Interlocked.Read(ref _asked) > 7000) Ping();
                }
                catch (Exception e)
                {
                    if (!told) { told = true; Mod.Log.Warning("DLSS 5: can't wait for the PC right now (" + e.GetType().Name + ": " + e.Message + ")"); }
                    try { tcp?.Close(); udp?.Close(); } catch { } tcp = udp = null; Thread.Sleep(3000);
                }
            try { tcp?.Close(); udp?.Close(); } catch { }
            if (!_on) Hang(_line);
        }

        // The slow step from the code to its key is done before anybody calls.
        private static void Warm()
        {
            string c; byte[] salt; lock (Store) { if (_key != null || _secret != null) return; c = _code; salt = _salt; }
            var s = PcWire.Slow(c, _me, salt); lock (Store) if (c == _code) _secret = s;
        }
        private static PcWire.No Secret(int how, byte[] pc, out byte[] secret)
        {
            lock (Store)
            {
                secret = how == 1 ? _secret : _key;
                if (how == 1) return _key != null ? PcWire.No.NoCodeWanted : secret == null ? PcWire.No.Wrong : PcWire.No.Nothing;
                return _key == null || !PcWire.Same(pc, _pc) ? PcWire.No.DontKnowYou : PcWire.No.Nothing;
            }
        }

        private static void Take(Socket s)
        {
            bool byCode = false, done = false;
            using (new Timer(x => { if (!Volatile.Read(ref done)) try { s.Close(); } catch { } }, null, 12000, Timeout.Infinite)) // nobody gets to keep it waiting
                try
                {
                    byte[] salt; lock (Store) salt = _salt ?? new byte[16];
                    var l = PcWire.Pick(s, _me, salt, Secret, out byCode, out var pc, out var next); var hi = l.Get(); Volatile.Write(ref done, true);
                    // It said something, so it has the key for the next time. Only now the code is used up.
                    if (byCode) { lock (Store) { _pc = pc; _key = next; _code = null; _salt = _secret = null; _wrong = 0; Save(); } Mod.Log.Msg("DLSS 5: a PC typed the right code, it's yours from now on"); }
                    l.Patience = 20000; _line?.Dispose(); lock (Gate) _line = l; // (the old line first: somebody may still be waiting for an answer on it)
                    Interlocked.Exchange(ref _asked, 0); About(hi); News(); Mod.Log.Msg("DLSS 5: connected to your PC (app " + Short(hi["app"]) + ")");
                }
                catch (Exception e)
                {
                    Volatile.Write(ref done, true); try { s.Close(); } catch { }
                    var why = (e as PcWire.Refused)?.Why ?? PcWire.No.Nothing; Mod.Log.Msg("DLSS 5: a PC called, but " + (why == PcWire.No.Wrong ? "with the wrong code" : why == PcWire.No.Nothing ? "the connection broke (" + e.Message + ")" : "it was refused (" + why + ")"));
                    if (why != PcWire.No.Wrong) return;
                    if (byCode) { bool many; lock (Store) { many = ++_wrong >= Tries && _key == null; if (many) { Fresh(); Save(); } } if (many) { Mod.Log.Msg("DLSS 5: too many wrong codes, here's a new one"); News(); } }
                    Thread.Sleep(1000);
                }
        }

        private static void About(PcWire.Note n)
        {
            if (n.Yes("bye")) { Mod.Log.Msg("DLSS 5: your PC forgot this Quest"); var l = _line; lock (Store) { _key = _pc = null; Fresh(); Save(); } Hang(l); return; }
            bool ready = n.Yes("ready"); string say = Short(n["say"]); if (ready == _ready && say == _say) return;
            _ready = ready; _say = say; News();
        }
        private static void Hang(PcWire.Line l) { if (l == null) return; l.Dispose(); if (_line == l) { _line = null; _ready = false; News(); } }

        // Still there? Not while a clip is on its way, that shows it too.
        private static void Ping()
        {
            if (!Monitor.TryEnter(Gate)) return;
            var l = _line;
            try { if (l != null) { About(l.Ask(new PcWire.Note("look").With("model", Model))); Interlocked.Exchange(ref _asked, Environment.TickCount64); } }
            catch (Exception e) { Mod.Log.Msg("DLSS 5: your PC is gone (" + e.Message + ")"); Hang(l); }
            finally { Monitor.Exit(Gate); }
        }

        // Which of its own addresses the headset uses at home. This only asks the system, nothing is sent.
        private static string Mine()
        {
            try { using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp); s.Connect(new IPEndPoint(IPAddress.Parse("192.0.2.1"), 9)); return ((IPEndPoint)s.LocalEndPoint).Address.ToString(); } catch { return ""; }
        }
        private static string Short(string s) { s = (s ?? "").Replace("<", "").Replace(">", "").Trim(); return s.Length > 90 ? s.Substring(0, 90) : s; }

        // ---------- one video or photo, on DLSS 5's own thread ----------

        private static T Talk<T>(Func<PcWire.Line, T> f)
        {
            lock (Gate)
            {
                var l = _line; if (l == null) throw new Lost("no connection");
                try { var r = f(l); Interlocked.Exchange(ref _asked, Environment.TickCount64); return r; }
                catch (Exception e) { Hang(l); throw new Lost(e.Message); }
            }
        }
        private static PcWire.Note Ask(PcWire.Note q) { var a = Talk(l => l.Ask(q)); if (a.Yes("bye")) { About(a); throw new Away("Your PC forgot this Quest"); } return a; }

        // null when the finished file is there, or what to tell the player. Throws Away when it has to wait for the PC. Breaks off and goes on again wherever it was:
        // the PC keeps what it has, and knows the clip again by its id.
        public static string Make(string file, string name, bool photo, string set, long room, string part, Action<string> say, Func<bool> stop, Func<bool> rec)
        {
            long size = new FileInfo(file).Length; string id = PcWire.Hex(Sha256.Hash(Encoding.UTF8.GetBytes(name + "|" + size + "|" + set))).Substring(0, 32); int broke = 0;
            var job = new PcWire.Note("job").With("id", id).With("kind", photo ? "photo" : "video").With("size", size).With("name", name).With("set", set + ",\"room\":" + room + "}");
            PcWire.Note About_(string what) => new PcWire.Note(what).With("id", id);
            string End(string why) { try { Ask(About_("drop")); } catch { } return why; }
            bool Over() { while (rec() && !stop()) { say("Paused while you record"); Thread.Sleep(500); } return stop(); } // recording needs every bit of the headset
            void Slow(int n, long since) { long ms = n * 1000L / PerSecond - (Environment.TickCount64 - since); if (ms > 0) Thread.Sleep((int)ms); }
            var buf = new byte[Piece]; File.Delete(part); var clock = Stopwatch.StartNew(); double sent = 0, made = 0;
            while (true)
                try
                {
                    if (stop()) return End("Stopped");
                    if (!File.Exists(file)) return "The file is gone";
                    var a = Ask(job); if (a["error"] != null) { if (a.Yes("again")) throw new Away(Short(a["error"])); return End(Short(a["error"])); }
                    using (var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        for (long have = a.Number("have"); have < size && !a.Yes("gone");)
                        {
                            if (Over()) return End("Stopped");
                            say($"Sending {have * 100 / size}%"); long t = Environment.TickCount64; int n = (int)Math.Min(Piece, size - have); f.Position = have;
                            for (int k = 0, x; k < n; k += x) if ((x = f.Read(buf, k, n - k)) <= 0) return End("The file is gone");
                            var put = About_("put").With("at", have).With("n", n); a = Talk(l => { l.Send(put); l.SendFile(new MemoryStream(buf, 0, n), n); return l.Get(); });
                            if (a.Yes("bye")) { About(a); throw new Away("Your PC forgot this Quest"); }
                            long to = a.Number("have"); if (to > have) broke = 0; else if (++broke > 20) return End("Your PC doesn't take it");
                            have = to; Slow(n, t);
                        }
                    if (a.Yes("gone")) { if (++broke > 20) return "Your PC keeps losing it"; continue; }
                    sent = clock.Elapsed.TotalSeconds;
                    while (true)
                    {
                        if (stop()) return End("Stopped");
                        a = Ask(About_("how")); if (a.Yes("gone") || a["state"] == "coming") break;
                        if (a["error"] != null) return End(Short(a["error"]));
                        if (a["state"] == "done") break;
                        say(a["state"] == "working" ? $"DLSS 5 is working {a.Number("at") / 10}%" : "Your PC starts with it in a moment");
                        for (int k = 0; k < (rec() ? 12 : 4) && !stop(); k++) Thread.Sleep(250);
                    }
                    if (a["state"] != "done") { if (++broke > 20) return "Your PC keeps losing it"; File.Delete(part); continue; }
                    made = clock.Elapsed.TotalSeconds; long total = a.Number("size"); if (total < 100 || total > 4000000000) return End("Your PC gave a strange answer");
                    using (var o = new FileStream(part, FileMode.OpenOrCreate, FileAccess.Write))
                    {
                        long here = Math.Min(o.Length, total); // after a broken line: the rest
                        if (Dlss5.Free(part) < total * 2 - here + 300000000) return End("Not enough space left on your headset");
                        while (here < total)
                        {
                            if (Over()) return End("Stopped");
                            say($"Getting it back {here * 100 / total}%"); long t = Environment.TickCount64; int n = (int)Math.Min(Piece, total - here), k = 0; var get = About_("get").With("from", here).With("n", n);
                            a = Talk(l => { var b = l.Ask(get); k = (int)b.Number("n"); if (k < 0 || k > n) throw new IOException("a strange piece"); if (k > 0) l.GetFile(new MemoryStream(buf, 0, k), k); return b; });
                            if (a.Yes("bye")) { About(a); throw new Away("Your PC forgot this Quest"); }
                            if (k == 0) break;
                            o.Position = here; o.Write(buf, 0, k); here += k; broke = 0; Slow(k, t);
                        }
                        o.SetLength(here); if (here == total) { Mod.Log.Msg($"DLSS 5: sent {size / 1000000f:0.0} MB in {sent:0.0} s, your PC took {made - sent:0.0} s, got {total / 1000000f:0.0} MB in {clock.Elapsed.TotalSeconds - made:0.0} s"); return End(null); }
                    }
                    if (++broke > 20) return "Your PC keeps losing it"; File.Delete(part);
                }
                catch (Lost e)
                {
                    if (stop()) return "Stopped";
                    if (++broke > 20) throw new Away("The connection to your PC keeps breaking");
                    Mod.Log.Msg("DLSS 5: the connection to your PC broke (" + e.Message + ")"); say("Looking for your PC");
                    for (int k = 0; _line == null; k++) { if (stop()) return "Stopped"; if (k == 40) throw new Away("Your PC isn't there any more. It goes on when it's back"); Thread.Sleep(500); }
                }
        }
    }
}
