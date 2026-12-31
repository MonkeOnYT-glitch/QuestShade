using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using UnityEngine;

namespace QuestShade
{
    // DLSS 5 on finished videos and photos. A Quest can't run it, so they go to a PC with an RTX card (dlss5/ in the repository), and come
    // back as a second video or photo in the gallery. Off by default. While it's off, nothing here runs and nothing is ever sent.
    // Turning it on also turns on sending every new one by itself, and the page says so above the switch.
    // The sending happens on its own thread with plain .NET: no Unity or game calls allowed in there.
    internal static class Dlss5
    {
        public enum Look { Normal, Realistic, Faithful, Natural, Strong, Extreme }
        // strength, light, detail, skin (the same numbers the server uses for each look)
        public static readonly float[][] Looks = { new[] { 1f, 1f, 1f, 1f }, new[] { 0.7f, 0.9f, 0.4f, 0.8f }, new[] { 0.7f, 0.75f, 0.75f, 1f }, new[] { 1f, 1f, 1f, 1f }, new[] { 1f, 1.4f, 1.5f, 1f }, new[] { 1f, 2f, 2f, 1.5f } };

        private const string Server = "https://questshade-dlss5.questshade.workers.dev/v1";
        private const int MaxSeconds = 30 * 60, MaxWaiting = 10;
        private static int AtOnce => Plat.PC ? 1 : 5; // on PC it's your own graphics card, one after the other
        private static readonly int[] Again = { 1, 3, 5, 10, 10 };
        private const int LaterMinutes = 3;

        private class Stop : Exception { public Stop(string m) : base(m) { } }
        private class Later : Stop { public Later(string m) : base(m) { } }     // might work in a few minutes
        private sealed class Used : Later { public Used() : base(UsedText(false)) { } }     // all of today's free Cloudflare usage is gone
        private sealed class Item { public string File, Name, Normal; public bool Copy, Photo, TooLong, Auto, Later, Done; public int Sent, Tries; public long NotBefore, Scene; public volatile bool Cancel; public volatile string Long = "", Short = ""; }

        private static Config _cfg;
        public const string PcDown = "MonkeOnYT's PC is down right now. Check back later.";
        // The PC that does the work is off, or doesn't answer. Asked again while the menu page is open, and noticed when sending.
        public static bool Down { get; private set; }
        // The relay is free up to a number of requests a day, for everybody together. Until when it's used up (UTC), 0 = it isn't.
        private static long _usedUntil, _usedAsk, _usedTold;
        public static bool UsedUp => DateTime.UtcNow.Ticks < Interlocked.Read(ref _usedUntil);
        // Down or used up: what is sent now has to wait.
        public static bool Waits => Plat.Quest && (Down || UsedUp);
        private static string UsedText(bool left)
        {
            var at = new DateTime(Interlocked.Read(ref _usedUntil), DateTimeKind.Utc); var t = at - DateTime.UtcNow; if (t < TimeSpan.Zero) t = TimeSpan.Zero;
            string s = "Cloudflare usage hit. It will reset at " + at.ToLocalTime().ToString("h:mm tt", System.Globalization.CultureInfo.InvariantCulture);
            return left ? s + (t.TotalHours >= 1 ? $" (in {(int)t.TotalHours} h {t.Minutes} min)" : $" (in {t.Minutes + 1} min)") : s;
        }
        // True if this answer means "used up". Cloudflare's own page has no JSON in it: then it's until midnight UTC.
        private static bool IsUsed(int code, string text)
        {
            double left = Number(text, "full"); if (!(left > 0) && !(code == 429 && Field(text, "error") == null)) return false;
            var at = left > 0 ? DateTime.UtcNow.AddSeconds(Math.Min(left, 86400)) : DateTime.UtcNow.Date.AddDays(1);
            Interlocked.Exchange(ref _usedUntil, at.AddSeconds(30).Ticks / 600000000 * 600000000); Interlocked.Exchange(ref _usedAsk, Environment.TickCount64 + 5 * 60000L); Down = false;
            return true;
        }
        // Not everybody in the same second.
        private static long NextTry() => Environment.TickCount64 + (UsedUp ? (long)(new DateTime(Interlocked.Read(ref _usedUntil), DateTimeKind.Utc) - DateTime.UtcNow).TotalMilliseconds + new System.Random().Next(20000, 240000) : LaterMinutes * 60000L);
        private static volatile bool _recording, _on, _auto, _tooLong, _asking;
        private static volatile string _status = Nothing, _info = "";
        private const string Nothing = "Record a video or take a photo first";
        private static readonly object Gate = new object();
        private static readonly System.Collections.Generic.List<Item> Files = new System.Collections.Generic.List<Item>(), Queue = new System.Collections.Generic.List<Item>();
        private static readonly System.Collections.Generic.List<Item> Active = new System.Collections.Generic.List<Item>(); // on their way right now, each on its own thread
        private static Item _video, _photo; private static int _copies; private static volatile int _queued, _active;
        [ThreadStatic] private static Item _me;     // on a sending thread: the one it is busy with
        private const int Lanes = 4; // pieces on their way at the same time, for all of them together: one alone only gets a third of the speed
        private static readonly SemaphoreSlim Wire = new SemaphoreSlim(Lanes, Lanes);
        private static readonly System.Collections.Concurrent.ConcurrentBag<byte[]> Bufs = new System.Collections.Concurrent.ConcurrentBag<byte[]>(); // one per lane, kept while something is on its way
        private static HttpClient _http;

