// Finds faces with the detector that is part of Windows. No network, no files.
// stdin: int32 width, int32 height, then width*height grey bytes, again and again. stdout: int32 count, then count * (x, y, w, h) int32.
using System; using System.IO; using System.Runtime.InteropServices.WindowsRuntime; using System.Threading;
using Windows.Foundation; using Windows.Graphics.Imaging; using Windows.Media.FaceAnalysis;
static class P {
    static T Wait<T>(IAsyncOperation<T> op) {
        using (var done = new ManualResetEventSlim()) { op.Completed = (a, b) => done.Set(); done.Wait(); }
        return op.GetResults();
    }
    static bool Fill(Stream s, byte[] b, int n) { int at = 0; while (at < n) { int k = s.Read(b, at, n - at); if (k <= 0) return false; at += k; } return true; }
    static int Main() {
        try {
            var i = Console.OpenStandardInput(); var o = Console.OpenStandardOutput(); var head = new byte[8]; byte[] px = null;
            var d = Wait(FaceDetector.CreateAsync());
            while (Fill(i, head, 8)) {
                int w = BitConverter.ToInt32(head, 0), h = BitConverter.ToInt32(head, 4);
                if (w < 32 || h < 32 || w > 4096 || h > 4096) return 2;
                if (px == null || px.Length != w * h) px = new byte[w * h];
                if (!Fill(i, px, px.Length)) return 0;
                d.MinDetectableFaceSize = new BitmapSize { Width = 24, Height = 24 };
                using (var b = SoftwareBitmap.CreateCopyFromBuffer(px.AsBuffer(), BitmapPixelFormat.Gray8, w, h)) {
                    var f = Wait(d.DetectFacesAsync(b)); var m = new MemoryStream(); var r = new BinaryWriter(m); int n = Math.Min(f.Count, 16); r.Write(n);
                    for (int k = 0; k < n; k++) { var q = f[k].FaceBox; r.Write((int)q.X); r.Write((int)q.Y); r.Write((int)q.Width); r.Write((int)q.Height); }
                    var a = m.ToArray(); o.Write(a, 0, a.Length); o.Flush();
                }
            }
            return 0;
        } catch (Exception e) { Console.Error.WriteLine(e.GetType().Name + ": " + e.Message); return 1; }
    }
}
