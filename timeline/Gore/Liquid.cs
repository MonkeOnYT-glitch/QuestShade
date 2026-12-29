#nullable disable
using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;

namespace TimelineGore
{
    // Drops in the air. All of them are one object, however many there are. Big ones land and leave a stain, fine ones slow down and are gone.
    internal static class Drops
    {
        private const int Most = 600, Corners = 6;
        private const float Leap = 0.1f; // looking for walls is slow, so a drop looks this far ahead and then just flies there
        private struct Drop { public Vector3 At, Speed, From, To, First, Last, HitAt, HitNormal; public float Size, Left, Gone, LandsAt; public bool Lands; }

        private static readonly Drop[] _drops = new Drop[Most];
        private static int _count, _shown;
        private static GameObject _go; private static MeshRenderer _renderer; private static Mesh _mesh;
        private static Il2CppStructArray<Vector3> _v, _n; private static readonly Vector3[] v = new Vector3[Most * Corners], n = new Vector3[Most * Corners];

        public static int Count => _count;
        // With many wounds at once each gets fewer drops, but bigger ones. 1 is plenty of room.
        public static float Room => Math.Clamp(1.4f - _count / 250f, 0.12f, 1f);

        public static void Add(Vector3 at, Vector3 speed, float size, bool lands)
        {
            if (_count >= Most || Guard.Off(Guard.Drops)) return;
            ref var d = ref _drops[_count++];
            d = new Drop { At = at, Speed = speed, To = at, Last = speed, Size = size, Lands = lands, Left = lands ? 2.5f : Effects.R(0.25f, 0.6f) };
            Ahead(ref d);
        }

        // The next piece of its way.
        private static void Ahead(ref Drop d)
        {
            d.From = d.To; d.First = d.Last; d.LandsAt = float.PositiveInfinity;
            Fly(ref d.To, ref d.Last, d.Size);
            if (!d.Lands) return;
            Vector3 way = Geo.Sub(d.To, d.From); float far = Geo.Len(way);
            if (far < 1e-5f || !Physics.Raycast(d.From, Geo.Mul(way, 1f / far), out var hit, far, Effects.StainMask, QueryTriggerInteraction.Ignore)) return;
            d.LandsAt = Leap * Math.Clamp(hit.distance / far, 0f, 1f);
            d.HitAt = hit.point; d.HitNormal = Geo.Alive(hit.rigidbody) ? default : hit.normal; // no stain on things that move
        }

        // Air stops a fine mist almost at once and hardly bothers a heavy drop.
        internal static void Fly(ref Vector3 at, ref Vector3 speed, float size)
        {
            const float dt = Leap / 4f; float keep = MathF.Exp(-dt * 0.0045f / size);
            for (int i = 0; i < 4; i++) { speed = Geo.V(speed.x * keep, speed.y * keep - 9.81f * dt, speed.z * keep); at = Geo.Along(at, speed, dt); }
        }

