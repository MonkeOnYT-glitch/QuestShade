using System;

namespace QuestShade
{
    // After a launch that ended early: puts Android's own account of the last launches in the log (closed by hand, or which kind of crash).
    // An app may read this about itself. Nothing is sent anywhere.
    //
    // Never start another program from inside the game (Process.Start), not even to read a crash report. On Android, .NET 8 wipes the game's
    // own crash handling when it does that (dotnet/runtime #97209): from then on the first harmless "null" error in any mod closes the game.
    // 2.0.26 to 2.0.29 ran logcat here after a crash, so one crash was followed by another on every launch.
    internal static class CrashReport
    {
        // Killed by hand from the headset's menu (or by the headset for memory), not by a crash.
        public static bool ClosedByHand(string exits)
        {
            if (string.IsNullOrEmpty(exits)) return false;
            var first = exits.Split('\n')[0];
            return first.Contains("status=9 ") || first.Contains("reason=10 "); // SIGKILL, USER_REQUESTED
        }

        public static string Exits()
        {
            try { return Read(); }
            catch (Exception e) { return "   Android won't say (" + e.Message + ")"; }
        }

        private static string Read()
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
