using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;

namespace QuestShade
{
    internal sealed class Caster { public Renderer R; public IntPtr P; public Material[] M; public IntPtr[] MP; public SkinnedMeshRenderer Woken; public bool Npc; public float Room = 0.03f; } // Room: how far it may reach outside its bounds (m)

    // The map that is drawn every frame, packed. It covers 16 m plus a close-up around you, and nearly all of that was empty: 8 million dots cleared,
    // written out and read back in every frame, for a body, a gun and a few NPCs. Now only the squares around those things exist, side by side in a small
    // picture. The dots are the very same ones, so shadows look exactly as before; the small copy (ShadowTiles) tells the headset pass where each square went.
    internal static unsafe class ShadowAtlas
    {
        private const int Half = 64, MaxGroups = 16;                     // squares across one half of the whole map, each way
        private struct Area { public bool Near; public int X0, Y0, X1, Y1, AX, AY, Into; public int W => X1 - X0; public int H => Y1 - Y0; }
        private struct Thing { public Caster C; public int Near, Far; }
        private static Area[] _areas = new Area[64]; private static int _n;
        private static readonly List<Thing> _things = new List<Thing>(); private static readonly List<int> _live = new List<int>();
        private static readonly int[] SizeW = { 32, 48, 32, 64, 48, 64, 64, 96, 128 }, SizeH = { 32, 32, 48, 32, 48, 48, 64, 64, 64 };
        private static int _size = -1; private static float _smallerAt;
        private static float _range, _near; private static int _res, _guardN; private static Vector3 _c, _nc, _r, _u;
        private static readonly int ZoomId = Shader.PropertyToID("_QS_SMZoom"), PlaceId = Shader.PropertyToID("_QS_SMPlace"), PackId = Shader.PropertyToID("_QS_SMPack");
        public static RenderTexture Map { get; private set; }
        public static string Now => Map == null ? "" : $"{Map.width}x{Map.height}";

        // The frame starts. center, nearAt: the middle of both halves; right, up: seen from the sun.
        public static void Begin(int res, float range, float near, Vector3 center, Vector3 nearAt, Vector3 right, Vector3 up, bool soft)
        { _res = res; _range = range; _near = near; _c = center; _nc = nearAt; _r = right; _u = up; _guardN = soft ? 4 : 3; _n = 0; _things.Clear(); }

        public static void Add(Caster c)
        {
            var b = Fast.Bounds(c.R, c.P);
            float ea = Math.Abs(_r.x) * b.EX + Math.Abs(_r.y) * b.EY + Math.Abs(_r.z) * b.EZ + c.Room, ee = Math.Abs(_u.x) * b.EX + Math.Abs(_u.y) * b.EY + Math.Abs(_u.z) * b.EZ + c.Room;
            float a = (b.X - _nc.x) * _r.x + (b.Y - _nc.y) * _r.y + (b.Z - _nc.z) * _r.z, e = (b.X - _nc.x) * _u.x + (b.Y - _nc.y) * _u.y + (b.Z - _nc.z) * _u.z;
            Thing t; t.C = c; t.Near = Place(true, a, e, ea, ee, _near, _guardN);
            // All of it in the close-up half: nobody ever looks for it in the other one.
            if (Math.Abs(a) + ea < _near * 0.96f - 0.15f && Math.Abs(e) + ee < _near * 0.96f - 0.15f) t.Far = -1;
            else
            {
                a = (b.X - _c.x) * _r.x + (b.Y - _c.y) * _r.y + (b.Z - _c.z) * _r.z; e = (b.X - _c.x) * _u.x + (b.Y - _c.y) * _u.y + (b.Z - _c.z) * _u.z;
                t.Far = Place(false, a, e, ea, ee, _range, 2);
            }
            if (t.Near >= 0 || t.Far >= 0) _things.Add(t);
        }

