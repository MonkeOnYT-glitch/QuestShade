using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Sockets;
using System.Numerics;
using System.Text;

namespace QuestShade
{
    // How a Quest and its own PC talk to each other (DLSS 5 PC Remote Controller). This one file is in the mod and in the PC app (remote/), so both always mean the same.
    // The PC calls the headset, never the other way round: then Windows has no reason to ask about its firewall. Both prove that they know the 12 digits (the first time)
    // or the key they agreed on back then, without ever sending either. After that everything is locked, with new keys for every call.
    // Only the standard parts: X25519, ChaCha20-Poly1305, SHA-256, HMAC, PBKDF2. In plain C#, because the crypto library isn't there on every Quest.
    internal static class PcWire
    {
        public const int Port = 21512, Digits = 12;
        private const byte Ver = 1; private const int Rounds = 300000;
        private static readonly byte[] Magic = Encoding.ASCII.GetBytes("QSPC"), Who = Encoding.ASCII.GetBytes("QSPC?"), Here = Encoding.ASCII.GetBytes("QSPC!");

        public enum No : byte { Nothing, NoCodeWanted, DontKnowYou, Wrong, OtherVersion }
        public sealed class Refused : Exception { public readonly No Why; public Refused(No why) : base("refused: " + why) { Why = why; } }

        // ---------- is there a headset? ----------
        // The PC asks the home network, a headset that has this turned on answers. The question is the longer one of the two, so nobody can use a headset to flood somebody else.

        private const int AskSize = 48, AnswerSize = 40;
        public static byte[] Question(byte[] nonce) { var q = new byte[AskSize]; Who.CopyTo(q, 0); nonce.CopyTo(q, 8); return q; }
        public static byte[] Answer(byte[] q, int n, byte[] head, bool wantsCode, int port)
        {
            if (n != AskSize || !Starts(q, Who)) return null;
            var a = new byte[AnswerSize]; Here.CopyTo(a, 0); a[5] = (byte)(wantsCode ? 1 : 2); a[6] = (byte)(port >> 8); a[7] = (byte)port; Array.Copy(q, 8, a, 8, 16); head.CopyTo(a, 24);
            return a;
        }
        public static bool Answered(byte[] a, int n, byte[] nonce, out byte[] head, out bool wantsCode, out int port)
        {
            head = null; wantsCode = false; port = 0;
            if (n != AnswerSize || !Starts(a, Here) || !Same(Part(a, 8, 16), nonce)) return false;
            head = Part(a, 24, 16); wantsCode = a[5] == 1; port = a[6] << 8 | a[7]; return port > 0;
        }

        // ---------- the call ----------

        // PC side. Either the code (first time) or the key (after that). head is who has to be there, null = whoever it is. next = the key for the next time.
        public static Line Call(Socket s, byte[] me, string code, byte[] key, byte[] want, out byte[] head, out byte[] next)
        {
            s.NoDelay = true; s.ReceiveTimeout = s.SendTimeout = 8000;
            var mine = Random(32); var a = new byte[72]; Magic.CopyTo(a, 0); a[4] = Ver; a[5] = (byte)(key == null ? 1 : 2); me.CopyTo(a, 8); Random(16).CopyTo(a, 24); X25519(mine, Nine).CopyTo(a, 40);
            All(s, a); var b = Read(s, 88);
            if (!Starts(b, Magic)) throw new IOException("that isn't a headset");
            if (b[5] != 0) throw new Refused((No)b[5]);
            if (b[4] != Ver) throw new Refused(No.OtherVersion);
            head = Part(b, 8, 16); if (want != null && !Same(want, head)) throw new Refused(No.DontKnowYou);
            var k = new Keys(X25519(mine, Part(b, 40, 32)), a, b, key ?? Slow(code, head, Part(b, 72, 16)));
            All(s, k.Pc); var c = Read(s, 33);
            if (c[0] != 0 || !Same(Part(c, 1, 32), k.Quest)) throw new Refused(No.Wrong);
            next = k.Next; return new Line(s, k.ToQuest, k.ToPc);
        }

