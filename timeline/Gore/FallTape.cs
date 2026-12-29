#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace TimelineGore
{
    // How one body fell, so it falls the same way every time the scene is played. Other takes were recorded aiming at where it landed.
    // No calls into the game in here, the test on the PC uses it too.
    internal sealed class FallTape
    {
        private sealed class Frame { public float T; public Vector3 Pos; public Quaternion[] Rot; }

        private const byte Version = 1; private const int Most = 3000;
        public const float Every = 0.033f;

        public float Start, Health, Height; // when in the scene it died
        public int Parts;                   // which parts the body had, one bit each
        public float Fell, End;             // when it stopped standing, and until when it is known, both counted from the death
        public bool Done;                   // it lay still at the end

        private readonly List<Frame> _frames = new List<Frame>();
        private Frame _held; // the latest one, when nothing has changed since the last frame that was kept

        public int Count => _frames.Count;
        public bool Full => _frames.Count >= Most;
        public Vector3 First => _frames[0].Pos;
        public Vector3 Last => _frames[_frames.Count - 1].Pos;

        public void Add(float t, Vector3 pos, Quaternion[] rot)
        {
            if (_frames.Count > 0 && t <= End) return;
            if (Done && t - End > Every * 2f) Rest(t - Every); // it lay still until just now
            var f = new Frame { T = t, Pos = pos, Rot = (Quaternion[])rot.Clone() };
            End = t;
            if (_frames.Count > 0 && Close(_frames[_frames.Count - 1], f)) { _held = f; return; }
            if (_held != null) { _frames.Add(_held); _held = null; }
            _frames.Add(f);
        }

        // Still lying there.
        private void Rest(float t)
        {
            if (_frames.Count == 0 || t <= End) return;
            var last = _held ?? _frames[_frames.Count - 1];
            _held = new Frame { T = t, Pos = last.Pos, Rot = last.Rot };
            End = t;
        }

        // Something new happened to it, so what came after this doesn't count anymore.
        public void Cut(float t)
        {
            bool lay = Done; Done = false;
            if (_frames.Count == 0) return;
            if (t >= End) { if (lay) Rest(t); return; }
            var rot = new Quaternion[_frames[0].Rot.Length];
            Read(t, out var pos, rot);
            _held = null;
            for (int i = _frames.Count - 1; i > 0 && _frames[i].T >= t; i--) _frames.RemoveAt(i);
            End = _frames[_frames.Count - 1].T;
            Add(t, pos, rot);
        }

        private static bool Close(Frame a, Frame b)
        {
            if (Geo.Dist(a.Pos, b.Pos) > 0.002f) return false;
            for (int i = 0; i < a.Rot.Length; i++) if (MathF.Abs(Dot(a.Rot[i], b.Rot[i])) < 0.99999f) return false; // about half a degree
            return true;
        }

        private static float Dot(Quaternion a, Quaternion b) => a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w;

        public void Read(float t, out Vector3 pos, Quaternion[] rot)
        {
            int low = 0, high = _frames.Count - 1;
            while (low < high) { int mid = (low + high + 1) / 2; if (_frames[mid].T <= t) low = mid; else high = mid - 1; }
            Frame a = _frames[low], b = low + 1 < _frames.Count ? _frames[low + 1] : _held ?? a;
            float k = b.T > a.T ? Math.Clamp((t - a.T) / (b.T - a.T), 0f, 1f) : 0f;
            pos = Geo.Along(a.Pos, Geo.Sub(b.Pos, a.Pos), k);
            for (int i = 0; i < rot.Length; i++) rot[i] = Blend(a.Rot[i], b.Rot[i], k);
        }

        public static Quaternion Blend(Quaternion a, Quaternion b, float k)
        {
            float m = Dot(a, b) < 0f ? -k : k, n = 1f - k;
            Quaternion q = default;
            q.x = a.x * n + b.x * m; q.y = a.y * n + b.y * m; q.z = a.z * n + b.z * m; q.w = a.w * n + b.w * m;
            float l = MathF.Sqrt(Dot(q, q));
            if (l < 1e-6f) return a;
            q.x /= l; q.y /= l; q.z /= l; q.w /= l;
            return q;
        }

        // ---- to and from text, for the save file

        public string Write()
        {
            var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms))
            {
                int parts = _frames.Count > 0 ? _frames[0].Rot.Length : 0, extra = _held != null ? 1 : 0;
                w.Write(Version); w.Write(Start); w.Write(Health); w.Write(Height); w.Write(Parts); w.Write(Fell); w.Write(End); w.Write(Done);
                w.Write((byte)parts); w.Write(_frames.Count + extra);
                for (int i = 0; i < _frames.Count + extra; i++)
                {
                    var f = i < _frames.Count ? _frames[i] : _held;
                    w.Write(f.T); w.Write(f.Pos.x); w.Write(f.Pos.y); w.Write(f.Pos.z);
                    foreach (var q in f.Rot) Pack(w, q);
                }
            }
            return Convert.ToBase64String(ms.ToArray());
        }

        public static FallTape Parse(string text)
        {
            using var r = new BinaryReader(new MemoryStream(Convert.FromBase64String(text)));
            if (r.ReadByte() != Version) return null;
            var tape = new FallTape { Start = r.ReadSingle(), Health = r.ReadSingle(), Height = r.ReadSingle(), Parts = r.ReadInt32(), Fell = r.ReadSingle(), End = r.ReadSingle(), Done = r.ReadBoolean() };
            int parts = r.ReadByte(), n = r.ReadInt32();
            if (n < 1 || n > Most + 2) return null;
            for (int i = 0; i < n; i++)
            {
                var f = new Frame { T = r.ReadSingle(), Pos = Geo.V(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()), Rot = new Quaternion[parts] };
                for (int k = 0; k < parts; k++) f.Rot[k] = Unpack(r);
                tape._frames.Add(f);
            }
            return tape;
        }

        // The biggest of the four numbers follows from the other three. 15 bits each, 6 bytes together.
        private static void Pack(BinaryWriter w, Quaternion q)
        {
            Span<float> v = stackalloc float[4] { q.x, q.y, q.z, q.w };
            int big = 0; for (int i = 1; i < 4; i++) if (MathF.Abs(v[i]) > MathF.Abs(v[big])) big = i;
            float sign = v[big] < 0f ? -1f : 1f; ulong bits = (ulong)big;
            for (int i = 0; i < 4; i++) if (i != big) bits = (bits << 15) | (ulong)Math.Clamp((int)MathF.Round((v[i] * sign * 1.41421356f * 0.5f + 0.5f) * 32767f), 0, 32767);
            w.Write((uint)bits); w.Write((ushort)(bits >> 32));
        }

        private static Quaternion Unpack(BinaryReader r)
        {
            ulong bits = r.ReadUInt32(); bits |= (ulong)r.ReadUInt16() << 32;
            int big = (int)(bits >> 45) & 3; Span<float> v = stackalloc float[4]; float sum = 0f;
            for (int i = 3; i >= 0; i--)
            {
                if (i == big) continue;
                v[i] = ((bits & 32767) / 32767f * 2f - 1f) * 0.70710678f; sum += v[i] * v[i]; bits >>= 15;
            }
            v[big] = MathF.Sqrt(MathF.Max(0f, 1f - sum));
            Quaternion q = default; q.x = v[0]; q.y = v[1]; q.z = v[2]; q.w = v[3];
            return q;
        }
    }
}
