using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using QuestShade;

namespace DlssRemote
{
    // One video or photo from the headset. What's there already survives closing this program or the game: both can go on where they stopped.
    internal sealed class Clip
    {
        public const int Coming = 0, Waiting = 1, Working = 2, Done = 3, Failed = 4;
        public string Id, Name, Set, Dir, Error; public bool Photo; public long Size, Have, Result; public volatile int State; public volatile float At; public volatile bool Drop;
        public string In => Path.Combine(Dir, "in"); public string Part => Path.Combine(Dir, "out.part"); public string Out => Path.Combine(Dir, "out");
    }

    // The connection to the headset. This program always calls the headset, never the other way round, so Windows has no reason to ask about its firewall.
    internal sealed class Quest
    {
        public enum Is { NoCode, Searching, Away, Here, Unknown }
        private const int MaxPiece = 16000000;
        private readonly string _home; private readonly Kit _kit; private readonly AutoResetEvent _wake = new AutoResetEvent(false), _work = new AutoResetEvent(false);
        private byte[] _me, _head, _key; private string _at = ""; private volatile PcWire.Line _line; private volatile bool _quit, _leave;
        private volatile string _code, _address; private readonly List<Clip> _clips = new List<Clip>(); private volatile Clip _now;

        public Quest(string home, Kit kit)
        {
            _home = home; _kit = kit; Load();
            new Thread(Keep) { IsBackground = true, Name = "headset" }.Start(); new Thread(Work) { IsBackground = true, Name = "clips" }.Start();
        }

        // ---------- for the window ----------

        public volatile Is State; public volatile string Say = "";      // Say: what to tell the player about the code
        public volatile bool NotFound; public volatile string Model = ""; public volatile int Count;
        public bool Paired => _key != null && State != Is.Unknown;
        public Clip Now => _now;
        public Clip Incoming { get { lock (_clips) return _clips.FirstOrDefault(c => c.State == Clip.Coming); } }
        public volatile bool KeepCopies; public static string Copies => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "QuestShade DLSS 5");
        public void SetCopies(bool on) { KeepCopies = on; Save(); }

        public void Connect(string digits, string address) { Say = ""; NotFound = false; _address = address; _code = digits; State = Is.Searching; _line?.Dispose(); _wake.Set(); }
        // The headset is told too, with the answer to the next thing it asks.
        public void Forget()
        {
            Log.Write("forgetting the headset"); _leave = _line != null; lock (this) { _key = null; _head = null; _at = ""; } Save(); State = Is.NoCode; Say = ""; NotFound = false; Model = ""; _wake.Set();
            lock (_clips) foreach (var c in _clips.ToArray()) Delete(c);
        }
        public void Quit() { _quit = true; _line?.Dispose(); for (int i = 0; i < 40 && _now != null; i++) Thread.Sleep(100); } // (the clip stays, it goes on the next time)

        // ---------- what it remembers ----------
        // The key is locked with the Windows account, so copying the file to another PC is of no use.