        // Headset side. The PC has to prove itself first. secret: gets (1 = code, 2 = key) and who it is, gives what it has to know.
        public delegate No Secret(int how, byte[] pc, out byte[] secret);
        public static Line Pick(Socket s, byte[] me, byte[] salt, Secret find, out bool byCode, out byte[] pc, out byte[] next)
        {
            s.NoDelay = true; s.ReceiveTimeout = s.SendTimeout = 8000; byCode = false; pc = next = null;
            var a = Read(s, 72); if (!Starts(a, Magic)) throw new IOException("that isn't the PC app");
            byte[] secret = null; pc = Part(a, 8, 16); byCode = a[5] == 1;
            var no = a[4] != Ver ? No.OtherVersion : a[5] != 1 && a[5] != 2 ? No.OtherVersion : find(a[5], pc, out secret);
            var mine = Random(32); var b = new byte[88]; Magic.CopyTo(b, 0); b[4] = Ver; b[5] = (byte)no; me.CopyTo(b, 8);
            if (no == No.Nothing) { Random(16).CopyTo(b, 24); X25519(mine, Nine).CopyTo(b, 40); salt.CopyTo(b, 72); }
            All(s, b); if (no != No.Nothing) throw new Refused(no);
            var k = new Keys(X25519(mine, Part(a, 40, 32)), a, b, secret);
            bool right = Same(Read(s, 32), k.Pc); var d = new byte[33];
            if (right) k.Quest.CopyTo(d, 1); else d[0] = 1;
            All(s, d); if (!right) throw new Refused(No.Wrong);
            next = k.Next; return new Line(s, k.ToPc, k.ToQuest);
        }

        private sealed class Keys
        {
            public readonly byte[] Pc, Quest, ToPc, ToQuest, Next;
            public Keys(byte[] shared, byte[] a, byte[] b, byte[] secret)
            {
                int any = 0; foreach (var x in shared) any |= x; if (any == 0) throw new IOException("bad key");
                var all = new Sha256.Hmac(new Sha256.Hmac(secret).Sum(Join(shared, Sha256.Hash(Join(a, b)))));
                byte[] One(string what) => all.Sum(Encoding.ASCII.GetBytes("QuestShade PC link 1: " + what));
                Pc = One("I am the PC"); Quest = One("I am the headset"); ToPc = One("to the PC"); ToQuest = One("to the headset"); Next = One("the key for next time");
            }
        }

        // The code is short, so getting from it to the key is slow on purpose: trying them all would keep a fast graphics card busy for about a year, and a code is only good until it was used once.
        public static byte[] Slow(string code, byte[] head, byte[] salt) => Sha256.Pbkdf2(Encoding.ASCII.GetBytes(code), Join(Encoding.ASCII.GetBytes("QuestShade DLSS 5 PC"), Join(head, salt)), Rounds, 32);
        public static string NewCode() { ulong n = BitConverter.ToUInt64(Random(8), 0) % 1000000000000UL; return n.ToString("D12", CultureInfo.InvariantCulture); }
        public static string Nice(string code) { var s = new StringBuilder(); for (int i = 0; i < code.Length; i++) { if (i > 0 && i % 4 == 0) s.Append(' '); s.Append(code[i]); } return s.ToString(); }

        // ---------- the line: everything on it is locked ----------

        public sealed class Line : IDisposable
        {
            public const int Most = 1 << 16;
            private readonly Socket _s; private readonly Box _out, _in; private ulong _sent, _got; private readonly byte[] _w = new byte[Most + 21], _r = new byte[Most + 21];
            public Line(Socket s, byte[] send, byte[] get) { _s = s; _out = new Box(send); _in = new Box(get); }
            public int Patience { set { _s.ReceiveTimeout = _s.SendTimeout = value; } } // in milliseconds
            public void Dispose() { try { _s.Close(); } catch { } }

            public void Send(Note n)
            {
                var b = Encoding.UTF8.GetBytes(n.ToString()); if (b.Length > Most) throw new IOException("that note is too long");
                b.CopyTo(_w, 5); Put('N', b.Length);
            }
            public Note Get() { int n = Take(out char what); if (what != 'N') throw new IOException("a note was expected"); return Note.From(Encoding.UTF8.GetString(_r, 5, n)); }
            public Note Ask(Note q) { Send(q); return Get(); }

