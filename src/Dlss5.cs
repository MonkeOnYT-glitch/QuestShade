using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using UnityEngine;

namespace QuestShade
{
    // DLSS 5 on finished videos and photos. A Quest can't run it, so there the player's own PC does it (PcLink.cs, with the app in remote/). The PC version of the game does
    // it right where it is (DlssLocal.cs). The finished one is saved next to the normal one. Nothing ever goes online. Off by default, and while it's off nothing in here runs.
    // The work happens on its own thread with plain .NET: no Unity or game calls allowed in there.
    internal static class Dlss5
    {
        public enum Look { Normal, Realistic, Faithful, Natural, Strong, Extreme }
        // strength, light, detail, skin (the same numbers limits.py uses for each look)
        public static readonly float[][] Looks = { new[] { 1f, 1f, 1f, 1f }, new[] { 0.7f, 0.9f, 0.4f, 0.8f }, new[] { 0.7f, 0.75f, 0.75f, 1f }, new[] { 1f, 1f, 1f, 1f }, new[] { 1f, 1.4f, 1.5f, 1f }, new[] { 1f, 2f, 2f, 1.5f } };

        private const int MaxSeconds = 30 * 60, MaxWaiting = 20;
        private static readonly int[] Again = { 1, 3, 5, 10, 10 };
        // On a Quest another PC does the work, and it may not be there right now. Then everything waits for it, also after closing the game.
#if QS_REMOTE_TEST
        public static bool Remote => true;
#else
        public static bool Remote => Plat.Quest;
#endif

        private class Stop : Exception { public Stop(string m) : base(m) { } }
        private sealed class Item { public string File, Name, Normal; public string Set; public bool Copy, Photo, TooLong, Auto; public int Sent, Tries; public long NotBefore, Scene; public volatile bool Cancel; public volatile string Text = ""; }

        private static Config _cfg;
        private static volatile bool _recording, _on, _auto, _tooLong;
        private const string Nothing = "Record a video or take a photo first";
        private static volatile string _status = Nothing;
        private static readonly object Gate = new object();
        private static readonly List<Item> Files = new List<Item>(), Queue = new List<Item>();
        private static Item _video, _photo; private static volatile Item _active; private static int _copies; private static volatile int _queued;

        public static bool Busy => _active != null;
        public static string Status
        {
            get
            {
                var a = _active; if (a != null) return a.Text;
                int n = _queued; return n > 0 && Remote && !PcLink.Ready ? (n == 1 ? "1 is waiting for your PC" : n + " are waiting for your PC") : _status;
            }
        }
        public static string Info => Remote ? PcLink.State : DlssLocal.State;

        public static void Init(Config cfg)
        {
            _cfg = cfg; _on = cfg.Dlss; _auto = cfg.DlssAuto; if (!Remote) return;
            try { PcLink.Model = (SystemInfo.deviceModel ?? "").Replace("Oculus", "").Replace("Meta", "").Trim(); } catch { }
            if (_on) { LoadLater(); PcLink.Switch(true); } else try { File.Delete(LaterList); } catch { }
        }

        // Left over from a game that closed half way.
        public static void Clean(string folder)
        {
            var keep = new HashSet<string>(); lock (Gate) foreach (var i in Files) keep.Add(Path.GetFileName(i.File));
            try { foreach (var p in new[] { "*.dlss5", "*.dlss5part", "*.dlss5scene" }) foreach (var f in Directory.GetFiles(folder, p)) if (!keep.Contains(Path.GetFileName(f))) File.Delete(f); } catch { }
        }

        // ---------- what waits for the PC ----------

