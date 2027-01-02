using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace DlssRemote
{
    // The DLSS 5 package: getting it, and running it on one video or photo. It's the same package QuestShade on PC uses (src/DlssLocal.cs does the same in there).
    // NVIDIA's own DLSS 5 file isn't in it, only NVIDIA may hand that out. So it's taken from a game on this PC that has it, or else straight from NVIDIA's own GitHub
    // (src/NvidiaFiles.cs). Either way it is only used if NVIDIA really signed it.
    internal sealed class Kit
    {
        private const string Number = "1", Url = "https://github.com/MonkeOnYT-glitch/QuestShade/releases/download/dlss5-pc-1/QuestShade-DLSS5-PC.zip";
        private const string Sum = "6c8f306f5153286cf97e31ed9cea1d95c10b9f5e35ea58803e551ea38c0fbac4"; public const int MB = 84;
        public const string Model = "nvngx_dlssnr.dll"; private const string Bigger = "nvngx_dlss.dll";

        private readonly string _root; private volatile string _busy, _wrong; private volatile int _at = -1;
        public Kit(string root) { _root = root; Look(); if (Installed && !HasModel) FindAgain(); } // (maybe there's a game with it now)

        private string Run => Path.Combine(_root, "run");
        private string Python => Path.Combine(_root, "python", "python.exe");
        public bool Installed { get; private set; }
        public bool HasModel { get; private set; }
        public bool HasBigger { get; private set; }
        public bool Ready => Installed && HasModel && _busy == null;
        public string Busy => _busy;            // what it's doing right now
        public string Wrong => _wrong;          // what went wrong the last time
        public int At => _at;                   // percent, -1 = not known

        private void Look()
        {
            try { Installed = File.Exists(Python) && File.Exists(Path.Combine(Run, "nvngx.dll")) && File.ReadAllText(Path.Combine(_root, "version.txt")).Trim() == Number; } catch { Installed = false; }
            HasModel = Fits(Path.Combine(Run, Model)); HasBigger = Fits(Path.Combine(Run, "sr", Bigger));
        }

        // ---------- installing it ----------

        public void Install() => Do("Getting the package", () =>
        {
            string zip = _root + ".zip", fresh = _root + ".new";
            try
            {
                if (Directory.Exists(fresh)) Directory.Delete(fresh, true);
                if (Free(_root) < 2000000000) throw new Exception("Not enough space on drive " + Path.GetPathRoot(_root) + " (2 GB needed)");
                Log.Write("getting the package");
                using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(60) })
                using (var a = http.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult())
                {
                    if (!a.IsSuccessStatusCode) throw new Exception("GitHub answered " + (int)a.StatusCode + ". Try again later");
                    long all = a.Content.Headers.ContentLength ?? 0, here = 0; var b = new byte[1 << 18]; int n;
                    using (var s = a.Content.ReadAsStreamAsync().GetAwaiter().GetResult()) using (var f = File.Create(zip))
                        while ((n = s.Read(b, 0, b.Length)) > 0) { f.Write(b, 0, n); here += n; if (all > 0) { _at = (int)(here * 100 / all); _busy = $"Downloading, {_at}% of {all / 1000000} MB"; } }
                }
                _at = -1; _busy = "Checking the download";
                using (var f = File.OpenRead(zip)) using (var h = SHA256.Create())
                    if (!BitConverter.ToString(h.ComputeHash(f)).Replace("-", "").Equals(Sum, StringComparison.OrdinalIgnoreCase)) throw new Exception("The download is damaged. Try again");
                _busy = "Unpacking"; ZipFile.ExtractToDirectory(zip, fresh);
                // NVIDIA's files stay when the package gets newer.
                foreach (var keep in new[] { Model, Path.Combine("sr", Bigger) })
                {
                    string was = Path.Combine(Run, keep), to = Path.Combine(fresh, "run", keep);
                    if (File.Exists(was) && !File.Exists(to)) { Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Move(was, to); }
                }
                // A virus scanner may still be looking at the new files.
                for (int i = 0; ; i++)
                    try { if (Directory.Exists(_root)) Directory.Delete(_root, true); Directory.Move(fresh, _root); break; }
                    catch (Exception) when (i < 8) { Thread.Sleep(1000); }
                Log.Write("the package is here"); Look();
            }
            finally { _at = -1; try { File.Delete(zip); } catch { } }
            Find(); Fetch();
        });

        public void FindAgain() => Do("Looking for NVIDIA's file", Find); // only on this PC
        public void GetNvidias() => Do("Getting NVIDIA's files", () => { Find(); Fetch(); });

        // The player shows where the file is.
        public void Use(string file) => Do("Checking the file", () =>
        {
            if (!Path.GetFileName(file).Equals(Model, StringComparison.OrdinalIgnoreCase)) throw new Exception("It has to be " + Model);
            if (!FromNvidia(file)) throw new Exception("That file isn't signed by NVIDIA, so it's not used");
            if (!Fits(file)) throw new Exception("That's the one for ARM processors, it doesn't work on this PC. Look for another one");
            Take(file, Path.Combine(Run, Model));
        });

        private void Do(string what, Action a)
        {
            if (_busy != null) return;
            _busy = what; _wrong = null;
            new Thread(() =>
            {
                try { a(); }
                catch (Exception e)
                {
                    Log.Write(what + ": " + e); var x = e; while (x.InnerException != null) x = x.InnerException;
                    _wrong = e is HttpRequestException || x is System.Net.Sockets.SocketException || x is System.Net.WebException ? "Couldn't reach GitHub. Check your internet and try again" : x.Message;
                }
                finally { Look(); _busy = null; }
            }) { IsBackground = true, Name = "package" }.Start();
        }

        // Games that have DLSS 5 keep the file somewhere in their folder. So: the usual places for games, and where NVIDIA's driver keeps its own.
        private void Find()
        {
            Look(); if (HasModel && HasBigger) return; _busy = "Looking for NVIDIA's file on this PC"; var t = System.Diagnostics.Stopwatch.StartNew(); var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in Places())
            {
                var all = Files(d.Key, d.Value, done).Where(Fits).ToList(); done.Add(d.Key);
                if (!HasModel) Best(all, Model, Path.Combine(Run, Model), 0);
                if (!HasBigger) Best(all, Bigger, Path.Combine(Run, "sr", Bigger), 20000000); // (the small ones are from before DLSS 3)
                Look(); if (HasModel && HasBigger) break;
            }
            Log.Write($"looked for NVIDIA's files for {t.Elapsed.TotalSeconds:0.0} s: " + (HasModel ? "found" : "not found"));
        }
        // What no game on this PC has comes from NVIDIA itself.
        private void Fetch()
        {
            string model = Path.Combine(Run, Model), bigger = Path.Combine(Run, "sr", Bigger); var want = new List<KeyValuePair<string, string>>();
            if (!HasModel) want.Add(new KeyValuePair<string, string>(Model, model + ".new")); if (!HasBigger) want.Add(new KeyValuePair<string, string>(Bigger, bigger + ".new")); if (want.Count == 0) return;
            try
            {
                if (Free(_root) < 700000000) throw new Exception("Not enough space on drive " + Path.GetPathRoot(_root) + " for NVIDIA's files (700 MB needed)");
                Log.Write("getting from NVIDIA's GitHub: " + string.Join(", ", want.Select(w => w.Key))); _busy = "Getting NVIDIA's files from its GitHub";
                QuestShade.NvidiaFiles.Get(want, (at, mb) => { _at = at; _busy = $"Getting NVIDIA's files from its GitHub, {at}% of {mb} MB"; }, (name, file) =>
                {
                    _at = -1; _busy = "Checking NVIDIA's files"; if (!Fits(file) || !FromNvidia(file)) throw new Exception("What came isn't signed by NVIDIA, so it's not used");
                    string to = file.Substring(0, file.Length - 4);
                    for (int i = 0; ; i++) try { File.Delete(to); File.Move(file, to); break; } catch (Exception) when (i < 8) { Thread.Sleep(1000); } // (the virus scanner again)
                    Log.Write("using " + name + " " + Number_(to) + " from NVIDIA's GitHub"); Look();
                });
            }
            catch (Exception e) when (HasModel) { Log.Write("no 1080p this time: " + e.GetBaseException().Message); }
            finally { _at = -1; foreach (var w in want) try { File.Delete(w.Value); } catch { } }
        }
        // The newest one that is really from NVIDIA.
        private static void Best(List<string> all, string name, string to, long least)
        {
            foreach (var f in all.Where(f => Path.GetFileName(f).Equals(name, StringComparison.OrdinalIgnoreCase)).OrderByDescending(Number_))
                try { if (new FileInfo(f).Length > least && FromNvidia(f)) { Take(f, to); return; } } catch (Exception e) { Log.Write(f + ": " + e.Message); }
        }
        private static Version Number_(string f) { try { var v = System.Diagnostics.FileVersionInfo.GetVersionInfo(f); return new Version(v.FileMajorPart, v.FileMinorPart, v.FileBuildPart, v.FilePrivatePart); } catch { return new Version(0, 0); } }
        // Some games bring the one for ARM processors too, with the same name. That one doesn't run here.
        private static bool Fits(string file)
        {
            try { using (var f = File.OpenRead(file)) { var b = new byte[4096]; int n = f.Read(b, 0, b.Length), at = BitConverter.ToInt32(b, 60); return at > 0 && at + 6 <= n && b[at] == 'P' && BitConverter.ToUInt16(b, at + 4) == 0x8664; } }
            catch { return false; }
        }

        private static List<KeyValuePair<string, int>> Places() // the folder, and how deep to look
        {
            var l = new List<KeyValuePair<string, int>>();
#if NV_TEST
            if (Environment.GetEnvironmentVariable("NV_TEST_NOGAMES") != null) return l; // (like a PC without such a game)
#endif
            void Add(string d, int deep) { try { if (!string.IsNullOrEmpty(d) && Directory.Exists(d) && !l.Any(x => x.Key.Equals(Path.GetFullPath(d), StringComparison.OrdinalIgnoreCase))) l.Add(new KeyValuePair<string, int>(Path.GetFullPath(d), deep)); } catch { } }
            string Reg(RegistryKey k, string at, string name) { try { using (var x = k.OpenSubKey(at)) return x?.GetValue(name) as string; } catch { return null; } }
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), x86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), all = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), me = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            Add(Path.GetDirectoryName(typeof(Kit).Assembly.Location), 0); Add(Path.Combine(me, "Downloads"), 1);
            foreach (var s in new[] { Reg(Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath"), Reg(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"), Path.Combine(x86, "Steam") })
            {
                if (string.IsNullOrEmpty(s)) continue;
                Add(Path.Combine(s, "steamapps", "common"), 8);
                try { foreach (Match m in Regex.Matches(File.ReadAllText(Path.Combine(s, "steamapps", "libraryfolders.vdf")), "\"path\"\\s+\"([^\"]+)\"")) Add(Path.Combine(m.Groups[1].Value.Replace("\\\\", "\\"), "steamapps", "common"), 8); } catch { }
            }
            Add(Path.Combine(all, "NVIDIA", "NGX", "models"), 6);
            try { foreach (var f in Directory.GetFiles(Path.Combine(all, "Epic", "EpicGamesLauncher", "Data", "Manifests"), "*.item")) { var m = Regex.Match(File.ReadAllText(f), "\"InstallLocation\"\\s*:\\s*\"([^\"]+)\""); if (m.Success) Add(m.Groups[1].Value.Replace("\\\\", "\\"), 8); } } catch { }
            try { using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games")) if (k != null) foreach (var g in k.GetSubKeyNames()) Add(Reg(k, g, "path"), 8); } catch { }
            Add(Path.Combine(pf, "Epic Games"), 8); Add(Path.Combine(pf, "EA Games"), 8); Add(Path.Combine(x86, "Ubisoft", "Ubisoft Game Launcher", "games"), 8);
            try { foreach (var d in DriveInfo.GetDrives()) if (d.DriveType == DriveType.Fixed && d.IsReady) { Add(Path.Combine(d.Name, "XboxGames"), 8); Add(Path.Combine(d.Name, "Games"), 6); } } catch { }
            return l;
        }
        private static IEnumerable<string> Files(string dir, int deep, HashSet<string> done)
        {
            var todo = new Stack<KeyValuePair<string, int>>(); todo.Push(new KeyValuePair<string, int>(dir, deep));
            while (todo.Count > 0)
            {
                var d = todo.Pop(); var fs = new string[0]; if (done.Contains(d.Key)) continue;
                try { fs = Directory.GetFiles(d.Key, "nvngx_dlss*.dll"); } catch { }
                foreach (var f in fs) yield return f;
                if (d.Value == 0) continue;
                try { foreach (var s in new DirectoryInfo(d.Key).EnumerateDirectories()) if ((s.Attributes & FileAttributes.ReparsePoint) == 0) todo.Push(new KeyValuePair<string, int>(s.FullName, d.Value - 1)); } catch { }
            }
        }
        private static void Take(string from, string to)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(to)); File.Copy(from, to + ".part", true); File.Delete(to); File.Move(to + ".part", to);
            Log.Write("using " + Path.GetFileName(from) + " " + Number_(from) + " from " + Path.GetDirectoryName(from));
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
                if (WinVerifyTrust((IntPtr)(-1), ref how, ref t) != 0) { Log.Write("not signed, left alone: " + file); return false; }
                using (var c = X509Certificate.CreateFromSignedFile(file)) return c.Subject.IndexOf("O=NVIDIA Corporation", StringComparison.OrdinalIgnoreCase) >= 0 || c.Subject.IndexOf("O=\"NVIDIA Corporation", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch (Exception e) { Log.Write("couldn't check " + file + ": " + e.Message); return false; }
            finally { Marshal.FreeHGlobal(name); Marshal.FreeHGlobal(info); }
        }

        // ---------- the work itself ----------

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
        [DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint what);

        // null when the finished file is there, or what to tell the player.
        public string Make(string file, bool photo, string settings, string to, Action<float> say, Func<bool> stop)
        {
            if (!Ready) return "DLSS 5 isn't installed on your PC yet";
            foreach (var f in new[] { "limits.py", "render.py", "overlay.py", "local.py" }) Put("engine." + f, Path.Combine(_root, "engine", f)); // newer than in the package
            string job = to + ".job", status = to + ".status"; IntPtr group = IntPtr.Zero; var p = default(Started);
            try
            {
                SetThreadExecutionState(0x80000001); // the PC doesn't go to sleep in the middle of it
                File.WriteAllText(job, $"{{\"file\":{Text(file)},\"photo\":{(photo ? "true" : "false")},\"to\":{Text(to)},\"status\":{Text(status)},\"settings\":{settings}}}", new UTF8Encoding(false));
                // Whatever happens to this program, that one goes with it: it's in a group that Windows closes together.
                group = CreateJobObjectW(IntPtr.Zero, IntPtr.Zero); var l = new Limits { Flags = 0x2000 }; SetInformationJobObject(group, 9, ref l, Marshal.SizeOf<Limits>());
                var s = new Startup { Size = Marshal.SizeOf<Startup>() }; var line = new StringBuilder($"\"{Python}\" -I -W ignore \"{Path.Combine(_root, "engine", "local.py")}\" \"{job}\"");
                if (!CreateProcessW(Python, line, IntPtr.Zero, IntPtr.Zero, false, 0x08000000 | 0x00004000 | 0x4, IntPtr.Zero, Path.Combine(_root, "engine"), ref s, out p)) { Log.Write("Windows error " + Marshal.GetLastWin32Error()); return "The DLSS 5 package doesn't start on your PC"; }
                AssignProcessToJobObject(group, p.Process); ResumeThread(p.Thread);
                string last = "", bad = null; var quiet = System.Diagnostics.Stopwatch.StartNew();
                while (true)
                {
                    bool over = WaitForSingleObject(p.Process, 300) == 0;
                    string t = Read(status);
                    if (t != last) { last = t; quiet.Restart(); }
                    var at = Regex.Match(t, "\"at\":\\s*([0-9.]+)"); if (at.Success && float.TryParse(at.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float k)) say(k);
                    if (over) break;
                    if (stop()) return "Stopped";
                    if (quiet.ElapsedMilliseconds > 180000) return "DLSS 5 got stuck on your PC. Is the graphics card full?";
                }
                GetExitCodeProcess(p.Process, out uint code);
                var err = Regex.Match(last, "\"error\":\\s*\"([^\"]*)\""); if (err.Success) bad = err.Groups[1].Value;
                var why = Regex.Match(last, "\"why\":\\s*\"([^\"]*)\""); if (why.Success) Log.Write("why: " + why.Groups[1].Value);
                if (code != 0) Log.Write($"it ended with 0x{code:X}"); if (code != 0 || !last.Contains("\"done\"") || !File.Exists(to)) return bad ?? $"DLSS 5 closed by itself on your PC. Is the card strong enough?";
                Log.Write(last.Trim()); return null;
            }
            finally
            {
                if (group != IntPtr.Zero) CloseHandle(group); // closes the program too if it's still there
                if (p.Process != IntPtr.Zero) { WaitForSingleObject(p.Process, 3000); CloseHandle(p.Process); CloseHandle(p.Thread); }
                SetThreadExecutionState(0x80000000); try { File.Delete(job); File.Delete(status); } catch { }
            }
        }

        private static void Put(string resource, string file)
        {
            using (var s = typeof(Kit).Assembly.GetManifestResourceStream(resource)) using (var m = new MemoryStream())
            {
                s.CopyTo(m); var b = m.ToArray();
                if (!File.Exists(file) || !File.ReadAllBytes(file).SequenceEqual(b)) File.WriteAllBytes(file, b);
            }
        }
        public static long Free(string at) { try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(at))).AvailableFreeSpace; } catch { return long.MaxValue; } }
        private static string Text(string s) => new JavaScriptSerializer().Serialize(s);
        private static string Read(string f) { try { using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) using (var r = new StreamReader(s)) return r.ReadToEnd(); } catch { return ""; } }
    }
}