        // The squares it can touch, with empty ones around: that is as far as the edge of a shadow is ever read.
        private static int Place(bool near, float a, float e, float ea, float ee, float range, int guard)
        {
            float k = Half / (2f * range); if (!(ea < 1e4f && ee < 1e4f && Math.Abs(a) < 1e5f && Math.Abs(e) < 1e5f)) { a = e = 0f; ea = ee = range; } // (broken bounds: everywhere)
            Area n = default; n.Near = near; n.Into = -1;
            n.X0 = Math.Max(0, (int)Math.Floor((a - ea) * k + Half / 2) - guard); n.X1 = Math.Min(Half, (int)Math.Floor((a + ea) * k + Half / 2) + 1 + guard);
            n.Y0 = Math.Max(0, (int)Math.Floor((e - ee) * k + Half / 2) - guard); n.Y1 = Math.Min(Half, (int)Math.Floor((e + ee) * k + Half / 2) + 1 + guard);
            if (n.X1 <= n.X0 || n.Y1 <= n.Y0) return -1;
            return Join(n);
        }

        // One spot of the whole map can only be in one place: what overlaps becomes one.
        private static int Join(Area n)
        {
            if (_n == _areas.Length) Array.Resize(ref _areas, _n * 2);
            int me = _n++;
            for (bool more = true; more;)
            {
                more = false;
                for (int i = 0; i < me; i++)
                {
                    ref var o = ref _areas[i];
                    if (o.Into >= 0 || o.Near != n.Near || o.X0 >= n.X1 || n.X0 >= o.X1 || o.Y0 >= n.Y1 || n.Y0 >= o.Y1) continue;
                    Union(ref n, o); o.Into = me; more = true;
                }
            }
            _areas[me] = n; return me;
        }
        private static void Union(ref Area n, in Area o) { n.X0 = Math.Min(n.X0, o.X0); n.Y0 = Math.Min(n.Y0, o.Y0); n.X1 = Math.Max(n.X1, o.X1); n.Y1 = Math.Max(n.Y1, o.Y1); }
        private static int Find(int i) { while (i >= 0 && _areas[i].Into >= 0) i = _areas[i].Into; return i; }

        private static void Live() { _live.Clear(); for (int i = 0; i < _n; i++) if (_areas[i].Into < 0) _live.Add(i); }
        // Too many: the two that lie closest together become one.
        private static void Fewer()
        {
            int a = -1, b = -1, least = int.MaxValue;
            for (int i = 0; i < _live.Count; i++) for (int k = i + 1; k < _live.Count; k++)
            {
                var x = _areas[_live[i]]; var y = _areas[_live[k]]; if (x.Near != y.Near) continue;
                int own = x.W * x.H + y.W * y.H; Union(ref x, y); int extra = x.W * x.H - own; if (extra < least) { least = extra; a = _live[i]; b = _live[k]; }
            }
            var n = _areas[a]; Union(ref n, _areas[b]); int me = Join(n);
            _areas[a].Into = me; _areas[b].Into = me;
        }
        private static readonly Comparison<int> Tallest = (a, b) => { int d = _areas[b].H - _areas[a].H; return d != 0 ? d : a - b; };
        private static bool Fits(int w, int h)
        {
            int x = 0, y = 0, row = 0;
            foreach (int i in _live)
            {
                ref var g = ref _areas[i]; if (g.W > w) return false;
                if (x + g.W > w) { x = 0; y += row; row = 0; }
                if (y + g.H > h) return false;
                g.AX = x; g.AY = y; x += g.W; row = Math.Max(row, g.H);
            }
            return true;
        }

        private static void Pack(bool can)
        {
            Live(); while (_live.Count > MaxGroups) { Fewer(); Live(); }
            int last = SizeW.Length - 1, need = last;
            if (can) { _live.Sort(Tallest); for (int i = 0; i < last; i++) if (Fits(SizeW[i], SizeH[i])) { need = i; break; } }
            // Bigger right away, smaller only once that lasted: making a new picture takes a moment.
            float now = Time.unscaledTime;
            if (need >= _size) { _size = need; _smallerAt = now + 5f; }
            else if (now > _smallerAt) { _size = need; _smallerAt = now + 5f; }
            if (_size < last) { Fits(SizeW[_size], SizeH[_size]); return; }
            // Everything at its own spot, like the whole map.
            foreach (int i in _live) { ref var g = ref _areas[i]; g.AX = g.X0 + (g.Near ? 0 : Half); g.AY = g.Y0; }
        }