        private static string LaterList => Path.Combine(Config.Root, "dlss5-later.txt");
        private static void SaveLater()     // inside the lock
        {
            if (!Remote) return;
            try
            {
                var s = new StringBuilder();
                foreach (var i in Files) if ((i == _active && !i.Cancel) || Queue.Contains(i)) s.Append(i.Photo ? "photo" : "video").Append('|').Append(i.Copy ? 1 : 0).Append('|').Append(i.Sent).Append(':').Append(i.Scene).Append('|').Append(i.Name.Replace("|", "")).Append('|').Append(i.File).Append('|').Append(i.Normal).Append('\n');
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
                        var i = new Item { Photo = p[0] == "photo", Copy = p[1] == "1", Auto = true, Sent = sent, Scene = scene, Tries = sent > 0 ? 1 : 0, Name = p[3], File = p[4], Normal = p.Length > 5 && p[5].Length > 0 ? p[5] : null, NotBefore = Environment.TickCount64 + 20000 };
                        Files.Add(i); Queue.Add(i);
                    }
                    _queued = Queue.Count; SaveLater();
                    if (_queued > 0) Mod.Log.Msg($"DLSS 5: {_queued} from last time still waiting for the PC");
                }
            }
            catch (Exception e) { Mod.Log.Warning("DLSS 5: couldn't read the queue: " + e.Message); }
        }

        private static bool Go => _on && !Bans.Online;
        public static void Switch(bool on)
        {
            _on = on; _cfg.Dlss = on; _cfg.SaveMenuSettings();
            if (on) { Auto(true); _status = Nothing; if (Remote) PcLink.Switch(true); return; }
            Cancel(); if (Remote) PcLink.Switch(false);
            lock (Gate) { _video = _photo = null; Sweep(); }
        }
        public static void Auto(bool on) { _auto = on; _cfg.DlssAuto = on; _cfg.SaveMenuSettings(); }
        public static void Cancel()
        {
            lock (Gate)
            {
                Queue.Clear(); _queued = 0; var a = _active; if (a != null) { a.Cancel = true; a.Text = "Stopping"; }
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
            catch (Exception e) { Mod.Log.Warning("DLSS 5: couldn't keep the video: " + e.Message); return false; }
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
            catch (Exception e) { Mod.Log.Warning("DLSS 5: couldn't keep the photo: " + e.Message); }
        }

        [ThreadStatic] private static string _keptName;
        private static string Copy() => Path.Combine(PhotoSaver.TempFolder, (Remote ? "later-" + DateTime.UtcNow.Ticks + "-" : "") + ++_copies + ".dlss5"); // (they may still be there after a restart, then they need a name of their own)
        private static void Add(Item i)
        {
            Files.Add(i); if (i.Photo) _photo = i; else _video = i;
            bool room = !Remote || Free(i.File) > 1500000000; // what waits for the PC must not fill up the headset
            if (_auto && !i.TooLong && room && Queue.Count < MaxWaiting) { i.Auto = true; Queue.Add(i); _queued = Queue.Count; }
            else if (_active == null) _status = i.TooLong ? $"Your last video is over {MaxSeconds / 60} minutes, that's too long" : _auto ? (room ? "Too many are waiting already" : "Not enough space left on your headset") : i.Photo ? "Your last photo is ready for it" : "Your last video is ready for it";
            Sweep(); SaveLater();
        }
        // Only the last video, the last photo and what is still to do are kept.
        private static void Sweep()
        {
            for (int k = Files.Count - 1; k >= 0; k--)
            {
                var i = Files[k]; if (i == _video || i == _photo || i == _active || Queue.Contains(i)) continue;
                Files.RemoveAt(k); if (i.Copy) try { File.Delete(i.File); } catch { }
            }
        }

        // Main thread, every frame: just a few checks.
        public static void Tick(bool recording)
        {
            _recording = recording;
            if (_queued == 0 || _active != null || recording || Bans.Online || (Remote && !PcLink.Ready)) return;
            Item i;
            lock (Gate)
            {
                long now = Environment.TickCount64; int k = 0; while (k < Queue.Count && Queue[k].NotBefore > now) k++;
                if (k == Queue.Count) return;
                i = Queue[k]; Queue.RemoveAt(k); _queued = Queue.Count; i.Cancel = false; i.Text = "Starting DLSS 5"; _active = i;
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
                if (Queue.Contains(i) && i.NotBefore > Environment.TickCount64) { i.NotBefore = 0; return null; }     // it was waiting for its next try, go now
                if (i == _active || Queue.Contains(i)) return Remote && !PcLink.Ready ? "That one is waiting for your PC already" : "That one is already on its way";
                if (Queue.Count >= MaxWaiting) return "Too many are waiting already";
                i.Auto = false; i.Tries = 0; i.NotBefore = 0; Queue.Add(i); _queued = Queue.Count; SaveLater();
                return _active != null ? "It goes next" : Remote && !PcLink.Ready ? "It starts when your PC is there" : null;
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
            if (Remote && i.Tries > 0 && i.Set != null) set = i.Set; i.Set = set;     // after a break it's still the same job for the PC
            // Named after the normal one, so the two sit next to each other. Done again with other settings = a third file, nothing is ever replaced.
            if (i.Tries == 0) i.Sent++; string name = i.Name + "-DLSS5" + (i.Sent > 1 ? "-" + i.Sent : "") + (i.Photo ? ".png" : ".mp4"), folder = i.Photo ? PhotoSaver.TempFolder : PhotoSaver.RecordFolder;
            new Thread(() => Work(i, set, Path.Combine(folder, name))) { IsBackground = true, Name = "QuestShade DLSS 5", Priority = System.Threading.ThreadPriority.BelowNormal }.Start();
        }

        // ---------- its own thread ----------

        private static void Work(Item item, string set, string result)
        {
            string part = result + ".dlss5part"; void Say(string s) { if (!item.Cancel) item.Text = s; }
            try
            {
                // The finished file is in two places for a moment while the gallery takes it over.
                long free = Free(part), room = free == long.MaxValue ? 3600000000 : Math.Min(free / 2 - 300000000, 3600000000);
                if (room < 50000000) throw new Stop(Plat.PC ? "Not enough space left on that drive" : "Not enough space left on your headset");
                lock (Gate) SaveLater();
                Mod.Log.Msg($"DLSS 5: a {(item.Photo ? "photo" : "video")} on {(Remote ? "your PC" : "this PC")}, settings {set}}}");
                string no = Remote ? PcLink.Make(item.File, Path.GetFileNameWithoutExtension(result), item.Photo, set, room, part, Say, () => item.Cancel, () => _recording)
                                   : DlssLocal.Make(item.File, item.Photo, set + ",\"room\":" + room + "}", part, (full, brief) => Say(full), () => item.Cancel);
                if (no != null) throw new Stop(no);
                Mod.Log.Msg($"DLSS 5: the finished {(item.Photo ? "photo" : "video")} is {(Remote ? "back" : "done")} ({new FileInfo(part).Length / 1000000f:0.0} MB)");
                bool alone = false;
                if (item.Photo) { var png = File.ReadAllBytes(part); PhotoSaver.PublishPhoto(Path.GetFileName(result), png); File.Delete(part); alone = _cfg.DlssDeletePhoto && DeleteNormal(item, png); }
                else { File.Move(part, result, true); PhotoSaver.PublishVideo(result, false); }
                string at = Plat.PC ? "saved" : "in your gallery"; _status = alone ? $"Done, it's {at}. The normal photo is deleted" : $"Done, it's {at} next to the normal one"; Mod.Log.Msg("DLSS 5: saved as " + Path.GetFileName(result));
            }
            catch (Exception e)
            {
                try { File.Delete(part); } catch { }
                bool wait = e is PcLink.Away, ours = e is Stop || wait, again = false; string say = ours ? e.Message : "Something went wrong (see the log)";
                lock (Gate)
                    if (Go && !item.Cancel)
                    {
                        // The PC isn't there: it's the next one when it's back. Something unexpected: one that went by itself also tries again by itself, after 1, 3, 5, 10 and 10 minutes.
                        if (wait) { again = true; item.Tries = Math.Max(1, item.Tries); item.NotBefore = Environment.TickCount64 + 15000; Queue.Insert(0, item); }
                        else if (!ours && item.Auto && _auto && item.Tries < Again.Length) { again = true; int min = Again[item.Tries++]; item.NotBefore = Environment.TickCount64 + min * 60000L; Queue.Add(item); say = $"That didn't work. Trying again in {min} min"; }
                        _queued = Queue.Count;
                    }
                _status = item.Cancel ? Nothing : say;
                if (ours) Mod.Log.Msg("DLSS 5: " + e.Message); else Mod.Log.Warning("DLSS 5: " + e.GetType().Name + ": " + e.Message + (e.InnerException != null ? " / " + e.InnerException.Message : ""));
                if (!item.Cancel && !again && !(item.Auto && item.Photo)) PhotoSaver.Toast("DLSS 5: " + say);
            }
            finally { lock (Gate) { _active = null; Sweep(); SaveLater(); } }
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

        public static long Free(string file) { try { return new DriveInfo(Path.GetDirectoryName(file)).AvailableFreeSpace; } catch { return long.MaxValue; } }
    }
}
