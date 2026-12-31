using System;

namespace QuestShade
{
    // Shows a photo or video that was saved as a plain file in the Quest gallery. Only needed when the normal way (PhotoSaver.Store) didn't work.
    // Asks Android directly: starting a program for it (Process.Start) breaks the game, see CrashReport.
    internal static class MediaScan
    {
        private static bool _broken;
        public static string Notice;

        public static string QuestName(string ext, DateTime t, string tag = null)
            => $"{(Plat.PC ? "BONELAB" : "com.StressLevelZero.BONELAB")}-{t:yyyyMMdd-HHmmss}{(t.Millisecond > 0 && ext == "png" ? "-" + t.Millisecond.ToString("000") : "")}{tag}.{ext}";

        public static void Scan(string path)
        {
            if (Plat.PC || _broken || string.IsNullOrEmpty(path)) return;
            System.Threading.Tasks.Task.Run(() =>
            {
                try { Ask(path); Mod.Log.Msg("Gallery: added " + System.IO.Path.GetFileName(path)); }
                catch (Exception e) { _broken = true; Mod.Log.Warning("Gallery: couldn't add to the Quest gallery (" + e.Message + ")"); }
            });
        }

        private static void Ask(string path)
        {
            if (!Jni.Init()) throw new Exception("no Java");
            var e = Jni.Attach(out bool attached);
            try
            {
                e.PushFrame(16);
                try
                {
                    var at = e.Class("android/app/ActivityThread");
                    var app = e.CallStaticObject(at, e.StaticMethod(at, "currentApplication", "()Landroid/app/Application;"), "currentApplication");
                    if (app == IntPtr.Zero) throw new Exception("no Application yet");
                    var ms = e.Class("android/media/MediaScannerConnection");
                    var scan = e.StaticMethod(ms, "scanFile", "(Landroid/content/Context;[Ljava/lang/String;[Ljava/lang/String;Landroid/media/MediaScannerConnection$OnScanCompletedListener;)V");
                    e.CallStaticVoid(ms, scan, "scanFile", Jni.O(app), Jni.O(e.OneString(e.Str(path))), 0L, 0L);
                }
                finally { e.PopFrame(); }
            }
            finally { if (attached) Jni.Detach(); }
        }
    }
}