        // Writes this frame's list. yDown: the matrix it is drawn with is upside down (as most graphics systems want it).
        public static void Record(CommandBuffer cb, ShadowTiles tiles, bool yDown)
        {
            Pack(tiles.CanPack); int n = _res / Half, w = SizeW[_size] * n, h = SizeH[_size] * n;
            if (Map != null && (Map.width != w || Map.height != h)) { Map.Release(); UnityEngine.Object.Destroy(Map); Map = null; }
            if (Map == null)
            {
                var fmt = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RHalf) ? RenderTextureFormat.RHalf : RenderTextureFormat.RFloat;
                Map = new RenderTexture(w, h, 16, fmt, RenderTextureReadWrite.Linear)
                { name = "QuestShade_ShadowMap", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, useMipMap = false, hideFlags = HideFlags.HideAndDontSave };
                Map.Create();
            }
            cb.Clear(); IntPtr list = Fast.Of(cb);
            cb.SetRenderTarget(new RenderTargetIdentifier(Map), RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
            bool npcs = false; foreach (var t in _things) npcs |= t.C.Npc;
            cb.ClearRenderTarget(true, true, new Color(1000f, 0f, 0f, 1f), npcs ? 0f : 1f);
            // NPCs are drawn on their own, before everything else: with their far side (second pass of the shader), so they never shade themselves.
            if (npcs) { Draw(cb, list, true, n, w, h, yDown); cb.ClearRenderTarget(true, false, Color.clear, 1f); }
            Draw(cb, list, false, n, w, h, yDown);
            Fast.Set(cb, list, PlaceId, 0f, 0f, 0f, 0f); cb.SetGlobalFloat(ZoomId, 0f); // nobody else's map is packed
            tiles.RecordPacked(cb, Map, n, _live.Count, Fill);
            Fast.Set(PackId, 2f * _res / w, (float)_res / h, (float)n / w, (float)n / h);
        }
        private static void Fill(IntPtr to)
        {
            float* f = (float*)to;
            for (int i = 0; i < _live.Count; i++)
            {
                var g = _areas[_live[i]]; int side = g.Near ? 0 : Half; float* a = f + i * 4, b = f + (MaxGroups + i) * 4;
                a[0] = g.X0 + side; a[1] = g.Y0; a[2] = g.X1 + side; a[3] = g.Y1; b[0] = g.AX - g.X0 - side; b[1] = g.AY - g.Y0; b[2] = b[3] = 0f;
            }
        }

        private static void Draw(CommandBuffer cb, IntPtr list, bool npcs, int n, int w, int h, bool yDown)
        {
            float sx = (float)_res / w, sy = (float)_res / h;
            foreach (int i in _live)
            {
                var g = _areas[i]; bool begun = false;
                foreach (var t in _things)
                {
                    if (t.C.Npc != npcs || Find(g.Near ? t.Near : t.Far) != i) continue;
                    if (!begun)
                    {
                        begun = true;
                        cb.EnableScissorRect(new Rect(g.AX * n, g.AY * n, g.W * n, g.H * n));
                        float oy = sy + 2f * (g.AY - g.Y0) * n / h - 1f;
                        Fast.Set(cb, list, PlaceId, sx - 1f, sy - 1f, sx + 2f * (g.AX - g.X0) * n / w - 1f, yDown ? -oy : oy);
                        cb.SetGlobalFloat(ZoomId, g.Near ? 1f : 0f);
                    }
                    Draw(cb, list, t.C);
                }
            }
            cb.DisableScissorRect();
        }
        public static void Draw(CommandBuffer cb, IntPtr list, Caster c)
        {
            for (int s = 0; s < c.MP.Length; s++) if (Fast.Exists(c.M[s], c.MP[s])) Fast.Draw(cb, list, c.R, c.P, c.M[s], c.MP[s], s, c.Npc ? 1 : 0);
        }
    }
}