        public static void Tick(float dt)
        {
            if (_count == 0 && _shown == 0) return;
            long since = Cost.Start;
            if (dt > 0f)
            {
                dt = MathF.Min(dt, 0.05f);
                for (int i = _count - 1; i >= 0; i--)
                {
                    ref var d = ref _drops[i];
                    d.Left -= dt; d.Gone += dt;
                    bool gone = d.Left <= 0f;
                    if (!gone && d.Gone >= d.LandsAt)
                    {
                        gone = true;
                        if (Geo.Dot(d.HitNormal, d.HitNormal) > 0.5f) Stains.Landed(d.HitAt, d.HitNormal, Geo.Norm(Geo.Sub(d.To, d.From)), d.Size, Geo.Len(d.Speed));
                    }
                    if (gone) { _drops[i] = _drops[--_count]; continue; }
                    if (d.Gone >= Leap) { d.Gone -= Leap; Ahead(ref d); }
                    float k = d.Gone / Leap;
                    d.At = Geo.Along(d.From, Geo.Sub(d.To, d.From), k); d.At.y += 4.905f * d.Gone * (Leap - d.Gone); // a curve, not a line
                    d.Speed = Geo.Along(d.First, Geo.Sub(d.Last, d.First), k);
                }
            }
            Cost.Add(Cost.Flying, since); since = Cost.Start;
            Mod.Try("drawing drops", Draw);
            Cost.Add(Cost.Drawing, since);
        }
        private static void Draw()
        {
            if (!Geo.Alive(_go))
            {
                if (_count == 0) { _shown = 0; return; }
                Guard.Step(Guard.Drops, "building");
                Build();
                Guard.Step(Guard.Drops, "drawing");
            }
            if (_count == 0) { _renderer.enabled = false; _shown = 0; return; }

            Guard.Step(Guard.Drops, "drawing");
            Vector3 home = _drops[0].At;
            _go.transform.position = home; // also decides which light it gets
            for (int i = 0; i < _count; i++)
            {
                ref var d = ref _drops[i];
                float fast = Geo.Len(d.Speed), thick = d.Lands ? d.Size : d.Size * MathF.Min(1f, d.Left * 5f), len = thick * (1f + MathF.Min(fast * 0.55f, 5f));
                Vector3 a = fast > 0.01f ? Geo.Mul(d.Speed, 1f / fast) : Geo.V(0f, 1f, 0f), p = Geo.AnyPerpendicular(a), q = Geo.Cross(a, p), c = Geo.Sub(d.At, home);
                int k = i * Corners;
                v[k] = Geo.Along(c, a, len); v[k + 1] = Geo.Along(c, a, -len * 1.3f);
                v[k + 2] = Geo.Along(c, p, thick); v[k + 3] = Geo.Along(c, q, thick); v[k + 4] = Geo.Along(c, p, -thick); v[k + 5] = Geo.Along(c, q, -thick);
                n[k] = a; n[k + 1] = Geo.Mul(a, -1f); n[k + 2] = p; n[k + 3] = q; n[k + 4] = Geo.Mul(p, -1f); n[k + 5] = Geo.Mul(q, -1f);
            }
            for (int k = _count * Corners; k < _shown * Corners; k++) v[k] = default;
            _shown = _count;
            Raw.Write(v, _v); Raw.Write(n, _n);
            _mesh.vertices = _v; _mesh.normals = _n;
            _renderer.enabled = true;
            Guard.Done(Guard.Drops);
        }

        private static void Build()
        {
            Guard.Step(Guard.Drops, "lists");
            _v = new Il2CppStructArray<Vector3>((long)(Most * Corners)); _n = new Il2CppStructArray<Vector3>((long)(Most * Corners));
            var side = new[] { 0, 2, 3, 0, 3, 4, 0, 4, 5, 0, 5, 2, 1, 3, 2, 1, 4, 3, 1, 5, 4, 1, 2, 5 }; var t = new int[Most * side.Length];
            for (int i = 0; i < t.Length; i++) t[i] = side[i % side.Length] + i / side.Length * Corners;
            Guard.Step(Guard.Drops, "a mesh");
            _mesh = new Mesh();
            Guard.Step(Guard.Drops, "marking it as changing");
            _mesh.MarkDynamic();
            Guard.Step(Guard.Drops, "corners");
            _mesh.vertices = _v; _mesh.normals = _n;
            Guard.Step(Guard.Drops, "picture places");
            _mesh.uv = new Il2CppStructArray<Vector2>((long)(Most * Corners));
            Guard.Step(Guard.Drops, "triangles");
            _mesh.triangles = new Il2CppStructArray<int>(t);
            Guard.Step(Guard.Drops, "bounds");
            Bounds b = default; b.m_Extents = Geo.V(15f, 15f, 15f); _mesh.bounds = b;
            Guard.Step(Guard.Drops, "an object");
            _go = new GameObject("GoreDrops");
            _go.AddComponent<MeshFilter>().sharedMesh = _mesh;
            _renderer = _go.AddComponent<MeshRenderer>(); _renderer.sharedMaterial = Art.Wet; _renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        // Kept for the next take, building it again takes long.
        public static void Clear() { _count = 0; _shown = 0; Array.Clear(v); if (Geo.Alive(_go)) _renderer.enabled = false; }
        public static void Prepare()
        {
            if (Geo.Alive(_go) || Guard.Off(Guard.Drops) || !Art.Ready()) return;
            Guard.Step(Guard.Drops, "building");
            Build(); _renderer.enabled = false;
            Raw.Write(v, _v); Raw.Write(n, _n); _mesh.vertices = _v; _mesh.normals = _n;
            Guard.Pause(Guard.Drops);
        }
        public static void Forget() { _count = 0; _shown = 0; _go = null; _renderer = null; _mesh = null; }
    }