        public static bool Busy => _active > 0;
        public static string Status
        {
            get
            {
                if (_active == 0) return _status;
                lock (Gate)
                {
                    if (Active.Count == 0) return _status;
                    if (Active.Count == 1) return Active[0].Long;
                    var s = new StringBuilder();
                    for (int k = 0; k < Active.Count; k++) s.Append(k > 0 ? ", " : "").Append(k + 1).Append(": ").Append(Active[k].Short);
                    return s.ToString();
                }
            }
        }
        private static bool Stopped => _me != null && _me.Cancel;
        private static void Say(string full, string brief) { if (_me != null && !_me.Cancel) { _me.Long = full; _me.Short = brief; } }
        public static string Info => Plat.PC ? DlssLocal.State : UsedUp ? UsedText(true) : _info;     // what the server says about itself: on or off, and how much it has done

        public static void Init(Config cfg) { _cfg = cfg; _on = cfg.Dlss; _auto = cfg.DlssAuto; if (_on) LoadLater(); else try { File.Delete(LaterList); } catch { } }

        // Left over from a game that closed half way.
        public static void Clean(string folder)
        {
            var keep = new System.Collections.Generic.HashSet<string>(); lock (Gate) foreach (var i in Files) keep.Add(Path.GetFileName(i.File));
            try { foreach (var p in new[] { "*.dlss5", "*.dlss5part", "*.dlss5scene" }) foreach (var f in Directory.GetFiles(folder, p)) if (!keep.Contains(Path.GetFileName(f))) File.Delete(f); } catch { }
        }

        // ---------- queue for later: these wait for the PC however long it takes, also after closing the game ----------

        private static string LaterList => Path.Combine(Config.Root, "dlss5-later.txt");
        private static void SaveLater()     // inside the lock
        {
            try
            {
                var s = new StringBuilder();
                foreach (var i in Files) if (i.Later) s.Append(i.Photo ? "photo" : "video").Append('|').Append(i.Copy ? 1 : 0).Append('|').Append(i.Sent).Append(':').Append(i.Scene).Append('|').Append(i.Name.Replace("|", "")).Append('|').Append(i.File).Append('|').Append(i.Normal).Append('\n');
                if (s.Length > 0) File.WriteAllText(LaterList, s.ToString()); else if (File.Exists(LaterList)) File.Delete(LaterList);
            }
            catch (Exception e) { Mod.Log.Warning("DLSS 5: couldn't save the queue: " + e.Message); }
        }
        private static void LoadLater()
        {
            try
            {
                if (!File.Exists(LaterList)) return;
                lock (Gate)
                {
                    foreach (var l in File.ReadAllLines(LaterList))
                    {
                        var p = l.Split(new[] { '|' }, 6);
                        if (p.Length < 5 || !File.Exists(p[4]) || Queue.Count >= MaxWaiting) continue;
                        var q = p[2].Split(':'); int.TryParse(q[0], out int sent); long scene = 0; if (q.Length > 1) long.TryParse(q[1], out scene);
                        var i = new Item { Photo = p[0] == "photo", Copy = p[1] == "1", Sent = sent, Scene = scene, Tries = sent > 0 ? 1 : 0, Name = p[3], File = p[4], Normal = p.Length > 5 && p[5].Length > 0 ? p[5] : null, Later = true, NotBefore = Environment.TickCount64 + 20000 };
                        Files.Add(i); Queue.Add(i);
                    }
                    _queued = Queue.Count; SaveLater();
                    if (_queued > 0) { _status = Waiting(_queued); Mod.Log.Msg($"DLSS 5: {_queued} from last time still waiting for the PC"); }
                }
            }
            catch (Exception e) { Mod.Log.Warning("DLSS 5: couldn't read the queue: " + e.Message); }
        }
        private static string Waiting(int n) => (n == 1 ? "1 is queued. It sends itself " : n + " are queued. They send themselves ") + (UsedUp ? "after the reset" : "when the PC is back");

