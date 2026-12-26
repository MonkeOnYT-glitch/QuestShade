using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace QuestShade
{
    // Which things in the level can't move and block light. The level is walked through once, a little every frame. (Asking Unity for every mesh at
    // once was one frame of 10 to 50 ms, and in a big map it happened again every 25 m you walked: the stutters people felt in modded maps.)
    // After that only what was added is looked at: how many things hang from every root of the level tells.
    internal static unsafe partial class WallShadows
    {
        private sealed class Item
        {
            public Renderer R; public IntPtr P;                 // the thing, and its address for Fast
            public float X, Y, Z, EX, EY, EZ, D;                // middle, half size; D: how far away (squared), while picking
            public int Subs, Tris, Rev, Sun, Lamp;              // Rev goes up when it moves or is switched on or off; Sun, Lamp: Rev when it was last drawn into those maps
            public uint Solid; public bool Casts, On, Fixed; public Material[] Cut;
        }
        private static readonly List<Item> _items = new List<Item>(), _fresh = new List<Item>();
        private static int _sunItems, _itemsVer;

        private struct Part { public Transform T; public int Deep; }
        private static readonly List<Part> _parts = new List<Part>();                                   // still to be walked through
        private static readonly Dictionary<int, int> _roots = new Dictionary<int, int>();               // root object -> how much hung from it then
        private static readonly HashSet<IntPtr> _seen = new HashSet<IntPtr>();                          // looked at already
        private static readonly List<Il2CppArrayBase<MeshRenderer>> _keep = new List<Il2CppArrayBase<MeshRenderer>>(); // held, so every address in them stays theirs
        private static readonly List<MeshRenderer> _own = new List<MeshRenderer>();
        private static readonly List<IntPtr> _asleep = new List<IntPtr>(), _woken = new List<IntPtr>(); // switched off when they were looked at: looked at again once they are on
        private static IntPtr* _list; private static int _len, _next, _total, _sweep, _nap, _scenes = -1, _static = -2, _players, _finds;
        private static float _findAt = -1f, _foundT, _foundX, _foundY, _foundZ;
        private static bool _walking, _painted;
        private static readonly long Budget = (long)(System.Diagnostics.Stopwatch.Frequency * 0.0004);  // 0.4 ms a frame while there is something to look at
        private const int BigTree = 4000;

        private static void ForgetLevel()
        {
            _items.Clear(); _fresh.Clear(); _parts.Clear(); _roots.Clear(); _seen.Clear(); _keep.Clear(); _own.Clear(); _asleep.Clear(); _woken.Clear();
            _list = null; _len = _next = _total = _sweep = _nap = _finds = 0; _walking = false; _sunItems = 0; _itemsVer++; _scenes = -1;
            _findAt = Time.unscaledTime + 3f;
        }

        private static void Look(float now, float hx, float hy, float hz)
        {
            int scenes = SceneManager.sceneCount;
            if (scenes != _scenes) { if (_scenes >= 0 || _findAt < 0f) _findAt = now + 1.5f; _scenes = scenes; } // the level streamed a part in or out
            else if (!_walking && _findAt < 0f && now - _foundT > 20f)
            {
                // Things that appeared after the level loaded, once you are somewhere else.
                float dx = hx - _foundX, dy = hy - _foundY, dz = hz - _foundZ;
                if (dx * dx + dy * dy + dz * dz > 625f) _findAt = now;
            }
            if (!_walking && _findAt >= 0f && now >= _findAt) { _findAt = -1f; _foundT = now; _foundX = hx; _foundY = hy; _foundZ = hz; Start(now); }
            if (_walking || _woken.Count > 0)
            {
                long t0 = Prof.Now, end = t0 + Budget;
                bool more; do more = Step(); while (more && Prof.Now < end);
                if (!more) Publish();
                Prof.Add("(looking at the level)", t0);
            }
            Watch();
        }

        private static void Start(float now)
        {
            if (_static == -2) _static = LayerMask.NameToLayer("Static");
            _players = 0; try { _players = Shadows.PlayerLayers != null ? Shadows.PlayerLayers() & ~1 : 0; } catch { }
            // A level with its light painted in has the shadows of its walls in there already. A second one from here never matched those and
            // ended somewhere on the ground, at a line that walked along with you. Only small things that were left out of it still cast.
            if (_items.Count == 0) { _painted = false; try { var lm = LightmapSettings.lightmaps; _painted = lm != null && lm.Length > 0; } catch { } }
            int n = SceneManager.sceneCount;
            for (int i = 0; i < n; i++)
            {
                var s = SceneManager.GetSceneAt(i);
                if (!s.isLoaded) { _findAt = now + 1f; continue; }
                var roots = s.GetRootGameObjects(); if (roots == null) continue;
                IntPtr* a = Raw(roots, out int count);
                for (int k = 0; k < count; k++)
                {
                    if (a[k] == IntPtr.Zero) continue;
                    var g = Fast.On ? null : roots[k]; if (!Fast.Exists(g, a[k])) continue;
                    Transform t = Fast.On ? new Transform(Fast.PlaceOf(a[k])) : g.transform;
                    int id = Fast.Id(g, a[k]), size = Fast.On ? Fast.Tree(Fast.Of(t)) : t.hierarchyCount;
                    if (_roots.TryGetValue(id, out int was) && was == size) continue;
                    _roots[id] = size; _parts.Add(new Part { T = t, Deep = size > BigTree ? 0 : 99 });
                }
            }
            _walking = true;
        }

        // The addresses in one of the game's own lists, without wrapping up every one of them.
        private static IntPtr* Raw<T>(Il2CppArrayBase<T> list, out int count) { count = list.Length; return (IntPtr*)(list.Pointer + 4 * IntPtr.Size); }

        // One small piece of work. False: nothing left.
        private static bool Step()
        {
            if (_next < _len) { Examine(_list[_next++]); return true; }
            _list = null; _len = _next = 0;
            if (_woken.Count > 0) { var p = _woken[_woken.Count - 1]; _woken.RemoveAt(_woken.Count - 1); Examine(p); return true; }
            if (_parts.Count == 0) return false;
            var part = _parts[_parts.Count - 1]; _parts.RemoveAt(_parts.Count - 1);
            try { Open(part); } catch { }
            return true;
        }

        private static void Open(Part part)
        {
            if (part.T == null) return;
            if (part.Deep < 5)
            {
                // A huge level under a single root: branch by branch.
                int kids = part.T.childCount;
                if (kids >= 8 || (kids > 0 && part.Deep < 2))
                {
                    var own = part.T.GetComponent<MeshRenderer>(); if (own != null) { _own.Add(own); Examine(own.Pointer); }
                    for (int i = 0; i < kids; i++) _parts.Add(new Part { T = part.T.GetChild(i), Deep = part.Deep + 1 });
                    return;
                }
            }
            var found = part.T.GetComponentsInChildren<MeshRenderer>(true);
            if (found == null || found.Length == 0) return;
            _keep.Add(found); _list = Raw(found, out _len); _next = 0;
        }

        private static void Examine(IntPtr p)
        {
            if (p == IntPtr.Zero || !_seen.Add(p)) return;
            _total++;
            try
            {
                var r = new MeshRenderer(p);
                if (!Fast.Exists(r, p)) return;
                if (!Fast.Here(r, p)) { _asleep.Add(p); return; } // levels switch parts on when you get near
                int layer = Fast.LayerOf(r, p);
                if ((_players & (1 << layer)) != 0) return;
                var b = Fast.Bounds(r, p);
                if (b.EX < 0.08f && b.EY < 0.08f && b.EZ < 0.08f) return;
                if (b.EX > 150f && b.EZ > 150f && b.EY > 60f) return; // a sky dome
                var t = r.transform; string name = r.name; bool batched = Fast.Batched(r, p); // (merged by Unity: can't be moved and is nobody's hand)
                if (name.StartsWith("QuestShade", StringComparison.Ordinal) || Shadows.LowDetail(t)) return;
                if (!batched)
                {
                    if (layer != _static && (r.GetComponentInParent<Rigidbody>() != null || r.GetComponentInParent<Il2CppSLZ.Marrow.Interaction.MarrowEntity>() != null)) return; // can be moved: has its own shadow
                    if (InRig != null && InRig(t)) return;
                }
                uint solid = 0; int n = 0; Material[] cut = null;
                foreach (var m in r.sharedMaterials)
                {
                    if (n >= 32) break;
                    if (m != null)
                    {
                        int queue = m.renderQueue;
                        if (queue < 2450) solid |= 1u << n;
                        else if (queue < 2900) { var cm = Shadows.CutFor(m); if (cm != null) { cut ??= new Material[32]; cut[n] = cm; } else if (Shadows.Dense(m)) solid |= 1u << n; }
                    }
                    n++;
                }
                if (solid == 0 && cut == null) return; // glass, light shafts, decals
                bool casts = !_painted;
                if (_painted && b.EX < 3f && b.EY < 4f && b.EZ < 3f) { int lit = r.lightmapIndex; casts = lit < 0 || lit >= 0xFFFE; }
                _fresh.Add(new Item { R = r, P = p, X = b.X, Y = b.Y, Z = b.Z, EX = b.EX, EY = b.EY, EZ = b.EZ, Subs = n, Solid = solid, Cut = cut, Casts = casts, Fixed = batched, On = Fast.Shown(r, p), Tris = Triangles(r, n, solid) });
            }
            catch { }
        }

        // How much there is to draw: decides how many go into one frame.
        private static int Triangles(MeshRenderer r, int subs, uint solid)
        {
            try
            {
                var f = r.GetComponent<MeshFilter>(); var mesh = f != null ? f.sharedMesh : null; if (mesh == null) return 0;
                int first = r.subMeshStartIndex, all = mesh.subMeshCount; long sum = 0;
                for (int s = 0; s < subs && first + s < all; s++) if ((solid & (1u << s)) != 0) sum += mesh.GetIndexCount(first + s) / 3;
                return (int)Math.Min(sum, 50000000L);
            }
            catch { return 2000; }
        }

        private static void Publish()
        {
            bool first = _finds == 0, walked = _walking; _walking = false;
            if (walked) _finds++;
            if (_fresh.Count > 0)
            {
                int casts = 0;
                foreach (var it in _fresh)
                {
                    if (!it.Casts) continue;
                    casts++;
                    // Only what stands inside the map you have now needs it drawn again.
                    float dx = Gap(it.X - _atX, it.EX), dy = Gap(it.Y - _atY, it.EY), dz = Gap(it.Z - _atZ, it.EZ);
                    if (dx + dy + dz < 45f * 45f) _dirty = true;
                }
                _items.AddRange(_fresh); _sunItems += casts; _itemsVer++; Lamps.WallsOld = true;
                if (first || (_logs++ < 12 && _fresh.Count > 20)) Mod.Log.Msg($"Wall shadows: {(first ? "" : "+")}{_fresh.Count} walls / fixed objects, {casts} cast from the sun{(_painted ? " (this level has the rest painted in)" : "")}{(first ? $" ({_total} looked at, {_asleep.Count} are switched off for now)" : "")}");
                _fresh.Clear();
            }
            else if (first && walked) Mod.Log.Msg($"Wall shadows: nothing here can cast one ({_total} looked at, {_asleep.Count} are switched off for now)");
        }
        private static int _logs;

        // A few of them every frame: gone, moved, switched on or off?
        private static void Watch()
        {
            for (int n = Math.Min(32, _items.Count); n > 0; n--)
            {
                if (_sweep >= _items.Count) _sweep = 0;
                var it = _items[_sweep];
                if (!Fast.Exists(it.R, it.P)) { if (it.Casts) _sunItems--; int last = _items.Count - 1; _items[_sweep] = _items[last]; _items.RemoveAt(last); it.Rev++; _itemsVer++; if (_items.Count == 0) break; continue; }
                Check(it); _sweep++;
            }
            for (int n = Math.Min(24, _asleep.Count); n > 0; n--)
            {
                if (_nap >= _asleep.Count) _nap = 0;
                var p = _asleep[_nap]; var r = Fast.On ? null : new MeshRenderer(p);
                bool here = Fast.Here(r, p);
                if (!here && Fast.Exists(r, p)) { _nap++; continue; }
                int last = _asleep.Count - 1; _asleep[_nap] = _asleep[last]; _asleep.RemoveAt(last);
                if (here) { _seen.Remove(p); _woken.Add(p); }
                if (_asleep.Count == 0) break;
            }
        }

        private static void Check(Item it)
        {
            bool on = Fast.Shown(it.R, it.P);
            if (on != it.On) { it.On = on; it.Rev++; }
            if (it.Fixed || !on) return;
            var b = Fast.Bounds(it.R, it.P);
            if (Abs(b.X - it.X) + Abs(b.Y - it.Y) + Abs(b.Z - it.Z) + Abs(b.EX - it.EX) + Abs(b.EY - it.EY) + Abs(b.EZ - it.EZ) < 0.01f) return;
            it.X = b.X; it.Y = b.Y; it.Z = b.Z; it.EX = b.EX; it.EY = b.EY; it.EZ = b.EZ; it.Rev++;
        }
    }
}
