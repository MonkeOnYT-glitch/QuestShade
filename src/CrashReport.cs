using System;
using System.Diagnostics;
using System.Threading;

namespace QuestShade
{
    // After a launch that ended early: puts Android's own account of it in the log (why the game was closed, and for a crash which library and
    // function it was in). An app may read these about itself. Nothing is sent anywhere.
    internal static class CrashReport
    {
        public static void LogLast()
        {
            new Thread(() =>
            {
                try { Mod.Log.Msg("Last launches, says Android:\n" + Exits()); }
                catch (Exception e) { Mod.Log.Msg("Last launches: Android won't say (" + e.Message + ")"); }
                try
                {
                    var l = CrashText.Newest(Crashes());
                    Mod.Log.Msg(l.Count == 0 ? "Last crash: Android kept no report" : "Last crash report:\n   " + string.Join("\n   ", l));
                }
                catch (Exception e) { Mod.Log.Msg("Last crash: couldn't read the report (" + e.Message + ")"); }
            }) { IsBackground = true, Name = "QS crash report" }.Start();
        }

        private static string Crashes()
        {
            var psi = new ProcessStartInfo("/system/bin/logcat", "-b crash -d -v raw -t 1500") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
            using var p = Process.Start(psi);
            if (p == null) throw new Exception("logcat didn't start");
            var s = p.StandardOutput.ReadToEnd();
            p.WaitForExit(5000);
            return s;
        }

        private static string Exits()
        {
            if (!Jni.Init()) throw new Exception("no Java");
            var e = Jni.Attach(out bool attached);
            try
            {
                e.PushFrame(32);
                try
                {
                    var at = e.Class("android/app/ActivityThread");
                    var app = e.CallStaticObject(at, e.StaticMethod(at, "currentApplication", "()Landroid/app/Application;"), "currentApplication");
                    if (app == IntPtr.Zero) throw new Exception("no Application yet");
                    var name = e.Str("activity");
                    var am = e.CallObject(app, e.Method(e.Class("android/content/Context"), "getSystemService", "(Ljava/lang/String;)Ljava/lang/Object;"), "getSystemService", Jni.O(name));
                    if (am == IntPtr.Zero) throw new Exception("no ActivityManager");
                    var list = e.CallObject(am, e.Method(e.Class("android/app/ActivityManager"), "getHistoricalProcessExitReasons", "(Ljava/lang/String;II)Ljava/util/List;"), "exit reasons", 0L, 0L, 3L);
                    if (list == IntPtr.Zero) throw new Exception("no list");
                    var lc = e.Class("java/util/List");
                    int n = e.CallInt(list, e.Method(lc, "size", "()I"), "size");
                    var get = e.Method(lc, "get", "(I)Ljava/lang/Object;"); var str = e.Method(e.Class("java/lang/Object"), "toString", "()Ljava/lang/String;");
                    var sb = new System.Text.StringBuilder();
                    for (int i = 0; i < n && i < 3; i++)
                    {
                        var o = e.CallObject(list, get, "get", (long)i);
                        if (sb.Length > 0) sb.Append('\n');
                        sb.Append("   ").Append(o == IntPtr.Zero ? "?" : e.Text(e.CallObject(o, str, "toString")));
                    }
                    return n == 0 ? "   nothing kept" : sb.ToString();
                }
                finally { e.PopFrame(); }
            }
            finally { if (attached) Jni.Detach(); }
        }
    }
}