        // Main thread, the "Queue for later" button. Returns what to tell the player.
        public static string QueueLater()
        {
            if (!Go) return null;
            lock (Gate)
            {
                foreach (var i in new[] { _video, _photo })
                    if (i != null && !i.Done && !i.TooLong && !Active.Contains(i) && !Queue.Contains(i) && Queue.Count < MaxWaiting && File.Exists(i.File)) Queue.Add(i);
                int n = 0; long at = NextTry();
                foreach (var i in Queue)
                {
                    n++; if (i.Later) continue;
                    i.Later = true; if (i.Sent > 0 && i.Tries == 0) i.Tries = 1; i.NotBefore = at;
                    // A name of its own: the short ones are used again after a restart.
                    if (i.Copy) try { var to = Path.Combine(Path.GetDirectoryName(i.File), "later-" + DateTime.UtcNow.Ticks + "-" + ++_copies + ".dlss5"); File.Move(i.File, to); i.File = to; } catch { }
                }
                _queued = Queue.Count; SaveLater();
                if (n == 0) return Active.Count > 0 ? "That one is already on its way" : "Nothing to queue. Record a video or take a photo first";
                return _status = Waiting(n);
            }
        }
        private static void Back()     // it answers again: don't wait any longer
        {
            Down = false; int n = 0;
            lock (Gate) foreach (var i in Queue) if (i.Later && i.NotBefore > 0) { i.NotBefore = 0; n++; }
            if (n > 0) Mod.Log.Msg("DLSS 5: the PC is back, sending what was queued");
        }

        private static bool Go => _on && !Bans.Online;
        public static void Switch(bool on)
        {
            _on = on; _cfg.Dlss = on; _cfg.SaveMenuSettings(); _info = "";
            if (on) { Auto(true); _status = Nothing; return; }
            Cancel();
            lock (Gate) { _video = _photo = null; Sweep(); }
        }
        public static void Auto(bool on) { _auto = on; _cfg.DlssAuto = on; _cfg.SaveMenuSettings(); }
        public static void Cancel()
        {
            lock (Gate)
            {
                foreach (var i in Queue) i.Later = false;
                Queue.Clear(); _queued = 0;
                foreach (var i in Active) { i.Cancel = true; i.Later = false; i.Long = "Stopping"; i.Short = "stopping"; }
                Sweep(); SaveLater();
            }
            _status = Nothing;
        }

        // Main thread, when a recording ends.
        public static void Recorded(float seconds) => _tooLong = seconds > MaxSeconds;

        // Photo saver's thread: the normal video is in the gallery already and stays there. This is about the file it was copied from. True = kept here, don't delete it.
        public static bool Keep(string file, bool copy)
        {
            bool kept = copy;
            if (Plat.PC && Go && !copy)     // a copy to work with, so the 3D data never ends up in the player's own video
                try { string to; lock (Gate) to = Copy(); File.Copy(file, to, true); SceneData.Same(file, to); _keptName = Path.GetFileNameWithoutExtension(file); file = to; copy = true; }
                catch (Exception e) { Mod.Log.Warning("DLSS 5: couldn't copy the video: " + e.Message); }
            long scene = SceneData.Attach(file, Go && copy);     // only ever on our own copy, never on the video in the gallery
            if (!Go) return false;
            try
            {
                string name = _keptName ?? Path.GetFileNameWithoutExtension(file); _keptName = null;
                lock (Gate)
                {
                    if (copy && kept) { var to = Copy(); File.Move(file, to, true); file = to; }
                    Add(new Item { File = file, Name = name, Copy = copy, TooLong = _tooLong, Scene = scene });
                }
                return kept;
            }
            catch (Exception e) { Mod.Log.Warning("DLSS 5: couldn't keep the video for sending: " + e.Message); return false; }
        }

        // Photo saver's thread too. normal = where the normal photo is in the gallery
        public static void KeepPhoto(string name, byte[] png, byte[] scene = null, string normal = null)
        {
            if (!Go) return;
            try
            {
                lock (Gate)
                {
                    var to = Copy(); File.WriteAllBytes(to, png);
                    if (scene != null) { SceneData.Size(scene.Length).CopyTo(scene, 0); using var o = new FileStream(to, FileMode.Append, FileAccess.Write); o.Write(scene, 0, scene.Length); }
                    Add(new Item { File = to, Name = Path.GetFileNameWithoutExtension(name), Normal = normal, Copy = true, Photo = true, Scene = scene?.Length ?? 0 });
                }
            }
            catch (Exception e) { Mod.Log.Warning("DLSS 5: couldn't keep the photo for sending: " + e.Message); }
        }