    // Blood on walls and floors. Stains near each other share one object, so hundreds cost no more than a few.
    internal static class Stains
    {
        private const int MostPlaces = 8, Large = 96, Little = 360; // places of each kind, and stains in one: drops have their own, or they would push the splatters out
        private const float Around = 4f;

        private sealed class Place
        {
            public GameObject Go; public Mesh Mesh; public Vector3 Center; public int Next; public float Used, NextDraw; public bool Changed, NewStain, Shown; public readonly bool Small; public readonly int Count; public readonly Spot[] Spots;
            public readonly Vector3[] V, N; public readonly Vector4[] T; public readonly Vector2[] U;
            public readonly Il2CppStructArray<Vector3> SentV, SentN; public readonly Il2CppStructArray<Vector4> SentT; public readonly Il2CppStructArray<Vector2> SentU; // kept, so nothing is thrown away for every drop
            public Place(bool small)
            {
                Small = small; Count = small ? Little : Large;
                int n = Count * 4;
                if (small) Spots = new Spot[Count];
                V = new Vector3[n]; N = new Vector3[n]; T = new Vector4[n]; U = new Vector2[n];
                SentV = new Il2CppStructArray<Vector3>((long)n); SentN = new Il2CppStructArray<Vector3>((long)n); SentT = new Il2CppStructArray<Vector4>((long)n); SentU = new Il2CppStructArray<Vector2>((long)n);
            }
        }
        private struct Spot { public Vector3 At, Normal, Right, Up; public float Wide, High; }
        private struct Run { public Place Place; public int Slot; public Vector3 Top, Normal, Right, Up; public float Wide, Long, Start, Time; }

        private static readonly List<Place> _places = new List<Place>();
        private static readonly List<Place> _spare = new List<Place>(); // used ones, for the next take
        private static readonly List<Run> _runs = new List<Run>();
        private static readonly List<Vector3> _walls = new List<Vector3>(); // where walls were hit already
        private static float _nextRun;

        private static bool Hits(Vector3 from, Vector3 dir, float reach, out RaycastHit hit) =>
            Physics.Raycast(from, dir, out hit, reach, Effects.StainMask, QueryTriggerInteraction.Ignore) && !Geo.Alive(hit.rigidbody);

        // Splatters look for the edges around them, which adds up when many guns fire: then only the big ones are left, and later fewer of those.
        private static float _room = 12f, _roomAt;
        private static bool Allowed(bool big)
        {
            float now = Time.time;
            _room = MathF.Min(12f, _room + MathF.Max(0f, now - _roomAt) * 14f); _roomAt = now;
            if (_room < (big ? 1f : 5f)) return false;
            _room -= 1f;
            return true;
        }