        private string File_ => Path.Combine(_home, "quest.dat");
        private void Load()
        {
            try
            {
                if (File.Exists(File_))
                {
                    var n = PcWire.Note.From(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(File_), null, DataProtectionScope.CurrentUser)));
                    _me = PcWire.Hex(n["me"]); _head = PcWire.Hex(n["head"]); _key = PcWire.Hex(n["key"]); _at = n["at"] ?? ""; KeepCopies = n.Yes("copies");
                }
            }
            catch (Exception e) { Log.Write("couldn't read what was saved: " + e.Message); }
            if (_me == null || _me.Length != 16) _me = PcWire.Random(16);
            if (_key == null || _key.Length != 32 || _head == null || _head.Length != 16) { _key = null; _head = null; }
            State = _key == null ? Is.NoCode : Is.Searching; Clean();
        }
        private void Save()
        {
            try
            {
                string t; lock (this) t = new PcWire.Note().With("me", PcWire.Hex(_me)).With("head", _head == null ? "" : PcWire.Hex(_head)).With("key", _key == null ? "" : PcWire.Hex(_key)).With("at", _at).With("copies", KeepCopies ? 1 : 0).ToString();
                File.WriteAllBytes(File_ + ".new", ProtectedData.Protect(Encoding.UTF8.GetBytes(t), null, DataProtectionScope.CurrentUser));
                if (File.Exists(File_)) File.Replace(File_ + ".new", File_, null); else File.Move(File_ + ".new", File_);
            }
            catch (Exception e) { Log.Write("couldn't save: " + e.Message); }
        }

        // ---------- staying connected ----------

        private void Keep()
        {
            int tries = 0;
            while (!_quit)
            {
                try
                {
                    var code = _code;
                    if (code != null) { _code = null; Pair(code, _address); tries = 0; continue; }
                    if (_key == null || State == Is.Unknown) { _wake.WaitOne(60000); continue; }
                    if (Find(tries++)) { tries = 0; continue; }
                    if (_code == null && _key != null && State != Is.Unknown) State = Is.Away;
                }
                catch (Exception e) { Log.Write("headset: " + e.GetType().Name + ": " + e.Message); }
                _wake.WaitOne(tries < 20 ? 2000 : 5000);
            }
        }

        // The headset it knows: first where it was the last time, then everywhere at home.
        private bool Find(int go)
        {
            byte[] head, key; lock (this) { head = _head; key = _key; }
            if (_at.Length > 0) { var (ip, port) = Split(_at); if (ip != null && Try(ip, port, null, head, key)) return true; }
            if (_quit || _code != null) return false;
            foreach (var s in Look(go % 15 == 1, null, 700))
                if (PcWire.Same(s.Head, head) && Try(s.Ip, s.Port, s.From, head, key)) return true;
            return false;
        }
        private bool Try(IPAddress ip, int port, IPAddress from, byte[] head, byte[] key)
        {
            var s = Open(ip, port, from, 1500); if (s == null) return false;
            try
            {
                var line = PcWire.Call(s, _me, null, key, head, out _, out _);
                string at = ip + ":" + port; if (at != _at) { _at = at; Save(); }
                Serve(line); return true;
            }
            catch (PcWire.Refused r)
            {
                s.Close(); Log.Write("the headset said no: " + r.Why);
                if (r.Why == PcWire.No.DontKnowYou || r.Why == PcWire.No.NoCodeWanted || r.Why == PcWire.No.Wrong) { State = Is.Unknown; Say = "Your Quest doesn't know this PC any more. Type the new code from it"; return true; }
                if (r.Why == PcWire.No.OtherVersion) Say = Old;
                return false;
            }
            catch (Exception e) when (e is IOException || e is SocketException || e is ObjectDisposedException) { s.Close(); return false; }
        }
        private const string Old = "Your Quest and this app don't fit together. Update QuestShade and get the newest app from the site";

        private void Pair(string code, string address)
        {
            State = Is.Searching; Say = ""; bool wrong = false, other = false; string broke = null; List<Seen> all = null;
            for (int i = 0; i < 3 && !_quit; i++) { all = Look(i > 0, address, i == 0 ? 900 : 2000); if (all.Any(x => x.WantsCode)) break; }
            Log.Write($"looking for the code's headset: {all.Count} there, {all.Count(x => x.WantsCode)} waiting for a code");
            foreach (var x in all.Where(x => x.WantsCode))
            {
                var s = Open(x.Ip, x.Port, x.From, 3000); if (s == null) { broke = "can't connect"; continue; }
                try
                {
                    var line = PcWire.Call(s, _me, code, null, x.Head, out var head, out var next);
                    lock (this) { _head = head; _key = next; _at = x.Ip + ":" + x.Port; } Save(); Log.Write("connected with the code"); _leave = false;
                    Serve(line); return;
                }
                catch (PcWire.Refused r) { s.Close(); Log.Write("the headset said no: " + r.Why); wrong |= r.Why == PcWire.No.Wrong; other |= r.Why == PcWire.No.OtherVersion; }
                catch (Exception e) when (e is IOException || e is SocketException || e is ObjectDisposedException) { s.Close(); broke = e.Message; Log.Write("pairing: " + e.Message); }
            }
            State = _key == null ? Is.NoCode : Is.Unknown;
            NotFound = !wrong && !other && broke == null && all.Count == 0;
            Say = wrong ? "That's not the code. Check the 12 digits and try again" : other ? Old : broke != null ? "Found your Quest, but it didn't answer. Try again"
                : all.Count > 0 ? "That Quest already has a PC. Press \"Forget my PC\" on its DLSS 5 page, then type the new code"
                : "Couldn't find your Quest. Is BONELAB open and the code on its DLSS 5 page? Are both in the same network?";
        }

        // ---------- where is it? ----------

        private sealed class Seen { public IPAddress Ip, From; public int Port; public byte[] Head; public bool WantsCode; }
        private struct Net { public IPAddress Me; public uint Ip, Mask; }

        // The networks this PC is in. Tunnels (VPN) are left out: a headset isn't in there.
        private static List<Net> Nets()
        {
            var l = new List<Net>();
            try
            {
                foreach (var i in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (i.OperationalStatus != OperationalStatus.Up || i.NetworkInterfaceType == NetworkInterfaceType.Loopback || i.NetworkInterfaceType == NetworkInterfaceType.Tunnel || i.NetworkInterfaceType == NetworkInterfaceType.Ppp || (int)i.NetworkInterfaceType == 53) continue;
                    if (Regex.IsMatch(i.Description + " " + i.Name, "VPN|TAP-|WireGuard|Wintun|NordLynx|Tailscale|ZeroTier", RegexOptions.IgnoreCase)) continue;
                    foreach (var u in i.GetIPProperties().UnicastAddresses)
                    {
                        if (u.Address.AddressFamily != AddressFamily.InterNetwork || u.IPv4Mask == null) continue;
                        uint ip = Num(u.Address), mask = Num(u.IPv4Mask); byte a = (byte)(ip >> 24), b = (byte)(ip >> 16);
                        if (a == 10 || a == 172 && b >= 16 && b < 32 || a == 192 && b == 168) l.Add(new Net { Me = u.Address, Ip = ip, Mask = mask });
                    }
                }
            }
            catch (Exception e) { Log.Write("networks: " + e.Message); }
            return l;
        }
        private static uint Num(IPAddress a) { var b = a.GetAddressBytes(); return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]); }
        private static IPAddress Ip(uint n) => new IPAddress(new[] { (byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n });

        // Asks who is there. Everybody at once first, and for networks that don't pass that on, each address of the home network by itself.
        private List<Seen> Look(bool each, string address, int ms)
        {
            var seen = new List<Seen>(); var socks = new Dictionary<Socket, IPAddress>(); var nonce = PcWire.Random(16); var q = PcWire.Question(nonce); var buf = new byte[256];
            void Get(int wait)
            {
                var r = new List<Socket>(socks.Keys); if (r.Count == 0) return;
                Socket.Select(r, null, null, wait * 1000);
                foreach (var s in r)
                    try
                    {
                        EndPoint from = new IPEndPoint(IPAddress.Any, 0); int n = s.ReceiveFrom(buf, ref from); var ip = ((IPEndPoint)from).Address;
                        if (PcWire.Answered(buf, n, nonce, out var head, out var wants, out var port) && !seen.Any(x => x.Ip.Equals(ip) && PcWire.Same(x.Head, head))) seen.Add(new Seen { Ip = ip, Port = port, Head = head, WantsCode = wants, From = socks[s] });
                    }
                    catch (SocketException) { }
            }
            void Send(Socket s, IPAddress to) { try { s.SendTo(q, new IPEndPoint(to, PcWire.Port)); } catch (SocketException) { } }
            try
            {
                var nets = Nets();
                foreach (var n in nets)
                    try
                    {
                        var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { EnableBroadcast = true };
                        s.IOControl(-1744830452, new byte[4], null); // or Windows complains here about every address without a headset
                        s.Bind(new IPEndPoint(n.Me, 0)); socks.Add(s, n.Me); Send(s, IPAddress.Broadcast); Send(s, Ip(n.Ip | ~n.Mask));
                    }
                    catch (SocketException e) { Log.Write("search: " + e.Message); }
                if (IPAddress.TryParse(address ?? "", out var typed)) { var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp); s.IOControl(-1744830452, new byte[4], null); s.Bind(new IPEndPoint(IPAddress.Any, 0)); socks.Add(s, null); Send(s, typed); }
                var t = Stopwatch.StartNew();
                if (each)
                    foreach (var k in socks.Where(x => x.Value != null).ToList())
                    {
                        var n = nets.First(x => x.Me.Equals(k.Value)); uint mask = n.Mask < 0xFFFFFC00 ? 0xFFFFFF00 : n.Mask, first = n.Ip & mask, last = first | ~mask; int c = 0;
                        for (uint a = first + 1; a < last; a++) { if (a == n.Ip) continue; Send(k.Key, Ip(a)); if (++c % 32 == 0) Get(5); }
                    }
                while (t.ElapsedMilliseconds < ms && !_quit) { Get(50); if (!each && seen.Count > 0 && t.ElapsedMilliseconds > 250) break; }
            }
            finally { foreach (var s in socks.Keys) s.Close(); }
            return seen;
        }

        private static (IPAddress, int) Split(string at) { int i = at.LastIndexOf(':'); return i > 0 && IPAddress.TryParse(at.Substring(0, i), out var ip) && int.TryParse(at.Substring(i + 1), out int p) ? (ip, p) : (null, 0); }
        private static Socket Open(IPAddress ip, int port, IPAddress from, int ms)
        {
            var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                // From the home network's own address, so a VPN on this PC doesn't take the call somewhere else.
                if (from == null) { uint to = Num(ip); foreach (var n in Nets()) if ((n.Ip & n.Mask) == (to & n.Mask)) { from = n.Me; break; } }
                if (from != null) s.Bind(new IPEndPoint(from, 0));
                var r = s.BeginConnect(new IPEndPoint(ip, port), null, null);
                if (r.AsyncWaitHandle.WaitOne(ms)) { s.EndConnect(r); return s; }
            }
            catch (SocketException) { }
            s.Close(); return null;
        }

        // ---------- what the headset asks for ----------

        private void Serve(PcWire.Line line)
        {
            _line = line; if (_quit) { line.Dispose(); return; }
            try
            {
                line.Patience = 40000; line.Send(About("hi")); State = Is.Here; Say = ""; NotFound = false; Log.Write("the headset is here");
                while (!_quit)
                {
                    var q = line.Get();
                    if (_leave) { if (q.What == "put") line.GetFile(Stream.Null, q.Number("n")); line.Send(new PcWire.Note("bye").With("bye", 1)); Thread.Sleep(200); return; }
                    switch (q.What)
                    {
                        case "look": if (q["model"] != null) Model = Clean(q["model"], 30); line.Send(About("here")); break;
                        case "job": line.Send(Job(q)); break;
                        case "put": Put(line, q); break;
                        case "how": line.Send(How(q["id"])); break;
                        case "get": Get(line, q); break;
                        case "drop": { var c = One(q["id"]); if (c != null) Delete(c); line.Send(new PcWire.Note("ok")); break; }
                        case "bye": Log.Write("the headset said goodbye"); line.Send(new PcWire.Note("ok")); lock (this) { _key = null; _head = null; _at = ""; } lock (_clips) foreach (var x in _clips.ToArray()) Delete(x); Save(); Say = "Your Quest forgot this PC. Type its new code to connect again"; return;
                        default: line.Send(new PcWire.Note("what")); break;
                    }
                }
            }
            catch (Exception e) when (e is IOException || e is SocketException || e is ObjectDisposedException) { if (!_quit) Log.Write("the headset is gone (" + e.Message + ")"); }
            finally { _line = null; line.Dispose(); _leave = false; if (_code == null) State = _key == null ? Is.NoCode : Is.Searching; }
        }

        private PcWire.Note About(string what) => new PcWire.Note(what).With("app", Program.Version).With("ready", _kit.Ready ? 1 : 0).With("big", _kit.HasBigger ? 1 : 0)
            .With("say", _kit.Ready ? "" : _kit.Busy != null ? "DLSS 5 is being installed on your PC" : !_kit.Installed ? "Press Install DLSS 5 package in the app on your PC" : "NVIDIA's DLSS 5 file is missing. See the app on your PC");
        private static PcWire.Note Bad(string why, bool again) => new PcWire.Note("no").With("error", why).With("again", again ? 1 : 0);

        private Clip One(string id) { lock (_clips) return _clips.FirstOrDefault(c => c.Id == id); }

        private PcWire.Note Job(PcWire.Note q)
        {
            string id = q["id"]; long size = q.Number("size"); bool photo = q["kind"] == "photo";
            if (id == null || !Regex.IsMatch(id, "^[0-9a-f]{32}$") || size < 100 || size > (photo ? 60000000 : 4000000000)) return Bad("That file is too big", false);
            var c = One(id);
            if (c == null)
            {
                if (!_kit.Ready) return Bad(About("no")["say"], true);
                var set = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(q["set"] ?? "{}") ?? new Dictionary<string, object>();
                c = new Clip { Id = id, Photo = photo, Size = size, Name = Clean(q["name"], 90), Set = new JavaScriptSerializer().Serialize(set), Dir = Path.Combine(_home, "clips", id) };
                if (c.Name.Length == 0) c.Name = photo ? "photo" : "video";
                if (Kit.Free(_home) < size + 4000000000) return Bad("Your PC's drive is almost full", true);
                Directory.CreateDirectory(c.Dir); var was = new FileInfo(c.In); c.Have = was.Exists && was.Length <= size ? was.Length : 0;
                if (c.Have == 0) File.Delete(c.In);
                lock (_clips) { foreach (var o in _clips.Where(o => o.State == Clip.Coming).ToArray()) Delete(o); _clips.Add(c); } // (it only ever sends one at a time)
                Log.Write($"{(photo ? "photo" : "video")} {c.Name}, {size / 1e6:0.0} MB" + (c.Have > 0 ? $", {c.Have / 1e6:0.0} MB of it are here already" : ""));
                if (File.Exists(c.Out)) { c.Have = size; c.Result = new FileInfo(c.Out).Length; c.State = Clip.Done; }
                else if (c.Have == size) { c.State = Clip.Waiting; _work.Set(); }
            }
            else if (c.State == Clip.Failed) { c.Error = null; c.At = 0; c.State = c.Have == c.Size ? Clip.Waiting : Clip.Coming; _work.Set(); }
            return new PcWire.Note("ok").With("have", c.Have);
        }

        private void Put(PcWire.Line line, PcWire.Note q)
        {
            long at = q.Number("at"), n = q.Number("n"); if (n < 1 || n > MaxPiece) throw new IOException("a strange piece");
            var c = One(q["id"]);
            if (c == null || c.State != Clip.Coming || at != c.Have || at + n > c.Size) line.GetFile(Stream.Null, n);
            else
            {
                using (var f = new FileStream(c.In, FileMode.OpenOrCreate, FileAccess.Write)) { f.Position = at; line.GetFile(f, n); f.SetLength(at + n); }
                c.Have = at + n; if (c.Have == c.Size) { c.State = Clip.Waiting; _work.Set(); }
            }
            line.Send(c == null ? Gone() : new PcWire.Note("ok").With("have", c.Have));
        }
        private static PcWire.Note Gone() => new PcWire.Note("gone").With("gone", 1);

        private PcWire.Note How(string id)
        {
            var c = One(id); if (c == null) return Gone(); int s = c.State;
            if (s == Clip.Failed) return Bad(c.Error ?? "It didn't work", false);
            return new PcWire.Note("ok").With("state", s == Clip.Coming ? "coming" : s == Clip.Waiting ? "waiting" : s == Clip.Working ? "working" : "done").With("at", (int)(c.At * 1000)).With("size", c.Result).With("have", c.Have);
        }

        private void Get(PcWire.Line line, PcWire.Note q)
        {
            var c = One(q["id"]); if (c == null || c.State != Clip.Done) { line.Send(Gone()); return; }
            using (var f = new FileStream(c.Out, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
            {
                long from = q.Number("from"), n = Math.Min(q.Number("n"), Math.Min(MaxPiece, f.Length - from)); if (from < 0 || n < 1) { line.Send(Gone()); return; }
                f.Position = from; line.Send(new PcWire.Note("ok").With("n", n)); line.SendFile(f, n);
            }
        }

        // ---------- the work, one after the other ----------

        private void Work()
        {
            while (!_quit)
            {
                Clip c; lock (_clips) c = _clips.FirstOrDefault(x => x.State == Clip.Waiting);
                if (c == null || !_kit.Ready) { _work.WaitOne(1000); continue; }
                var t = Stopwatch.StartNew(); c.State = Clip.Working; _now = c; string bad;
                try
                {
                    File.Delete(c.Part); bad = _kit.Make(c.In, c.Photo, c.Set, c.Part, k => c.At = k, () => c.Drop || _quit);
                    if (bad == null && !c.Drop) { File.Delete(c.Out); File.Move(c.Part, c.Out); c.Result = new FileInfo(c.Out).Length; }
                }
                catch (Exception e) { Log.Write("clip: " + e); bad = "Something went wrong on your PC. Its log says more"; }
                if (c.Drop) { _now = null; Log.Write("stopped: " + c.Name); Remove(c); continue; }
                if (_quit) { _now = null; return; }
                if (bad == null) { Log.Write($"done: {c.Name}, {c.Result / 1e6:0.0} MB in {t.Elapsed.TotalSeconds:0} s"); Count++; if (KeepCopies) Copy(c); c.At = 1; c.State = Clip.Done; }
                else { Log.Write("failed: " + c.Name + ": " + bad); c.Error = bad; c.State = Clip.Failed; }
                _now = null;
            }
        }
        private static void Copy(Clip c)
        {
            try
            {
                Directory.CreateDirectory(Copies); string ext = c.Photo ? ".png" : ".mp4", to = Path.Combine(Copies, c.Name + ext); for (int i = 2; File.Exists(to); i++) to = Path.Combine(Copies, c.Name + " " + i + ext);
                File.Copy(c.Out, to + ".part"); File.Move(to + ".part", to);
            }
            catch (Exception e) { Log.Write("couldn't keep a copy: " + e.Message); }
        }

        private void Delete(Clip c) { c.Drop = true; if (_now != c) Remove(c); } // (the one being worked on is stopped first, see Work)
        private void Remove(Clip c) { lock (_clips) _clips.Remove(c); try { if (Directory.Exists(c.Dir)) Directory.Delete(c.Dir, true); } catch (Exception e) { Log.Write("cleaning up: " + e.Message); } }
        // Clips nobody came back for.
        private void Clean() { try { foreach (var d in Directory.GetDirectories(Path.Combine(_home, "clips"))) if (Directory.GetFiles(d).Select(File.GetLastWriteTimeUtc).DefaultIfEmpty(DateTime.MinValue).Max() < DateTime.UtcNow.AddDays(-2)) Directory.Delete(d, true); } catch { } }
        private static string Clean(string s, int most) { s = Regex.Replace(s ?? "", @"[^A-Za-z0-9 _.\-]", "").Trim(' ', '.'); return s.Length > most ? s.Substring(0, most) : s; }
    }
}