        [ThreadStatic] private static string _keptName;
        private static string Copy() => Path.Combine(PhotoSaver.TempFolder, ++_copies + ".dlss5");
        private static void Add(Item i)
        {
            Files.Add(i); if (i.Photo) _photo = i; else _video = i;
            if (_auto && !i.TooLong && Queue.Count < MaxWaiting) { i.Auto = true; Queue.Add(i); _queued = Queue.Count; }
            else if (_active == 0) _status = i.TooLong ? $"Your last video is over {MaxSeconds / 60} minutes, that's too long" : i.Photo ? "Your last photo is ready to send" : "Your last video is ready to send";
            Sweep();
        }
        // Only the last video, the last photo and what is still on its way are kept.
        private static void Sweep()
        {
            for (int k = Files.Count - 1; k >= 0; k--)
            {
                var i = Files[k]; if (i == _video || i == _photo || Active.Contains(i) || Queue.Contains(i)) continue;
                Files.RemoveAt(k); if (i.Copy) try { File.Delete(i.File); } catch { }
            }
        }

        // Main thread, every frame: just three checks.
        public static void Tick(bool recording)
        {
            _recording = recording;
            if (_queued == 0 || _active >= AtOnce || recording || Bans.Online) return;
            Item i;
            lock (Gate)
            {
                if (Queue.Count == 0) return;
                long now = Environment.TickCount64; int k = 0; while (k < Queue.Count && Queue[k].NotBefore > now) k++;
                if (k == Queue.Count) return;
                i = Queue[k]; Queue.RemoveAt(k); _queued = Queue.Count;
                i.Cancel = false; i.Long = Plat.PC ? "Starting DLSS 5" : "Connecting to the server"; i.Short = Plat.PC ? "starting" : "connecting";
                Active.Add(i); _active = Active.Count;
            }
            Start(i);
        }

        // Main thread. Returns what to tell the player, or null.
        public static string Send(bool photo)
        {
            if (!Go) return null;
            lock (Gate)
            {
                var i = photo ? _photo : _video;
                if (i == null || !File.Exists(i.File)) return photo ? "Take a photo first" : "Record a video first";
                if (i.TooLong) return $"That video is too long. DLSS 5 takes up to {MaxSeconds / 60} minutes";
                if (Queue.Contains(i) && i.NotBefore > Environment.TickCount64) { i.NotBefore = 0; return null; }     // it was waiting for the server, go now
                if (Active.Contains(i) || Queue.Contains(i)) return "That one is already on its way";
                if (Queue.Count >= MaxWaiting) return "Too many are waiting already";
                i.Auto = false; i.Tries = 0; i.NotBefore = 0; Queue.Add(i); _queued = Queue.Count;
                return _active >= AtOnce ? "It goes next" : null;
            }
        }

        private static void Start(Item i)
        {
            var c = _cfg; var ci = System.Globalization.CultureInfo.InvariantCulture;
            // Up to 100% is how much of DLSS 5 gets mixed in. That can't go above all of it, so past 100% its light and detail are turned up instead.
            float more = Mathf.Max(1f, c.DlssStrength);
            string set = string.Format(ci, "{{\"look\":\"{0}\",\"passes\":{1},\"intensity\":{2:0.##},\"light\":{3:0.##},\"detail\":{4:0.##},\"skin\":{5:0.##},\"lossless\":{6},\"colours\":{7:0.##},\"faces\":{8}",
                                       (Look)Mathf.Clamp((int)c.DlssLook, 0, Looks.Length - 1), c.DlssPasses, Mathf.Min(1f, c.DlssStrength), Mathf.Min(3f, c.DlssLight * more), Mathf.Min(3f, c.DlssDetail * more), Mathf.Min(3f, c.DlssSkin * more), c.DlssLossless ? "true" : "false", c.DlssColours, c.DlssKeepFaces ? "true" : "false");
            if (i.Scene > 0) set += ",\"scene\":" + i.Scene;     // that many bytes at the end are its 3D data
            // Named after the normal one, so the two sit next to each other. Sent again with other settings = a third file, nothing is ever replaced.
            if (i.Tries == 0) i.Sent++; string name = i.Name + "-DLSS5" + (i.Sent > 1 ? "-" + i.Sent : "") + (i.Photo ? ".png" : ".mp4"), folder = i.Photo ? PhotoSaver.TempFolder : PhotoSaver.RecordFolder;
            new Thread(() => Work(i, set, Path.Combine(folder, name))) { IsBackground = true, Name = "QuestShade DLSS 5", Priority = System.Threading.ThreadPriority.BelowNormal }.Start();
        }

        // Menu, while its page is open and DLSS 5 is on: is the server there, and how much has it done?
        public static void AskInfo()
        {
            if (Plat.PC) return;
            if (!Go || _asking || (UsedUp && Environment.TickCount64 < Interlocked.Read(ref _usedAsk))) return;
            _asking = true;
            new Thread(() =>
            {
                try
                {
                    using var late = new CancellationTokenSource(15000);
                    using var a = Http.GetAsync(Server + "/status", late.Token).GetAwaiter().GetResult();
                    string t = a.Content.ReadAsStringAsync().GetAwaiter().GetResult();
                    if (IsUsed((int)a.StatusCode, t)) return;
                    Interlocked.Exchange(ref _usedUntil, 0);
                    if ((int)a.StatusCode == 200 && t.Contains("\"on\":true")) { _info = $"Server is on. {Count(t, "video")} and {Count(t, "photo")} done so far"; Back(); }
                    else { _info = PcDown; Down = true; }
                }
                catch (OperationCanceledException) { _info = PcDown; Down = true; }     // no answer in 15 seconds
                catch { _info = "Can't reach the server. Check your internet"; Down = false; }
                finally { _asking = false; }
            }) { IsBackground = true, Name = "QuestShade DLSS 5 status" }.Start();
        }
        private static string Count(string t, string what) { var n = (long)Number(t, what + "s"); return n.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " " + what + (n == 1 ? "" : "s"); }

