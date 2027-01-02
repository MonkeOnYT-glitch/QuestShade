using System;

namespace QuestShade
{
    // SHA-256, HMAC and PBKDF2 (the standard ones) without any system library. Also part of the PC app (remote/), so nothing newer than .NET Framework in here.
    internal static class Sha256
    {
        private static readonly uint[] K = Roots(64, 3), H0 = Roots(8, 2);

        // The constants are the fractions of the square / cube roots of the first primes.
        private static uint[] Roots(int count, int root)
        {
            var r = new uint[count]; int n = 0;
            for (int p = 2; n < count; p++)
            {
                bool prime = true; for (int d = 2; d * d <= p; d++) if (p % d == 0) { prime = false; break; }
                if (!prime) continue;
                // Whole-number root of p * 2^(32 * root), then its low 32 bits.
                var target = new System.Numerics.BigInteger(p) << (32 * root);
                System.Numerics.BigInteger lo = 0, hi = System.Numerics.BigInteger.One << 40;
                while (hi - lo > 1) { var mid = (lo + hi) >> 1; if (System.Numerics.BigInteger.Pow(mid, root) <= target) lo = mid; else hi = mid; }
                r[n++] = (uint)(lo & uint.MaxValue);
            }
            return r;
        }

        private static uint R(uint x, int n) => (x >> n) | (x << (32 - n));

        private static void Block(uint[] h, uint[] w)
        {
            for (int i = 16; i < 64; i++)
            {
                uint a0 = w[i - 15], a1 = w[i - 2];
                w[i] = w[i - 16] + (R(a0, 7) ^ R(a0, 18) ^ (a0 >> 3)) + w[i - 7] + (R(a1, 17) ^ R(a1, 19) ^ (a1 >> 10));
            }
            uint a = h[0], b = h[1], c = h[2], d = h[3], e = h[4], f = h[5], g = h[6], q = h[7];
            for (int i = 0; i < 64; i++)
            {
                uint t1 = q + (R(e, 6) ^ R(e, 11) ^ R(e, 25)) + ((e & f) ^ (~e & g)) + K[i] + w[i];
                uint t2 = (R(a, 2) ^ R(a, 13) ^ R(a, 22)) + ((a & b) ^ (a & c) ^ (b & c));
                q = g; g = f; f = e; e = d + t1; d = c; c = b; b = a; a = t1 + t2;
            }
            h[0] += a; h[1] += b; h[2] += c; h[3] += d; h[4] += e; h[5] += f; h[6] += g; h[7] += q;
        }

        private static void Finish(uint[] h, byte[] data, int before)
        {
            int total = (data.Length + 9 + 63) / 64 * 64; var p = new byte[total];
            Array.Copy(data, p, data.Length); p[data.Length] = 0x80;
            ulong bits = (ulong)(data.Length + before) * 8;
            for (int i = 0; i < 8; i++) p[total - 1 - i] = (byte)(bits >> (8 * i));
            var w = new uint[64];
            for (int o = 0; o < total; o += 64) { for (int i = 0; i < 16; i++) w[i] = (uint)(p[o + i * 4] << 24 | p[o + i * 4 + 1] << 16 | p[o + i * 4 + 2] << 8 | p[o + i * 4 + 3]); Block(h, w); }
        }

        private static byte[] Bytes(uint[] h) { var r = new byte[32]; for (int i = 0; i < 32; i++) r[i] = (byte)(h[i >> 2] >> (24 - 8 * (i & 3))); return r; }

        public static byte[] Hash(byte[] data) { var h = (uint[])H0.Clone(); Finish(h, data, 0); return Bytes(h); }

        internal sealed class Hmac
        {
            public readonly uint[] In = (uint[])H0.Clone(), Out = (uint[])H0.Clone();
            public Hmac(byte[] key)
            {
                if (key.Length > 64) key = Hash(key);
                var a = new uint[64]; var b = new uint[64];
                for (int i = 0; i < 16; i++)
                {
                    uint v = 0; for (int j = 0; j < 4; j++) { int at = i * 4 + j; v = v << 8 | (at < key.Length ? key[at] : (uint)0); }
                    a[i] = v ^ 0x36363636; b[i] = v ^ 0x5c5c5c5c;
                }
                Block(In, a); Block(Out, b);
            }
            public byte[] Sum(byte[] data)
            {
                var h = (uint[])In.Clone(); Finish(h, data, 64);
                var o = (uint[])Out.Clone(); Finish(o, Bytes(h), 64);
                return Bytes(o);
            }
        }

        public static byte[] Pbkdf2(byte[] pass, byte[] salt, int rounds, int length)
        {
            var mac = new Hmac(pass); var res = new byte[length]; var w = new uint[64]; var h = new uint[8];
            for (int block = 1, at = 0; at < length; block++)
            {
                var first = new byte[salt.Length + 4]; Array.Copy(salt, first, salt.Length); first[salt.Length + 3] = (byte)block;
                var ub = mac.Sum(first); var u = new uint[8]; var t = new uint[8];
                for (int i = 0; i < 8; i++) t[i] = u[i] = (uint)(ub[i * 4] << 24 | ub[i * 4 + 1] << 16 | ub[i * 4 + 2] << 8 | ub[i * 4 + 3]);
                for (int r = 1; r < rounds; r++)
                {
                    Array.Copy(mac.In, h, 8); Fill(w, u); Block(h, w); Array.Copy(h, u, 8);
                    Array.Copy(mac.Out, h, 8); Fill(w, u); Block(h, w); Array.Copy(h, u, 8);
                    for (int i = 0; i < 8; i++) t[i] ^= u[i];
                }
                var tb = Bytes(t); int n = Math.Min(32, length - at); Array.Copy(tb, 0, res, at, n); at += n;
            }
            return res;

            static void Fill(uint[] w, uint[] v) { for (int i = 0; i < 8; i++) w[i] = v[i]; w[8] = 0x80000000; for (int i = 9; i < 15; i++) w[i] = 0; w[15] = 768; }
        }
    }
}
