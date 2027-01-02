using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;

namespace QuestShade
{
    // NVIDIA's own files for DLSS 5. Only NVIDIA may hand them out, so they're never in our downloads. NVIDIA does that itself: they're part of RTX Remix, free on its
    // GitHub. This takes just these files out of NVIDIA's download (219 of 557 MB), from there straight to the player's PC. The mod on PC and the app in remote/ both use it.
    // Whoever calls this still checks that NVIDIA really signed them.
    internal static class NvidiaFiles
    {
#if NV_TEST
        private static readonly string Url = Environment.GetEnvironmentVariable("NV_TEST_URL") ?? Remix; private const string Remix =
#else
        private const string Url =
#endif
            "https://github.com/NVIDIAGameWorks/rtx-remix/releases/download/remix-1.6.1/rtx-remix-for-x64-games-release-remix-1.6.1.zip";
        public const int MB = 219; // both files, packed

        private sealed class Gone : Exception { public Gone(string s) : base(s) { } }
        private sealed class Entry { public string Name; public uint Crc; public long Packed, Size, At; public int How; }

        // want: the files' names, and the new file each one is written to. say: how far it is, percent of how many MB. ready: this one is complete.
        public static void Get(List<KeyValuePair<string, string>> want, Action<int, int> say, Action<string, string> ready)
        {
            using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) })
            {
                long all; using (var f = new Far(http, 0, 1)) { f.ReadByte(); all = f.Whole; }
                var list = Contents(http, all); var mine = want.Select(w => list.FirstOrDefault(e => Path.GetFileName(e.Name).Equals(w.Key, StringComparison.OrdinalIgnoreCase) && e.Name.IndexOf("arm64", StringComparison.OrdinalIgnoreCase) < 0) ?? throw new Gone(w.Key + " isn't in NVIDIA's download")).ToList();
                long total = Math.Max(1, mine.Sum(e => e.Packed)), here = 0; var b = new byte[1 << 17];
                for (int k = 0; k < mine.Count; k++)
                {
                    var e = mine[k];
                    using (var far = new Far(http, e.At, Math.Min(all, e.At + 30 + 2 * 65535 + e.Packed)))
                    {
                        var h = Exactly(far, 30); if (BitConverter.ToUInt32(h, 0) != 0x04034b50) throw new IOException("NVIDIA's download looks different than expected");
                        Exactly(far, BitConverter.ToUInt16(h, 26) + BitConverter.ToUInt16(h, 28)); far.End = far.At + e.Packed;
                        far.Got = n => { here += n; say((int)(here * 100 / total), (int)(total / 1000000)); };
                        Directory.CreateDirectory(Path.GetDirectoryName(want[k].Value)); long size = 0; uint crc = 0xFFFFFFFF; int c;
                        using (var z = e.How == 8 ? new DeflateStream(far, CompressionMode.Decompress) : (Stream)far) using (var f = File.Create(want[k].Value))
                            try { while ((c = z.Read(b, 0, b.Length)) > 0) { if ((size += c) > e.Size) break; f.Write(b, 0, c); for (int i = 0; i < c; i++) crc = Table[(byte)(crc ^ b[i])] ^ (crc >> 8); } }
                            catch (InvalidDataException) { size = -1; }
                        if (size != e.Size || ~crc != e.Crc) throw new IOException("The download is damaged. Try again");
                    }
                    ready(want[k].Key, want[k].Value);
                }
            }
        }

        // The list at the end of a zip file.
        private static List<Entry> Contents(HttpClient http, long all)
        {
            byte[] Part(long from, long to) { using (var f = new Far(http, from, to)) return Exactly(f, (int)(to - from)); }
            var tail = Part(Math.Max(0, all - 65557), all); int e = tail.Length - 22; while (e >= 0 && BitConverter.ToUInt32(tail, e) != 0x06054b50) e--;
            if (e < 0) throw new IOException("NVIDIA's download looks different than expected");
            long at = BitConverter.ToUInt32(tail, e + 16), len = BitConverter.ToUInt32(tail, e + 12); if (at + len > all || len > 50000000) throw new IOException("NVIDIA's download looks different than expected");
            var d = Part(at, at + len); var l = new List<Entry>();
            for (int p = 0; p + 46 <= d.Length && BitConverter.ToUInt32(d, p) == 0x02014b50;)
            {
                int n = BitConverter.ToUInt16(d, p + 28); if (p + 46 + n > d.Length) break;
                l.Add(new Entry { How = BitConverter.ToUInt16(d, p + 10), Crc = BitConverter.ToUInt32(d, p + 16), Packed = BitConverter.ToUInt32(d, p + 20), Size = BitConverter.ToUInt32(d, p + 24), At = BitConverter.ToUInt32(d, p + 42), Name = Encoding.UTF8.GetString(d, p + 46, n) });
                p += 46 + n + BitConverter.ToUInt16(d, p + 30) + BitConverter.ToUInt16(d, p + 32);
            }
            return l;
        }
        private static byte[] Exactly(Stream s, int n) { var b = new byte[n]; for (int k = 0, x; k < n; k += x) if ((x = s.Read(b, k, n - k)) <= 0) throw new IOException("The download is damaged. Try again"); return b; }

        private static readonly uint[] Table = Enumerable.Range(0, 256).Select(i => { uint c = (uint)i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; return c; }).ToArray();

        // A piece of a file on GitHub, read from front to back. When the connection breaks or nothing comes any more, it goes on right where it was.
        private sealed class Far : Stream
        {
            private readonly HttpClient _http; private HttpResponseMessage _a; private Stream _s; private byte[] _b; private int _broke;
            public long At, End, Whole; public Action<int> Got;
            public Far(HttpClient http, long from, long to) { _http = http; At = from; End = to; }

            private void Open()
            {
                var q = new HttpRequestMessage(HttpMethod.Get, Url); q.Headers.Range = new RangeHeaderValue(At, End - 1);
                _a = _http.SendAsync(q, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult(); int code = (int)_a.StatusCode;
                if (code == 404 || code == 410) throw new Gone("NVIDIA's download isn't there any more. Games with DLSS 5 have the file too: install one, then try again");
                if (code != 206 || _a.Content.Headers.ContentRange?.From != At) throw new IOException("NVIDIA's GitHub answered " + code + ". Try again later");
                Whole = _a.Content.Headers.ContentRange.Length ?? 0; _s = _a.Content.ReadAsStreamAsync().GetAwaiter().GetResult(); _b = new byte[1 << 17];
            }
            private void Shut() { try { _s?.Dispose(); } catch { } try { _a?.Dispose(); } catch { } _s = null; _a = null; }

            public override int Read(byte[] b, int o, int n)
            {
                if (n <= 0 || At >= End) return 0;
                int k;
                while (true)
                    try
                    {
                        if (_s == null) Open();
                        var t = _s.ReadAsync(_b, 0, (int)Math.Min(Math.Min(n, _b.Length), End - At)); if (!t.Wait(20000)) throw new IOException("Nothing came from GitHub any more. Try again");
                        k = t.Result; if (k <= 0) throw new IOException("The connection to GitHub broke. Try again");
                        break;
                    }
                    catch (Exception e) when (!(e is Gone) && ++_broke < 6) { Shut(); Thread.Sleep(_broke * 1000); }
                Buffer.BlockCopy(_b, 0, b, o, k); At += k; _broke = 0; Got?.Invoke(k); return k;
            }
            protected override void Dispose(bool all) { Shut(); base.Dispose(all); }
            public override bool CanRead => true; public override bool CanSeek => false; public override bool CanWrite => false; public override long Length => throw new NotSupportedException();
            public override long Position { get => At; set => throw new NotSupportedException(); }
            public override void Flush() { } public override long Seek(long o, SeekOrigin w) => throw new NotSupportedException(); public override void SetLength(long v) => throw new NotSupportedException(); public override void Write(byte[] b, int o, int n) => throw new NotSupportedException();
        }
    }
}