        // ---------- the sending thread ----------

        private static void Work(Item item, string set, string result)
        {
            string part = result + ".dlss5part"; _me = item;
            try
            {
                // The finished file is in two places for a moment while the gallery takes it over.
                long room = long.MaxValue; try { room = new DriveInfo(Path.GetDirectoryName(part)).AvailableFreeSpace / 2 - 300000000; } catch { }
                if (room < 50000000) throw new Stop(Plat.PC ? "Not enough space left on that drive" : "Not enough space left on your headset");
                set += ",\"room\":" + Math.Min(room, 3600000000) + "}";
                if (Plat.PC)
                {
                    Mod.Log.Msg($"DLSS 5: working on a {(item.Photo ? "photo" : "video")} on this PC, settings {set}");
                    string no = DlssLocal.Make(item.File, item.Photo, set, part, Say, () => Stopped); if (no != null) throw new Stop(no);
                }
                else
                {
                Mod.Log.Msg($"DLSS 5: sending a {(item.Photo ? "photo" : "video")} to the server, settings {set}");
                using (var f = new FileStream(item.File, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    for (int go = 1; ; go++)
                    {
                        // The server forgets a video it hears nothing about (headset taken off, long recording): start over, but not forever.
                        if (Once(f, item.Photo, set, part)) break;
                        if (go == 3) throw new Later("The connection kept dropping. Try again later");
                        Mod.Log.Msg("DLSS 5: the server lost track of it, sending it again");
                    }
                }
                Mod.Log.Msg($"DLSS 5: the finished {(item.Photo ? "photo" : "video")} is {(Plat.PC ? "done" : "back")} ({new FileInfo(part).Length / 1000000f:0.0} MB)");
                bool alone = false;
                if (item.Photo) { var png = File.ReadAllBytes(part); PhotoSaver.PublishPhoto(Path.GetFileName(result), png); File.Delete(part); alone = _cfg.DlssDeletePhoto && DeleteNormal(item, png); }
                else { File.Move(part, result, true); PhotoSaver.PublishVideo(result, false); }
                lock (Gate) { item.Done = true; item.Later = false; SaveLater(); }
                Down = false; string at = Plat.PC ? "saved" : "in your gallery"; _status = alone ? $"Done, it's {at}. The normal photo is deleted" : $"Done, it's {at} next to the normal one"; Mod.Log.Msg("DLSS 5: saved as " + Path.GetFileName(result));
            }
            catch (Exception e)
            {
                try { File.Delete(part); } catch { }
                bool ours = e is Stop; string say = ours ? e.Message : Plat.PC ? "Something went wrong (see the log)" : "Couldn't reach the server. Check your internet"; bool again = false;
                // One that went by itself also tries again by itself: after 1, 3, 5, 10 and 10 minutes.
                if (item.Later && (!ours || e is Later))
                    lock (Gate)
                    {
                        if (Go && !item.Cancel)
                        {
                            again = true; item.Tries++; item.NotBefore = NextTry();
                            Queue.Add(item); _queued = Queue.Count; say = e is Used ? e.Message + ". Yours sends itself after that" : Waiting(_queued); SaveLater();
                        }
                    }
                else if (item.Auto && e is Used)
                    lock (Gate)
                    {
                        if (Go && _auto && !item.Cancel) { again = true; item.Tries = Math.Max(1, item.Tries); item.NotBefore = NextTry(); Queue.Add(item); _queued = Queue.Count; say += ". Yours sends itself after that"; }
                    }
                else if (item.Auto && (!ours || e is Later) && item.Tries < Again.Length)
                    lock (Gate)
                        if (Go && _auto && !item.Cancel)
                        {
                            again = true; int min = Again[item.Tries++]; item.NotBefore = Environment.TickCount64 + min * 60000L;
                            Queue.Add(item); _queued = Queue.Count; say = (ours ? "The server can't take it right now" : "Couldn't reach the server") + $". Trying again in {min} min";
                        }
                if (!again && item.Later) lock (Gate) { item.Later = false; SaveLater(); }
                _status = say;
                if (ours) Mod.Log.Msg("DLSS 5: " + e.Message); else Mod.Log.Warning("DLSS 5: " + e.GetType().Name + ": " + e.Message + (e.InnerException != null ? " / " + e.InnerException.Message : ""));
                if (e is Used) { long u = Interlocked.Read(ref _usedUntil); if (Interlocked.Exchange(ref _usedTold, u) != u || !again) PhotoSaver.Toast("DLSS 5: " + say); }
                else if (!item.Cancel && !again && !(item.Auto && item.Photo)) PhotoSaver.Toast("DLSS 5: " + say);
            }
            finally { lock (Gate) { Active.Remove(item); Sweep(); _active = Active.Count; if (_active == 0) Bufs.Clear(); } }
        }

        // Only if the player wants it, only this one photo, and only once the DLSS 5 one is saved, whole and not smaller. Never throws.
        private static bool DeleteNormal(Item item, byte[] done)
        {
            if (item.Normal == null) return false;
            try
            {
                var normal = new byte[24]; using (var f = new FileStream(item.File, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) if (f.Read(normal, 0, 24) < 24) return false;
                bool whole = done.Length > 60 && Encoding.ASCII.GetString(done, 1, 3) == "PNG" && Encoding.ASCII.GetString(done, done.Length - 8, 4) == "IEND";
                if (!whole || Pixels(done) < Pixels(normal)) { Mod.Log.Msg("DLSS 5: kept the normal photo, the DLSS 5 one is smaller"); return false; }
                if (!PhotoSaver.DeletePhoto(item.Normal, item.Name + ".png")) { Mod.Log.Msg("DLSS 5: the normal photo wasn't there to delete"); return false; }
                item.Normal = null; Mod.Log.Msg("DLSS 5: deleted the normal photo " + item.Name + ".png"); return true;
            }
            catch (Exception e) { Mod.Log.Warning("DLSS 5: couldn't delete the normal photo, it's still there (" + e.Message + ")"); return false; }
        }
        private static long Pixels(byte[] png) => (long)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16)) * System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20));