        // Sprayed onto whatever is in that direction.
        public static void Splatter(Vector3 from, Vector3 dir, float reach, float size, (int, int, int) picture, bool runs)
        {
            if (Guard.Off(Guard.Stains) || !Allowed(picture.Item3 == 512) || !Hits(from, dir, reach, out var hit)) return;
            Vector3 n = hit.normal, at = hit.point;
            float a = Effects.R(0f, 6.283f); Vector3 s = Geo.AnyPerpendicular(n), c = Geo.Cross(n, s);
            Vector3 right = Geo.Along(Geo.Mul(s, MathF.Cos(a)), c, MathF.Sin(a)), up = Geo.Cross(n, right);

            // The spray spreads on its way. Nothing may hang over the edge of a table or stick through a corner.
            size *= 0.7f + hit.distance * 0.25f;
            bool wall = MathF.Abs(n.y) < 0.5f;
            if (wall)
            {
                // Walls get far less than floors, and every next shot at the same place adds less again.
                int before = 0; foreach (var w in _walls) if (Geo.Dist(w, at) < 0.7f) before++;
                if (before >= 5) return;
                size *= 0.45f * MathF.Pow(0.75f, before);
            }
            int tries = 0;
            while (!Fits(at, n, right, up, size)) { size *= 0.6f; if (++tries == 4) return; }
            Put(at, n, right, up, size, size, picture);
            if (wall) { if (_walls.Count >= 60) _walls.RemoveAt(0); _walls.Add(at); }

            // On a wall the thick middle starts to run.
            if (!runs || MathF.Abs(n.y) > 0.35f || size < 0.1f) return;
            Vector3 sky = Geo.Norm(Geo.V(-n.x * n.y, 1f - n.y * n.y, -n.z * n.y)), side = Geo.Cross(sky, n);
            for (int i = Effects.R(0f, 1f) < 0.6f ? 1 : 2; i > 0; i--)
            {
                Vector3 top = Geo.Along(Geo.Along(at, side, Effects.R(-0.24f, 0.24f) * size), sky, Effects.R(-0.2f, 0.05f) * size);
                float len = Effects.R(0.5f, 1.5f) * size;
                Vector3 end = Geo.Along(Geo.Along(top, sky, -len), n, 0.05f);
                if (!Hits(end, Geo.Mul(n, -1f), 0.08f, out _)) continue;
                float wide = Effects.R(0.012f, 0.022f);
                var place = Put(top, n, side, sky, wide, 0.001f, Effects.Any(Art.Runs), out int slot);
                _runs.Add(new Run { Place = place, Slot = slot, Top = top, Normal = n, Right = side, Up = sky, Wide = wide, Long = len, Start = Time.time + Effects.R(0f, 0.8f), Time = Effects.R(4f, 9f) });
            }
        }

        // One drop. The flatter it comes in, the longer the mark it leaves.
        public static void Landed(Vector3 at, Vector3 n, Vector3 dir, float drop, float speed)
        {
            if (Guard.Off(Guard.Stains) || (n.y > 0.7f && Effects.InPool(at)) || (MathF.Abs(n.y) < 0.5f && Effects.R(0f, 1f) < 0.5f)) return; // half as many drops on walls
            float straight = MathF.Max(MathF.Abs(Geo.Dot(dir, n)), 0.22f), wide = drop * (2.6f + MathF.Min(speed * 0.35f, 2.4f));
            Vector3 along = Geo.Along(dir, n, -Geo.Dot(dir, n));
            Vector3 up = Geo.Len(along) > 0.05f ? Geo.Norm(along) : Geo.AnyPerpendicular(n);
            // Dripping in one place makes one spot that grows, not a heap of small ones.
            if (n.y > 0.7f)
            {
                var near = Near(at, true);
                for (int i = 0; i < near.Count; i++)
                {
                    ref var s = ref near.Spots[i];
                    if (s.Wide <= 0f || Geo.Dist(s.At, at) > s.Wide * 0.75f + 0.004f || Geo.Dot(s.Normal, n) < 0.95f) continue;
                    near.Used = Time.time;
                    if (s.Wide >= 0.26f) return;
                    s.Wide = MathF.Sqrt(s.Wide * s.Wide + wide * wide * 0.8f); s.High = MathF.Max(s.Wide, MathF.Sqrt(s.High * s.High + wide * wide * 0.4f));
                    Shape(near, i, s.At, s.Right, s.Up, s.Wide, s.High);
                    return;
                }
            }

            Vector3 right = Geo.Cross(up, n);
            var p = Put(at, n, right, up, wide, wide / straight, Effects.Any(Art.Drops), out int slot, true);
            p.Spots[slot] = new Spot { At = Geo.Along(at, n, Lift(slot)), Normal = n, Right = right, Up = up, Wide = wide, High = wide / straight };
        }