            public void SendFile(Stream from, long n)
            {
                while (n > 0)
                {
                    int want = (int)Math.Min(n, Most), k = 0;
                    while (k < want) { int x = from.Read(_w, 5 + k, want - k); if (x <= 0) throw new EndOfStreamException("the file got shorter"); k += x; }
                    Put('D', want); n -= want;
                }
            }
            public void GetFile(Stream to, long n)
            {
                while (n > 0)
                {
                    int k = Take(out char what); if (what != 'D' || k == 0 || k > n) throw new IOException("a piece of the file was expected");
                    to.Write(_r, 5, k); n -= k;
                }
            }

            // 4 bytes how long it is, then what it is (1 byte) and the content, both locked, then 16 bytes that show if somebody changed something.
            private void Put(char what, int n)
            {
                int len = n + 1; _w[0] = (byte)(len >> 24); _w[1] = (byte)(len >> 16); _w[2] = (byte)(len >> 8); _w[3] = (byte)len; _w[4] = (byte)what;
                _out.Seal(_w, 4, 4, len, _sent++); PcWire.All(_s, _w, len + 20);
            }
            private int Take(out char what)
            {
                PcWire.Read(_s, _r, 0, 4); int len = _r[0] << 24 | _r[1] << 16 | _r[2] << 8 | _r[3];
                if (len < 1 || len > Most + 1) throw new IOException("broken line");
                PcWire.Read(_s, _r, 4, len + 16);
                if (!_in.Open(_r, 4, 4, len, _got++)) throw new IOException("broken line");
                what = (char)_r[4]; return len - 1;
            }
        }

        // What they say to each other: one "name=value" per line, the first one is what it's about.
        public sealed class Note
        {
            private readonly Dictionary<string, string> _d = new Dictionary<string, string>(); private readonly List<string> _order = new List<string>();
            public Note() { }
            public Note(string what) { this["do"] = what; }
            public string What => this["do"] ?? "";
            public string this[string k]
            {
                get { return _d.TryGetValue(k, out var v) ? v : null; }
                set { if (!_d.ContainsKey(k)) _order.Add(k); _d[k] = (value ?? "").Replace('\r', ' ').Replace('\n', ' '); }
            }
            public Note With(string k, string v) { this[k] = v; return this; }
            public Note With(string k, long v) { this[k] = v.ToString(CultureInfo.InvariantCulture); return this; }
            public long Number(string k) { return long.TryParse(this[k], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v) ? v : 0; }
            public bool Yes(string k) => this[k] == "1";
            public override string ToString() { var s = new StringBuilder(); foreach (var k in _order) s.Append(k).Append('=').Append(_d[k]).Append('\n'); return s.ToString(); }
            public static Note From(string t)
            {
                var n = new Note();
                foreach (var l in t.Split('\n')) { int i = l.IndexOf('='); if (i > 0) n[l.Substring(0, i)] = l.Substring(i + 1); }
                return n;
            }
        }

        // ---------- small things ----------

        // Guids come from the system's own random source, on every system.
        public static byte[] Random(int n)
        {
            var seed = new byte[64]; for (int i = 0; i < 4; i++) Guid.NewGuid().ToByteArray().CopyTo(seed, i * 16);
            var r = Sha256.Hash(seed); return n == 32 ? r : Part(r, 0, n);
        }
        public static string Hex(byte[] b) { var s = new StringBuilder(); foreach (var x in b) s.Append(x.ToString("x2")); return s.ToString(); }
        public static byte[] Hex(string s)
        {
            if (s == null || s.Length % 2 != 0) return null;
            var b = new byte[s.Length / 2]; for (int i = 0; i < b.Length; i++) if (!byte.TryParse(s.Substring(i * 2, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out b[i])) return null;
            return b;
        }
        public static bool Same(byte[] a, byte[] b) { if (a == null || b == null || a.Length != b.Length) return false; int d = 0; for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i]; return d == 0; }
        private static bool Starts(byte[] a, byte[] with) { for (int i = 0; i < with.Length; i++) if (a[i] != with[i]) return false; return true; }
        public static byte[] Part(byte[] a, int at, int n) { var r = new byte[n]; Array.Copy(a, at, r, 0, n); return r; }
        private static byte[] Join(byte[] a, byte[] b) { var r = new byte[a.Length + b.Length]; a.CopyTo(r, 0); b.CopyTo(r, a.Length); return r; }