        private static bool Once(FileStream f, bool photo, string set, string part)
        {
            long size = f.Length; string job = null; bool over = false; int asked = 0;
            try
            {
                var (code, text) = Ask(HttpMethod.Post, "/jobs", Encoding.UTF8.GetBytes("{\"size\":" + size + ",\"kind\":\"" + (photo ? "photo" : "video") + "\",\"settings\":" + set + "}"), -1);
                if (code != 200) throw Refused(code, text);
                job = Field(text, "id"); int piece = (int)Number(text, "piece"), wide = Math.Max(1, Math.Min(Lanes, (int)Number(text, "wide"))), many = Math.Max(1, Math.Min(8, (int)Number(text, "many"))); var clock = System.Diagnostics.Stopwatch.StartNew();
                if (job == null || !Regex.IsMatch(job, "^[0-9a-f]{32}$") || piece < 1 || piece > 8000000) throw new Stop("The server gave a strange answer");

                long sent = 0;
                code = Pieces(job, wide, 0, (size + piece - 1) / piece, piece, (n, buf) =>
                {
                    int want = (int)Math.Min(piece, size - n * piece), got = 0;
                    lock (f) { f.Position = n * piece; while (got < want) { int r = f.Read(buf, got, want - got); if (r <= 0) throw new Stop("The file is gone"); got += r; } }
                    var (c, t) = Ask(HttpMethod.Put, "/jobs/" + job + "/" + n, buf, want);
                    if (c != 200 && c != 404) throw Refused(c, t);
                    if (c == 200) { long at = Interlocked.Add(ref sent, want) * 100 / size; Say($"Sending {at}%", $"sending {at}%"); }
                    return c;
                });
                if (code == 404) return false;
                double up = clock.Elapsed.TotalSeconds, down = 0; long next = 1; // the first piece comes last, see below
                using (new FileStream(part, FileMode.Create, FileAccess.Write)) { }

                while (true)
                {
                    if (Stopped) throw new Stop("Stopped");
                    (code, text) = Ask(HttpMethod.Get, "/jobs/" + job, null, 0);
                    if (code == 404) return false;
                    if (code != 200) throw Refused(code, text);
                    string state = Field(text, "state");
                    if (state == "done") break;
                    if (state == "failed") throw Refused(200, text);
                    if (state == "waiting") { int ahead = (int)Number(text, "ahead"); Say(ahead > 0 ? $"Waiting, {ahead} in front of you" : "Next in line", "waiting"); }
                    else { int at = (int)(Number(text, "at") * 100); Say($"DLSS 5 is working {at}%", $"working {at}%"); }
                    // What is finished already comes back while the rest is still being made. Only the first piece changes until the end.
                    long ready = state == "working" && !photo && !_recording ? (long)Number(text, "ready") : 0; int size1 = (int)Number(text, "piece");
                    if (ready >= next && size1 > 0 && size1 <= 8000000 && ready * size1 < 4000000000 && Free(part) > 600000000 + (ready - next + 1) * size1)
                    {
                        double t = clock.Elapsed.TotalSeconds; piece = size1;
                        code = Back(job, wide, many, next, ready + 1, size1, long.MaxValue, part, null);
                        if (code == 404) return false;
                        if (code != 200) throw new Stop("It didn't come back whole");
                        next = ready + 1; down += clock.Elapsed.TotalSeconds - t; continue;
                    }
                    asked++;     // long videos don't need an answer every few seconds
                    for (int k = 0; k < (photo ? 3 : asked < 40 ? 6 : 20) && !Stopped; k++) Thread.Sleep(250);
                }

                long total = (long)Number(text, "size"); int back = (int)Number(text, "piece");
                if (total < 1000 || total > 4000000000 || back < 1) throw new Stop("The server gave a strange answer");
                if (back > 8000000 || (next > 1 && (back != piece || next * back > total))) throw new Stop("The server gave a strange answer");
                long here = (next - 1) * back, early = here, free = Free(part);
                if (free != long.MaxValue && free + here < total * 2 + 300000000) throw new Stop("Not enough space left on your headset");
                double began = clock.Elapsed.TotalSeconds;
                void Got(int more) { long at = Interlocked.Add(ref here, more) * 100 / total; Say($"Getting it back {at}%", $"getting {at}%"); }
                code = Back(job, wide, many, next, (total + back - 1) / back, back, total, part, Got);
                if (code == 200) code = Back(job, 1, 1, 0, 1, back, total, part, Got);
                if (code == 404) return false;
                if (code != 200 || new FileInfo(part).Length != total) throw new Stop("It didn't come back whole");
                double all = clock.Elapsed.TotalSeconds; down += all - began;
                Mod.Log.Msg($"DLSS 5: sent {size / 1000000f:0.0} MB in {up:0.0} s, got {total / 1000000f:0.0} MB in {down:0.0} s ({early * 100 / total}% of it while it was still working), {all:0.0} s in all");
                over = true; return true;
            }
            finally
            {
                // Tell the server to delete it now. If this doesn't get through, it deletes it by itself after a few minutes.
                if (job != null) try { using var r = new HttpRequestMessage(HttpMethod.Delete, Server + "/jobs/" + job); Http.SendAsync(r).GetAwaiter().GetResult().Dispose(); }
                    catch (Exception e) { if (over) Mod.Log.Msg("DLSS 5: the server will clean up by itself (" + e.Message + ")"); }
            }
        }

