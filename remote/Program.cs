using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace DlssRemote
{
    // DLSS 5 PC Remote Controller. A Quest can't run DLSS 5, so the player's own PC does it: QuestShade on the headset hands over a finished video or photo,
    // this program runs DLSS 5 on it, and the headset gets it back. Everything stays in the home network. The mod's side is src/PcLink.cs.
    internal static class Program
    {
        public const string Name = "DLSS 5 PC Remote Controller";
        public static string Home { get; private set; }
        public static string Version => typeof(Program).Assembly.GetName().Version.ToString(3);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string a, string title);
        [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr w, int how);
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr w);

        [STAThread]
        private static void Main(string[] args)
        {
            int at = Array.IndexOf(args, "--home"); bool test = at >= 0 && at + 1 < args.Length; // (another folder, for trying things out)
            Home = test ? Path.GetFullPath(args[at + 1]) : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "QuestShadeDLSS5");
            using (var one = new Mutex(true, "QuestShade.DlssRemote" + (test ? Home.Replace('\\', '/') : ""), out bool first))
            {
                if (!first)
                {
                    var w = FindWindow(null, Name); if (w != IntPtr.Zero) { ShowWindow(w, 9); SetForegroundWindow(w); } // it's open already: show that one
                    return;
                }
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | (SecurityProtocolType)12288;
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Write("crash: " + e.ExceptionObject);
                Application.ThreadException += (s, e) => Log.Write("window: " + e.Exception);
                try { Directory.CreateDirectory(Home); }
                catch (Exception e) { MessageBox.Show("Can't write to " + Home + "\n" + e.Message, Name); return; }
                Log.Write("---- " + Version + (args.Contains("--quiet") ? " (quiet)" : ""));
                var kit = new Kit(Path.Combine(Home, "package")); var quest = new Quest(Home, kit);
                Application.Run(new Window(kit, quest, args.Contains("--quiet")));
                quest.Quit();
            }
        }
    }

    // What happened, for when something doesn't work. Never the code or the key.
    internal static class Log
    {
        private static readonly object Gate = new object();
        public static string At => Path.Combine(Program.Home, "log.txt");
        public static void Write(string s)
        {
            lock (Gate)
                try
                {
                    var f = new FileInfo(At); if (f.Exists && f.Length > 1000000) { File.Delete(At + ".old"); File.Move(At, At + ".old"); }
                    File.AppendAllText(At, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + s + "\r\n");
                }
                catch { }
        }
    }
}