        private static bool Fits(Vector3 at, Vector3 n, Vector3 right, Vector3 up, float size)
        {
            Vector3 above = Geo.Along(at, n, 0.06f), down = Geo.Mul(n, -1f);
            for (int i = 0; i < 4; i++)
            {
                Vector3 corner = Geo.Along(Geo.Along(above, right, (i & 1) == 0 ? size * 0.6f : -size * 0.6f), up, (i & 2) == 0 ? size * 0.6f : -size * 0.6f);
                if (!Hits(corner, down, 0.1f, out var h) || Geo.Dot(h.normal, n) < 0.9f) return false;
            }
            return true;
        }

        private static void Put(Vector3 at, Vector3 n, Vector3 right, Vector3 up, float wide, float high, (int, int, int) picture) => Put(at, n, right, up, wide, high, picture, out _);

        private static Place Put(Vector3 at, Vector3 n, Vector3 right, Vector3 up, float wide, float high, (int, int, int) picture, out int slot, bool small = false)
        {
            var p = Near(at, small);
            slot = p.Next; p.Next = (p.Next + 1) % p.Count; p.Used = Time.time; p.NewStain = true;
            for (int i = _runs.Count - 1; i >= 0; i--) if (_runs[i].Place == p && _runs[i].Slot == slot) _runs.RemoveAt(i);

            Art.UV(picture, out float left, out float bottom, out float size);
            int k = slot * 4; var no = p.N; var ta = p.T; var uv = p.U;
            for (int i = 0; i < 4; i++)
            {
                no[k + i] = n; ta[k + i] = Art.Color4(right.x, right.y, right.z, 1f);
                Vector2 c = default; c.x = left + (i == 1 || i == 2 ? size : 0f); c.y = bottom + (i >= 2 ? size : 0f); uv[k + i] = c;
            }
            // Each a hair above the last one.
            Shape(p, slot, Geo.Along(at, n, Lift(slot)), right, up, wide, high);
            return p;
        }

        private static float Lift(int slot) => 0.0015f + slot % 24 * 0.0001f;

        private static void Shape(Place p, int slot, Vector3 at, Vector3 right, Vector3 up, float wide, float high)
        {
            Vector3 c = Geo.Sub(at, p.Center); var v = p.V; int k = slot * 4;
            v[k] = Geo.Along(Geo.Along(c, right, -wide), up, -high); v[k + 1] = Geo.Along(Geo.Along(c, right, wide), up, -high);
            v[k + 2] = Geo.Along(Geo.Along(c, right, wide), up, high); v[k + 3] = Geo.Along(Geo.Along(c, right, -wide), up, high);
            p.Changed = true;
        }

        // Objects get their light from where they are, so every area has its own.
        private static Place Near(Vector3 at, bool small)
        {
            Place oldest = null; int count = 0;
            foreach (var p in _places)
            {
                if (p.Small != small) continue;
                count++;
                if (Geo.Dist(p.Center, at) < Around) return p;
                if (oldest == null || p.Used < oldest.Used) oldest = p;
            }
            if (count >= MostPlaces) Drop(oldest);

            int have = _spare.FindIndex(p => p.Small == small && Geo.Alive(p.Go) && Geo.Alive(p.Mesh));
            Place place;
            if (have >= 0) { place = _spare[have]; _spare.RemoveAt(have); } else place = Build(small);
            place.Center = at; place.Go.transform.position = at;
            _places.Add(place);
            return place;
        }