        private static long Free(string file) { try { return new DriveInfo(Path.GetDirectoryName(file)).AvailableFreeSpace; } catch { return long.MaxValue; } }

        // Pieces from..to-1, several at the same time, in any order. 200, or the first answer that wasn't.
        private static int Pieces(string job, int wide, long from, long to, int size, Func<long, byte[], int> one)
        {
            long next = from; int bad = 0; Exception broke = null; var me = _me; var gate = new object();
            void Run()
            {
                _me = me;
                while (true)
                {
                    long n; lock (gate) { if (broke != null || bad != 0 || next >= to) return; n = next++; }
                    try
                    {
                        Wait(job); int c = 0;
                        Turn(() =>
                        {
                            if (!Bufs.TryTake(out var buf) || buf.Length < size) buf = new byte[size];
                            try { c = one(n, buf); } finally { Bufs.Add(buf); }
                        });
                        if (c != 200) lock (gate) if (bad == 0) bad = c;
                    }
                    catch (Exception e) { lock (gate) broke ??= e; }
                }
            }
            var more = new Thread[(int)Math.Max(0, Math.Min(wide, to - from) - 1)];
            for (int k = 0; k < more.Length; k++) { more[k] = new Thread(Run) { IsBackground = true, Name = "QuestShade DLSS 5 lane" }; more[k].Start(); }
            Run(); foreach (var t in more) t.Join();
            if (broke != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(broke).Throw();
            return bad == 0 ? 200 : bad;
        }

        // Finished pieces from..to-1 come back. Every lane gets its share of them in one request: the server only has so many requests a month.
        private static int Back(string job, int wide, int many, long from, long to, int size, long total, string part, Action<int> got)
        {
            long c = to - from; int g = (int)Math.Max(1, Math.Min(many, (c + wide - 1) / wide));
            return c <= 0 ? 200 : Pieces(job, wide, 0, (c + g - 1) / g, 1000000, (k, buf) => Fetch(job, from + k * g, Math.Min(to, from + (k + 1) * g), size, total, part, buf, got));
        }

        // Never while you record: that is when every bit of the headset counts.
        private static void Wait(string job)
        {
            if (Stopped) throw new Stop("Stopped");
            if (!_recording) return;
            int n = 0; string full = _me?.Long, brief = _me?.Short;
            while (_recording && !Stopped)
            {
                Say("Paused while you record", "paused");
                Thread.Sleep(500);
                if (++n % 30 == 0) try { Ask(HttpMethod.Get, "/jobs/" + job, null, 0); } catch { }
            }
            if (Stopped) throw new Stop("Stopped");
            if (n > 0) Say(full, brief);
        }

        private static void Turn(Action a)
        {
            while (!Wire.Wait(500)) if (Stopped) throw new Stop("Stopped");
            try { a(); } finally { Wire.Release(); }
        }

        // On PC nothing is ever sent: whoever tries gets stopped here.
        private static HttpClient Http => Plat.PC ? throw new Stop("Not on PC") : _http ??= new HttpClient(new SocketsHttpHandler { SslOptions = Certs.Options(), PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30) }) { Timeout = TimeSpan.FromSeconds(120) };