        private static void All(Socket s, byte[] b) => All(s, b, b.Length);
        private static void All(Socket s, byte[] b, int n) { for (int at = 0; at < n;) at += s.Send(b, at, n - at, SocketFlags.None); }
        private static byte[] Read(Socket s, int n) { var b = new byte[n]; Read(s, b, 0, n); return b; }
        private static void Read(Socket s, byte[] b, int at, int n) { while (n > 0) { int k = s.Receive(b, at, n, SocketFlags.None); if (k <= 0) throw new EndOfStreamException("the other side hung up"); at += k; n -= k; } }

        // ---------- X25519 (RFC 7748): both get the same secret, nobody who listens does ----------

        private static readonly BigInteger P = BigInteger.Pow(2, 255) - 19; public static readonly byte[] Nine = { 9, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
        private static BigInteger Up(BigInteger v) { v %= P; return v.Sign < 0 ? v + P : v; }
        public static byte[] X25519(byte[] secret, byte[] point)
        {
            var k = (byte[])secret.Clone(); k[0] &= 248; k[31] &= 127; k[31] |= 64;
            var u = new byte[33]; point.CopyTo(u, 0); u[31] &= 127; // (the 33rd byte keeps the number positive)
            BigInteger x1 = Up(new BigInteger(u)), x2 = 1, z2 = 0, x3 = x1, z3 = 1, t; int swap = 0;
            for (int i = 254; i >= 0; i--)
            {
                int bit = k[i >> 3] >> (i & 7) & 1;
                if ((swap ^ bit) == 1) { t = x2; x2 = x3; x3 = t; t = z2; z2 = z3; z3 = t; }
                swap = bit;
                BigInteger a = x2 + z2, aa = a * a % P, b = Up(x2 - z2), bb = b * b % P, e = Up(aa - bb), da = Up(x3 - z3) * a % P, cb = (x3 + z3) * b % P, p = da + cb, m = Up(da - cb);
                x3 = p * p % P; z3 = x1 * (m * m % P) % P; x2 = aa * bb % P; z2 = e * (aa + 121665 * e % P) % P;
            }
            if (swap == 1) { x2 = x3; z2 = z3; }
            var o = (x2 * BigInteger.ModPow(z2, P - 2, P) % P).ToByteArray(); var r = new byte[32]; Array.Copy(o, r, Math.Min(32, o.Length)); return r;
        }

        // ---------- ChaCha20-Poly1305 (RFC 8439): locks a piece and notices any change ----------

        internal sealed class Box
        {
            private readonly uint[] _k = new uint[8];
            public Box(byte[] key) { Buffer.BlockCopy(key, 0, _k, 0, 32); }

            // Locks n bytes at b[at], with the "extra" bytes right in front of them only protected against changes. The 16 check bytes go behind it. Never use a number twice.
            public unsafe void Seal(byte[] b, int at, int extra, int n, ulong number)
            {
                if (at < extra || n < 0 || at + n + 16 > b.Length) throw new ArgumentException();
                fixed (byte* p = b) { ChaCha(_k, number, 1, p + at, n); Check(number, p + at - extra, extra, p + at, n, p + at + n); }
            }
            public unsafe bool Open(byte[] b, int at, int extra, int n, ulong number)
            {
                if (at < extra || n < 0 || at + n + 16 > b.Length) throw new ArgumentException();
                fixed (byte* p = b)
                {
                    byte* want = stackalloc byte[16]; Check(number, p + at - extra, extra, p + at, n, want);
                    int d = 0; for (int i = 0; i < 16; i++) d |= want[i] ^ p[at + n + i];
                    if (d != 0) return false;
                    ChaCha(_k, number, 1, p + at, n); return true;
                }
            }
            private unsafe void Check(ulong number, byte* extra, int ne, byte* text, int n, byte* to)
            {
                byte* k = stackalloc byte[64]; for (int i = 0; i < 64; i++) k[i] = 0;
                ChaCha(_k, number, 0, k, 64);
                var y = new Poly(k); y.Add(extra, ne); y.Add(text, n);
                ulong* l = stackalloc ulong[2]; l[0] = (ulong)ne; l[1] = (ulong)n; y.Add((byte*)l, 16); y.End(to);
            }

            private static unsafe void ChaCha(uint[] key, ulong number, uint block, byte* p, int n)
            {
                byte* last = stackalloc byte[64];
                fixed (uint* k = key)
                    while (n > 0)
                    {
                        uint a = 0x61707865, b = 0x3320646e, c = 0x79622d32, d = 0x6b206574, e = k[0], f = k[1], g = k[2], h = k[3], i = k[4], j = k[5], l = k[6], m = k[7], q = block, r = 0, s = (uint)number, t = (uint)(number >> 32);
                        for (int x = 0; x < 10; x++)
                        {
                            a += e; q ^= a; q = q << 16 | q >> 16; i += q; e ^= i; e = e << 12 | e >> 20; a += e; q ^= a; q = q << 8 | q >> 24; i += q; e ^= i; e = e << 7 | e >> 25;
                            b += f; r ^= b; r = r << 16 | r >> 16; j += r; f ^= j; f = f << 12 | f >> 20; b += f; r ^= b; r = r << 8 | r >> 24; j += r; f ^= j; f = f << 7 | f >> 25;
                            c += g; s ^= c; s = s << 16 | s >> 16; l += s; g ^= l; g = g << 12 | g >> 20; c += g; s ^= c; s = s << 8 | s >> 24; l += s; g ^= l; g = g << 7 | g >> 25;
                            d += h; t ^= d; t = t << 16 | t >> 16; m += t; h ^= m; h = h << 12 | h >> 20; d += h; t ^= d; t = t << 8 | t >> 24; m += t; h ^= m; h = h << 7 | h >> 25;
                            a += f; t ^= a; t = t << 16 | t >> 16; l += t; f ^= l; f = f << 12 | f >> 20; a += f; t ^= a; t = t << 8 | t >> 24; l += t; f ^= l; f = f << 7 | f >> 25;
                            b += g; q ^= b; q = q << 16 | q >> 16; m += q; g ^= m; g = g << 12 | g >> 20; b += g; q ^= b; q = q << 8 | q >> 24; m += q; g ^= m; g = g << 7 | g >> 25;
                            c += h; r ^= c; r = r << 16 | r >> 16; i += r; h ^= i; h = h << 12 | h >> 20; c += h; r ^= c; r = r << 8 | r >> 24; i += r; h ^= i; h = h << 7 | h >> 25;
                            d += e; s ^= d; s = s << 16 | s >> 16; j += s; e ^= j; e = e << 12 | e >> 20; d += e; s ^= d; s = s << 8 | s >> 24; j += s; e ^= j; e = e << 7 | e >> 25;
                        }
                        uint* o = (uint*)p; bool part = n < 64;
                        if (part) { for (int x = 0; x < n; x++) last[x] = p[x]; for (int x = n; x < 64; x++) last[x] = 0; o = (uint*)last; }
                        o[0] ^= a + 0x61707865; o[1] ^= b + 0x3320646e; o[2] ^= c + 0x79622d32; o[3] ^= d + 0x6b206574; o[4] ^= e + k[0]; o[5] ^= f + k[1]; o[6] ^= g + k[2]; o[7] ^= h + k[3];
                        o[8] ^= i + k[4]; o[9] ^= j + k[5]; o[10] ^= l + k[6]; o[11] ^= m + k[7]; o[12] ^= q + block; o[13] ^= r; o[14] ^= s + (uint)number; o[15] ^= t + (uint)(number >> 32);
                        if (part) for (int x = 0; x < n; x++) p[x] = last[x];
                        block++; p += 64; n -= 64;
                    }
            }

            private unsafe struct Poly
            {
                private readonly uint _r0, _r1, _r2, _r3, _r4, _p0, _p1, _p2, _p3; private uint _h0, _h1, _h2, _h3, _h4;
                public Poly(byte* k)
                {
                    uint* t = (uint*)k; _h0 = _h1 = _h2 = _h3 = _h4 = 0;
                    _r0 = t[0] & 0x3ffffff; _r1 = (t[0] >> 26 | t[1] << 6) & 0x3ffff03; _r2 = (t[1] >> 20 | t[2] << 12) & 0x3ffc0ff; _r3 = (t[2] >> 14 | t[3] << 18) & 0x3f03fff; _r4 = t[3] >> 8 & 0x00fffff;
                    _p0 = t[4]; _p1 = t[5]; _p2 = t[6]; _p3 = t[7];
                }
                // Always whole blocks of 16, the last one filled up with zeros (that is how the standard wants it here).
                public void Add(byte* m, int n)
                {
                    uint* last = stackalloc uint[4];
                    ulong r0 = _r0, r1 = _r1, r2 = _r2, r3 = _r3, r4 = _r4, s1 = r1 * 5, s2 = r2 * 5, s3 = r3 * 5, s4 = r4 * 5; uint h0 = _h0, h1 = _h1, h2 = _h2, h3 = _h3, h4 = _h4;
                    for (; n > 0; m += 16, n -= 16)
                    {
                        uint* t = (uint*)m;
                        if (n < 16) { last[0] = last[1] = last[2] = last[3] = 0; for (int i = 0; i < n; i++) ((byte*)last)[i] = m[i]; t = last; }
                        h0 += t[0] & 0x3ffffff; h1 += (t[0] >> 26 | t[1] << 6) & 0x3ffffff; h2 += (t[1] >> 20 | t[2] << 12) & 0x3ffffff; h3 += (t[2] >> 14 | t[3] << 18) & 0x3ffffff; h4 += t[3] >> 8 | 1 << 24;
                        ulong d0 = h0 * r0 + h1 * s4 + h2 * s3 + h3 * s2 + h4 * s1, d1 = h0 * r1 + h1 * r0 + h2 * s4 + h3 * s3 + h4 * s2, d2 = h0 * r2 + h1 * r1 + h2 * r0 + h3 * s4 + h4 * s3,
                              d3 = h0 * r3 + h1 * r2 + h2 * r1 + h3 * r0 + h4 * s4, d4 = h0 * r4 + h1 * r3 + h2 * r2 + h3 * r1 + h4 * r0;
                        d1 += d0 >> 26; h0 = (uint)d0 & 0x3ffffff; d2 += d1 >> 26; h1 = (uint)d1 & 0x3ffffff; d3 += d2 >> 26; h2 = (uint)d2 & 0x3ffffff; d4 += d3 >> 26; h3 = (uint)d3 & 0x3ffffff;
                        h0 += (uint)(d4 >> 26) * 5; h4 = (uint)d4 & 0x3ffffff; h1 += h0 >> 26; h0 &= 0x3ffffff;
                    }
                    _h0 = h0; _h1 = h1; _h2 = h2; _h3 = h3; _h4 = h4;
                }
                public void End(byte* to)
                {
                    uint h0 = _h0, h1 = _h1, h2 = _h2, h3 = _h3, h4 = _h4, c;
                    c = h1 >> 26; h1 &= 0x3ffffff; h2 += c; c = h2 >> 26; h2 &= 0x3ffffff; h3 += c; c = h3 >> 26; h3 &= 0x3ffffff; h4 += c; c = h4 >> 26; h4 &= 0x3ffffff; h0 += c * 5; c = h0 >> 26; h0 &= 0x3ffffff; h1 += c;
                    // minus 2^130 - 5 if it's at least that much
                    uint g0 = h0 + 5; c = g0 >> 26; g0 &= 0x3ffffff; uint g1 = h1 + c; c = g1 >> 26; g1 &= 0x3ffffff; uint g2 = h2 + c; c = g2 >> 26; g2 &= 0x3ffffff; uint g3 = h3 + c; c = g3 >> 26; g3 &= 0x3ffffff; uint g4 = unchecked(h4 + c - (1 << 26));
                    uint keep = (uint)((int)g4 >> 31), take = ~keep;
                    h0 = h0 & keep | g0 & take; h1 = h1 & keep | g1 & take; h2 = h2 & keep | g2 & take; h3 = h3 & keep | g3 & take; h4 = h4 & keep | g4 & take;
                    ulong f = (ulong)(h0 | h1 << 26) + _p0; uint* o = (uint*)to; o[0] = (uint)f;
                    f = (ulong)(h1 >> 6 | h2 << 20) + _p1 + (f >> 32); o[1] = (uint)f; f = (ulong)(h2 >> 12 | h3 << 14) + _p2 + (f >> 32); o[2] = (uint)f; f = (ulong)(h3 >> 18 | h4 << 8) + _p3 + (f >> 32); o[3] = (uint)f;
                }
            }
        }
    }
}
