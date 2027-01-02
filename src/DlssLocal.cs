using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace QuestShade
{
    // DLSS 5 on PC: on your own graphics card, no server at all. What does the work is a program of its own ("the kit", dlss5/pc in the repository), so the
    // game doesn't stand still or go down with it. It's big, so it is only fetched when somebody asks for it. NVIDIA's own DLSS 5 file isn't in
    // it, only NVIDIA may hand that out: it's taken from a game on this PC that has it, or else straight from NVIDIA's own GitHub (NvidiaFiles.cs), and only used if NVIDIA really signed it.
    // Nothing in here ever runs on a Quest. There, starting a program closes the game.
    internal static class DlssLocal
    {
        private const string KitVersion = "1"; private static string KitUrl = "https://github.com/MonkeOnYT-glitch/QuestShade/releases/download/dlss5-pc-1/QuestShade-DLSS5-PC.zip";
        private const string KitSum = "6c8f306f5153286cf97e31ed9cea1d95c10b9f5e35ea58803e551ea38c0fbac4"; public const int KitMB = 84;
        private const string Model = "nvngx_dlssnr.dll", Bigger = "nvngx_dlss.dll";

        private static string Root => Path.Combine(Config.Root, "DLSS5");
        private static string Run => Path.Combine(Root, "run");
        private static string Python => Path.Combine(Root, "python", "python.exe");
        private static volatile string _busy, _said; private static volatile bool _looked;
        public static bool HasKit { get { try { return File.Exists(Python) && File.Exists(Path.Combine(Run, "nvngx.dll")) && File.ReadAllText(Path.Combine(Root, "version.txt")).Trim() == KitVersion; } catch { return false; } } }
        private static bool _right; public static bool HasModel { get { var f = Path.Combine(Run, Model); return File.Exists(f) && (_right || (_right = Fits(f))); } }
        public static bool Ready => HasKit && HasModel;
        public static bool Working => _busy != null;

        // One line for the menu page.
        public static string State => _busy ?? _said ?? (!HasKit ? "Not set up yet" : !HasModel ? "NVIDIA's DLSS 5 file is missing" : "Ready. " + (File.Exists(Path.Combine(Run, "sr", Bigger)) ? "Videos come out in 1080p" : "Videos keep their size"));

        // ---------- setting it up ----------

        public static void GetKit() => Do("Getting the kit", () =>
        {
            string zip = Root + ".zip", fresh = Root + ".new";
            try
            {
                Directory.CreateDirectory(Config.Root); if (Directory.Exists(fresh)) Directory.Delete(fresh, true);
                if (new DriveInfo(Path.GetFullPath(Config.Root)).AvailableFreeSpace < 2_000_000_000) throw new Exception("not enough space on this drive (2 GB needed)");
                using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(60) })
                using (var a = http.GetAsync(KitUrl, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult())
                {
                    if (!a.IsSuccessStatusCode) throw new Exception("GitHub answered " + (int)a.StatusCode);
                    long all = a.Content.Headers.ContentLength ?? 0, here = 0; using var s = a.Content.ReadAsStream(); using var f = File.Create(zip); var b = new byte[1 << 18]; int n;
                    while ((n = s.Read(b, 0, b.Length)) > 0) { f.Write(b, 0, n); here += n; if (all > 0) _busy = $"Getting the kit, {here * 100 / all}% of {all / 1000000} MB"; }
                }
                _busy = "Checking the kit";
                using (var f = File.OpenRead(zip)) using (var h = SHA256.Create()) if (!Convert.ToHexString(h.ComputeHash(f)).Equals(KitSum, StringComparison.OrdinalIgnoreCase)) throw new Exception("the download is damaged, try again");
                _busy = "Unpacking the kit";
                System.IO.Compression.ZipFile.ExtractToDirectory(zip, fresh); // (refuses files that want to go somewhere else by itself)
                // NVIDIA's files stay when the kit gets newer.
                foreach (var keep in new[] { Model, Path.Combine("sr", Bigger) })
                {
                    string was = Path.Combine(Run, keep), to = Path.Combine(fresh, "run", keep);
                    if (File.Exists(was) && !File.Exists(to)) { Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Move(was, to); }
                }
                if (Directory.Exists(Root)) Directory.Delete(Root, true);
                Directory.Move(fresh, Root);
                Mod.Log.Msg("DLSS 5: the kit is here (" + Root + ")");
            }
            finally { try { File.Delete(zip); } catch { } }
            Find(); Fetch();
        });

        public static void GetNvidias() => Do("Getting NVIDIA's files", () => { Find(); Fetch(); });
        private static void LookAgain() => Do("Looking for NVIDIA's file", Find); // only on this PC
        public static void LookOnce() { if (_looked || !HasKit || HasModel || Working) return; _looked = true; LookAgain(); }

        private static void Do(string what, Action a)
        {
            if (_busy != null) return;
            _busy = what; _said = null;
            new Thread(() =>
            {
                try { a(); }
                catch (Exception e) { var x = e.GetBaseException(); _said = "Didn't work: " + (e is HttpRequestException || x is System.Net.Sockets.SocketException ? "couldn't reach GitHub, check your internet" : x.Message); Mod.Log.Warning("DLSS 5: " + what + ": " + e); }
                finally { _busy = null; DlssMenu.Redraw(); }
            }) { IsBackground = true, Name = "QuestShade DLSS 5 setup" }.Start();
            DlssMenu.Redraw();
        }

        // Games that have DLSS 5 keep the file somewhere in their folder. Looks through the game's own folder, everything from Steam, and where NVIDIA's driver keeps its own.
        private static void Find()
        {
            if (HasModel && Fits(Path.Combine(Run, "sr", Bigger))) return; _busy = "Looking for NVIDIA's file";
#if NV_TEST
            return; // (like a PC without such a game)
#endif
            var at = new System.Collections.Generic.List<string>(); string game = MelonLoader.Utils.MelonEnvironment.GameRootDirectory;
            at.Add(game);
            var common = Path.GetDirectoryName(game.TrimEnd('\\', '/')); if (common != null && Path.GetFileName(common).Equals("common", StringComparison.OrdinalIgnoreCase)) at.Add(common);
            try
            {
                string list = common == null ? null : Path.Combine(Path.GetDirectoryName(common), "libraryfolders.vdf");
                if (list != null && File.Exists(list)) foreach (Match m in Regex.Matches(File.ReadAllText(list), "\"path\"\\s+\"([^\"]+)\"")) at.Add(Path.Combine(m.Groups[1].Value.Replace("\\\\", "\\"), "steamapps", "common"));
            }
            catch { }
            at.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "NVIDIA", "NGX", "models"));
            var how = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 8, AttributesToSkip = FileAttributes.ReparsePoint };
            string big = Path.Combine(Run, "sr", Bigger);
            foreach (var d in at.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (HasModel && Fits(big)) break; if (!Directory.Exists(d)) continue;
                var all = Directory.EnumerateFiles(d, "nvngx_dlss*.dll", how).Where(Fits).ToList();
                if (!HasModel) Best(all, Model, Path.Combine(Run, Model), 0);
                if (!Fits(big)) Best(all, Bigger, big, 20_000_000); // (the small ones are from before DLSS 3)
            }
        }
        // What no game on this PC has comes from NVIDIA itself.
        private static void Fetch()
        {
            string model = Path.Combine(Run, Model), big = Path.Combine(Run, "sr", Bigger); var want = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, string>>();
            if (!HasModel) want.Add(new(Model, model + ".new")); if (!Fits(big)) want.Add(new(Bigger, big + ".new")); if (want.Count == 0) return;
            try
            {
                if (new DriveInfo(Path.GetFullPath(Config.Root)).AvailableFreeSpace < 700_000_000) throw new Exception("not enough space on this drive (700 MB needed)");
                Mod.Log.Msg("DLSS 5: getting from NVIDIA's GitHub: " + string.Join(", ", want.Select(w => w.Key))); _busy = "Getting NVIDIA's files";
                NvidiaFiles.Get(want, (at, mb) => _busy = $"Getting NVIDIA's files, {at}% of {mb} MB", (name, file) =>
                {
                    _busy = "Checking NVIDIA's files"; if (!Fits(file) || !FromNvidia(file)) throw new Exception("what came isn't signed by NVIDIA, so it's not used");
                    string to = file[..^4]; for (int i = 0; ; i++) try { File.Move(file, to, true); break; } catch (Exception) when (i < 8) { Thread.Sleep(1000); } // (a virus scanner may still be looking at it)
                    Mod.Log.Msg("DLSS 5: using " + name + " " + Number(to) + " from NVIDIA's GitHub");
                });
            }
            catch (Exception e) when (HasModel) { Mod.Log.Msg("DLSS 5: no 1080p this time: " + e.GetBaseException().Message); }
            finally { foreach (var w in want) try { File.Delete(w.Value); } catch { } }
        }
        // The newest one that is really from NVIDIA.
        private static void Best(System.Collections.Generic.List<string> all, string name, string to, long least)
        {
            foreach (var f in all.Where(f => Path.GetFileName(f).Equals(name, StringComparison.OrdinalIgnoreCase)).OrderByDescending(Number))
                if (new FileInfo(f).Length > least && FromNvidia(f)) { Take(f, to); return; }
        }
        private static Version Number(string f) { try { var v = System.Diagnostics.FileVersionInfo.GetVersionInfo(f); return new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart, v.FilePrivatePart); } catch { return new Version(0, 0); } }
        // Some games bring the one for ARM processors too, with the same name. That one doesn't run here.
        private static bool Fits(string file)
        {
            try { using var f = File.OpenRead(file); var b = new byte[4096]; int n = f.Read(b, 0, b.Length), at = BitConverter.ToInt32(b, 60); return at > 0 && at + 6 <= n && b[at] == 'P' && BitConverter.ToUInt16(b, at + 4) == 0x8664; }
            catch { return false; }
        }
        private static void Take(string from, string to)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Copy(from, to + ".part", true); File.Move(to + ".part", to, true);
            Mod.Log.Msg("DLSS 5: using " + from);
        }

        // ---------- is it really from NVIDIA? ----------

        [StructLayout(LayoutKind.Sequential)] private struct FileInfo_ { public uint Size; public IntPtr Path, Handle, Known; }
        [StructLayout(LayoutKind.Sequential)] private struct Trust { public uint Size; public IntPtr A, B; public uint Ui, Revocation, Choice; public IntPtr File; public uint Action; public IntPtr State, Url; public uint Flags, Context; public IntPtr Signature; }
        [DllImport("wintrust.dll")] private static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref Trust data);
        private static bool FromNvidia(string file)
        {
            IntPtr name = Marshal.StringToHGlobalUni(file), info = Marshal.AllocHGlobal(Marshal.SizeOf<FileInfo_>());
            try
            {
                Marshal.StructureToPtr(new FileInfo_ { Size = (uint)Marshal.SizeOf<FileInfo_>(), Path = name }, info, false);
                var t = new Trust { Size = (uint)Marshal.SizeOf<Trust>(), Ui = 2, Revocation = 0, Choice = 1, File = info, Flags = 0x1000 }; var how = new Guid("00aac56b-cd44-11d0-8cc2-00c04fc295ee");
                if (WinVerifyTrust((IntPtr)(-1), ref how, ref t) != 0) { Mod.Log.Msg("DLSS 5: not signed, left alone: " + file); return false; }
                using var c = X509Certificate.CreateFromSignedFile(file); return c.Subject.Contains("O=NVIDIA Corporation", StringComparison.OrdinalIgnoreCase) || c.Subject.Contains("O=\"NVIDIA Corporation", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception e) { Mod.Log.Msg("DLSS 5: couldn't check " + file + ": " + e.Message); return false; }
            finally { Marshal.FreeHGlobal(name); Marshal.FreeHGlobal(info); }
        }

        // ---------- the work itself, on DLSS 5's own thread ----------

        [StructLayout(LayoutKind.Sequential)] private struct Startup { public int Size; public IntPtr A, B, C; public int X, Y, W, H, Cw, Ch, Fill, Flags; public short Show, D; public IntPtr E, In, Out, Err; }
        [StructLayout(LayoutKind.Sequential)] private struct Started { public IntPtr Process, Thread; public int Pid, Tid; }
        [StructLayout(LayoutKind.Sequential)] private struct Limits { public long A, B; public uint Flags; public UIntPtr C, D; public uint E; public UIntPtr F; public uint G, H; public ulong I, J, K, L, M, N; public UIntPtr O, P, Q, R; }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CreateProcessW(string app, StringBuilder line, IntPtr a, IntPtr b, bool inherit, uint flags, IntPtr env, string dir, ref Startup s, out Started p);
        [DllImport("kernel32.dll")] private static extern IntPtr CreateJobObjectW(IntPtr a, IntPtr name);
        [DllImport("kernel32.dll")] private static extern bool SetInformationJobObject(IntPtr job, int what, ref Limits l, int size);
        [DllImport("kernel32.dll")] private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll")] private static extern uint ResumeThread(IntPtr t);
        [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr h, uint ms);
        [DllImport("kernel32.dll")] private static extern bool GetExitCodeProcess(IntPtr h, out uint code);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);

        // Returns null when the finished file is there, or what to tell the player.
        public static string Make(string file, bool photo, string settings, string to, Action<string, string> say, Func<bool> stop)
        {
            if (!Plat.PC) return "Only on PC";
            if (!HasKit) return "Set up DLSS 5 first, on its page in the menu";
            if (!HasModel) return "NVIDIA's DLSS 5 file is missing. See the DLSS 5 page";
            foreach (var f in new[] { "limits.py", "render.py", "overlay.py", "local.py" }) Put("QuestShade.engine." + f, Path.Combine(Root, "engine", f)); // newer than the kit from the download: 4K
            string job = to + ".job", status = to + ".status"; IntPtr group = IntPtr.Zero; Started p = default;
            try
            {
                File.WriteAllText(job, $"{{\"file\":{Text(file)},\"photo\":{(photo ? "true" : "false")},\"to\":{Text(to)},\"status\":{Text(status)},\"settings\":{settings}}}", new UTF8Encoding(false));
                say("Starting DLSS 5", "starting");
                // Whatever happens to the game, the program goes with it: it's in a group that Windows closes together.
                group = CreateJobObjectW(IntPtr.Zero, IntPtr.Zero); var l = new Limits { Flags = 0x2000 }; SetInformationJobObject(group, 9, ref l, Marshal.SizeOf<Limits>());
                var s = new Startup { Size = Marshal.SizeOf<Startup>() }; var line = new StringBuilder($"\"{Python}\" -I -W ignore \"{Path.Combine(Root, "engine", "local.py")}\" \"{job}\"");
                if (!CreateProcessW(Python, line, IntPtr.Zero, IntPtr.Zero, false, 0x08000000 | 0x00004000 | 0x4, IntPtr.Zero, Path.Combine(Root, "engine"), ref s, out p)) { Mod.Log.Warning("DLSS 5: Windows error " + Marshal.GetLastWin32Error()); return "The DLSS 5 kit doesn't start"; }
                AssignProcessToJobObject(group, p.Process); ResumeThread(p.Thread);
                string last = "", bad = null; long quiet = Environment.TickCount64;
                while (true)
                {
                    bool over = WaitForSingleObject(p.Process, 300) == 0;
                    string t = Read(status);
                    if (t != last) { last = t; quiet = Environment.TickCount64; }
                    var at = Regex.Match(t, "\"at\":\\s*([0-9.]+)"); if (at.Success && double.TryParse(at.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double k)) say($"DLSS 5 is working {(int)(k * 100)}%", $"working {(int)(k * 100)}%");
                    if (over) break;
                    if (stop()) return "Stopped";
                    if (Environment.TickCount64 - quiet > 180000) return "DLSS 5 got stuck. Is the graphics card full?";
                }
                GetExitCodeProcess(p.Process, out uint code);
                var err = Regex.Match(last, "\"error\":\\s*\"([^\"]*)\""); if (err.Success) bad = err.Groups[1].Value;
                var why = Regex.Match(last, "\"why\":\\s*\"([^\"]*)\""); if (why.Success) Mod.Log.Warning("DLSS 5: " + why.Groups[1].Value);
                if (code != 0 || !last.Contains("\"done\"") || !File.Exists(to)) return bad ?? $"DLSS 5 closed by itself (0x{code:X}). Is your card strong enough?";
                Mod.Log.Msg("DLSS 5: " + last.Trim()); return null;
            }
            finally
            {
                if (group != IntPtr.Zero) CloseHandle(group); // closes the program too if it's still there
                if (p.Process != IntPtr.Zero) { WaitForSingleObject(p.Process, 3000); CloseHandle(p.Process); CloseHandle(p.Thread); }
                try { File.Delete(job); File.Delete(status); } catch { }
            }
        }
        // ---------- live in the headset (Live.cs) ----------

        public static void Put(string resource, string file)
        {
            using var s = typeof(DlssLocal).Assembly.GetManifestResourceStream(resource); var b = new byte[s.Length]; for (int n = 0, k; n < b.Length && (k = s.Read(b, n, b.Length - n)) > 0; n += k) { }
            try { if (!File.Exists(file) || !File.ReadAllBytes(file).AsSpan().SequenceEqual(b)) File.WriteAllBytes(file, b); } catch (IOException) when (File.Exists(file)) { } // (still in use from before)
        }
        // It starts in the folder with NVIDIA's file, so it finds that. DLSS 5 wants the program it runs in to have this name, like the one for videos.
        public static string StartLive(string name, out IntPtr program, out IntPtr group)
        {
            program = group = IntPtr.Zero; string dir = Path.Combine(Run, "live"), exe = Path.Combine(dir, "nvngx.dll"); Directory.CreateDirectory(dir); Put("QuestShade.live_helper.exe", exe);
            group = CreateJobObjectW(IntPtr.Zero, IntPtr.Zero); var l = new Limits { Flags = 0x2000 }; SetInformationJobObject(group, 9, ref l, Marshal.SizeOf<Limits>());
            var s = new Startup { Size = Marshal.SizeOf<Startup>() }; var line = new StringBuilder($"\"{exe}\" --live {name} {Environment.ProcessId}");
            if (!CreateProcessW(exe, line, IntPtr.Zero, IntPtr.Zero, false, 0x08000000 | 0x4, IntPtr.Zero, Run, ref s, out var p)) { int e = Marshal.GetLastWin32Error(); CloseHandle(group); group = IntPtr.Zero; return "Windows error " + e; }
            AssignProcessToJobObject(group, p.Process); ResumeThread(p.Thread); CloseHandle(p.Thread); program = p.Process; return null;
        }
        public static bool Alive(IntPtr program) => program != IntPtr.Zero && WaitForSingleObject(program, 0) != 0;
        // It was asked to go. Closing the group makes sure of it.
        public static void StopLive(ref IntPtr program, ref IntPtr group)
        {
            if (program != IntPtr.Zero) { WaitForSingleObject(program, 400); CloseHandle(program); program = IntPtr.Zero; }
            if (group != IntPtr.Zero) { CloseHandle(group); group = IntPtr.Zero; }
        }

        private static string Text(string s) => System.Text.Json.JsonSerializer.Serialize(s);
        private static string Read(string f) { try { using var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete); using var r = new StreamReader(s); return r.ReadToEnd(); } catch { return ""; } }
    }
}