        private static T Try<T>(Func<T> f)
        {
            for (int i = 0; ; i++)
            {
                if (Stopped) throw new Stop("Stopped");
                try { return f(); }
                catch (Exception e) when (!(e is Stop) && i < 4) { Mod.Log.Msg($"DLSS 5: connection hiccup, trying again ({e.Message})"); Thread.Sleep(1500 << i); }
            }
        }

        private static (int code, string text) Ask(HttpMethod m, string path, byte[] body, int len) => Try(() =>
        {
            using var r = new HttpRequestMessage(m, Server + path);
            if (body != null) r.Content = new ByteArrayContent(body, 0, len < 0 ? body.Length : len);
            using var a = Http.SendAsync(r).GetAwaiter().GetResult();
            int code = (int)a.StatusCode; string text = a.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (code >= 500 && !(code == 503 && m == HttpMethod.Post)) throw new Exception("server answered " + code);
            return (code, text);
        });

        // Pieces n..to-1 go straight into the file, each at its own place. If it breaks off it goes on with the piece it stopped in: the file only counts once all of them are there.
        private static int Fetch(string job, long n, long to, int size, long total, string file, byte[] buf, Action<int> got)
        {
            for (int i = 0; ;)
            {
                Wait(job); long began = n;
                try
                {
                    using var r = new HttpRequestMessage(HttpMethod.Get, Server + "/jobs/" + job + "/" + n + (to - n > 1 ? "-" + (to - 1) : ""));
                    using var a = Http.SendAsync(r, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
                    int code = (int)a.StatusCode;
                    if (code == 404) return code;
                    if (code == 429 && IsUsed(code, a.Content.ReadAsStringAsync().GetAwaiter().GetResult())) throw new Used();
                    if (code != 200) throw new Exception("server answered " + code);
                    using var s = a.Content.ReadAsStreamAsync().GetAwaiter().GetResult();
                    using var o = new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.ReadWrite, 1);
                    using var late = new CancellationTokenSource();
                    while (n < to && !Stopped && (n == began || !_recording))     // a recording starts: the rest comes after it
                    {
                        late.CancelAfter(120000); o.Position = n * size;
                        int want = (int)Math.Min(size, total - n * size);
                        for (int left = want; left > 0;)
                        {
                            int full = Math.Min(left, buf.Length), k = 0;
                            while (k < full) { int x = s.ReadAsync(buf, k, full - k, late.Token).GetAwaiter().GetResult(); if (x <= 0) throw new Exception("a piece came back short"); k += x; }
                            o.Write(buf, 0, full); left -= full;
                        }
                        n++; got?.Invoke(want);
                    }
                    if (n >= to) return 200;
                }
                catch (Exception e) when (!(e is Stop) && (n > began || i < 4))
                {
                    if (n > began) i = 0;
                    Mod.Log.Msg($"DLSS 5: connection hiccup, trying again ({e.Message})"); Thread.Sleep(1500 << i++);
                }
            }
        }

        // The server's answers are one small flat JSON object.
        private static string Field(string s, string k) { var m = Regex.Match(s ?? "", "\"" + k + "\":\"((?:[^\"\\\\]|\\\\.)*)\""); return m.Success ? Regex.Unescape(m.Groups[1].Value) : null; }
        private static double Number(string s, string k)
        {
            var m = Regex.Match(s ?? "", "\"" + k + "\":(-?[0-9.]+)");
            return m.Success && double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 0;
        }
        private static Stop Refused(int code, string text) { if (IsUsed(code, text)) return new Used(); var e = Field(text, "error"); if (e == "off") { Down = true; _info = PcDown; } return e == null || e == "off" || e == "busy" ? new Later(Why(text)) : new Stop(Why(text)); }
        private static string Why(string text)
        {
            var e = Field(text, "error");
            if (e == null) return "The server had a problem. Try again later";
            if (e == "off") return PcDown;
            if (e == "busy") return "The server is very busy. Try again in a minute";
            e = e.Replace("<", "").Replace(">", "").Replace("\n", " ");
            return e.Length > 90 ? e.Substring(0, 90) : e;
        }
    }
}