        public static void Prepare(bool small)
        {
            if (Guard.Off(Guard.Stains) || !Art.Ready() || _spare.Exists(p => p.Small == small)) return;
            var p = Build(small);
            p.Mesh.normals = p.SentN; p.Mesh.tangents = p.SentT; p.Mesh.uv = p.SentU;
            _spare.Add(p);
            Guard.Pause(Guard.Stains);
        }

        // Not shown until its first stain is in it.
        private static Place Build(bool small)
        {
            Guard.Step(Guard.Stains, "building");
            var place = new Place(small) { Mesh = new Mesh(), Go = new GameObject("GoreStains") };
            var t = new int[place.Count * 6]; var quad = new[] { 0, 1, 2, 0, 2, 3 };
            for (int i = 0; i < t.Length; i++) t[i] = quad[i % 6] + i / 6 * 4;
            place.Mesh.MarkDynamic();
            place.Mesh.vertices = place.SentV; place.Mesh.triangles = new Il2CppStructArray<int>(t);
            Bounds b = default; b.m_Extents = Geo.V(Around + 1f, Around + 1f, Around + 1f); place.Mesh.bounds = b;
            place.Go.SetActive(false);
            place.Go.AddComponent<MeshFilter>().sharedMesh = place.Mesh;
            var r = place.Go.AddComponent<MeshRenderer>(); r.sharedMaterial = Art.Stain; r.shadowCastingMode = ShadowCastingMode.Off;
            return place;
        }

        public static void Tick(float now)
        {
            if (_runs.Count > 0 && now >= _nextRun)
            {
                _nextRun = now + 0.05f;
                for (int i = _runs.Count - 1; i >= 0; i--)
                {
                    var r = _runs[i];
                    float k = (now - r.Start) / r.Time;
                    if (k <= 0f) continue;
                    if (k >= 1f) { k = 1f; _runs.RemoveAt(i); }
                    float len = r.Long * (1f - (1f - k) * (1f - k)); // slower and slower
                    Shape(r.Place, r.Slot, Geo.Along(Geo.Along(r.Top, r.Up, -len * 0.5f), r.Normal, 0.004f), r.Right, r.Up, r.Wide, len * 0.5f);
                }
            }
            foreach (var p in _places)
            {
                if (!p.Changed || !Geo.Alive(p.Mesh)) continue;
                if (now < p.NextDraw) continue; // twenty times a second is plenty for a floor
                p.NextDraw = now + 0.05f;
                p.Changed = false;
                Guard.Step(Guard.Stains, "drawing");
                Raw.Write(p.V, p.SentV); p.Mesh.vertices = p.SentV;
                if (!p.NewStain) continue;
                p.NewStain = false;
                Raw.Write(p.N, p.SentN); Raw.Write(p.T, p.SentT); Raw.Write(p.U, p.SentU);
                p.Mesh.normals = p.SentN; p.Mesh.tangents = p.SentT; p.Mesh.uv = p.SentU;
                if (!p.Shown) { p.Shown = true; p.Go.SetActive(true); }
                Guard.Done(Guard.Stains);
            }
        }

        private static void Drop(Place p)
        {
            for (int i = _runs.Count - 1; i >= 0; i--) if (_runs[i].Place == p) _runs.RemoveAt(i);
            _places.Remove(p);
            if (_spare.Count >= 6 || !Geo.Alive(p.Go) || !Geo.Alive(p.Mesh)) { Effects.Remove(p.Mesh); Effects.Remove(p.Go); return; }
            p.Go.SetActive(false); p.Shown = false; p.Changed = p.NewStain = false; p.Next = 0; p.NextDraw = 0f;
            Array.Clear(p.V); if (p.Spots != null) Array.Clear(p.Spots);
            _spare.Add(p);
        }

        public static void Clear() { _walls.Clear(); while (_places.Count > 0) Drop(_places[0]); }
        public static void Forget() { _walls.Clear(); _places.Clear(); _spare.Clear(); _runs.Clear(); }
    }
}
