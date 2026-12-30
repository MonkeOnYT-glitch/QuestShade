using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;

namespace QuestShade
{
    // Lighter models for characters that are further away. Most avatars (and a lot of modded NPCs) only exist in one version with 50,000 to 200,000
    // triangles, and the chip has to work through all of them for every picture, even for somebody who is a few dots tall. Drawing six people that way took
    // more time than the whole level. So the first time a heavy character shows up, two lighter versions of its model are worked out on the side
    // (Simplify), and from then on the game draws the one that fits the distance. Up close it is always the original.
    internal static unsafe class FarModels
    {
        private sealed class Model { public Mesh[] Less; public int State, Full; public float Scale = 1f; public int[] Tris = new int[2]; public string Name; public Task Work; public Raw R; public Ready[] Lv; public float[] Err; } // State: 0 = to do, 1 = being worked out, 2 = ready, -1 = stays as it is
        private sealed class Raw { public int Corners, Streams, Attrs; public int[] Desc, Stride; public byte[][] Data; public float[] Pos; public int[] Idx, Sub; public int Subs; public float Size; public bool Wide, Skin; public int[] From, Count, Base; public int PosAt, PosIn, PosKind; public IntPtr[] Mem; public int[] Len; }
        private sealed class Ready { public byte[][] Data; public int[] Map, Order, Start; public int Corners; public Mesh Out; } // one lighter version, worked out and waiting to become a real model
        private sealed class Who { public Renderer S; public SkinnedMeshRenderer K; public MeshFilter F; public Mesh Shown { get => K != null ? K.sharedMesh : F.sharedMesh; set { if (K != null) K.sharedMesh = value; else F.sharedMesh = value; } } public IntPtr P; public Mesh Own; public Model M; public int At; public bool Wants; }

        private static readonly Dictionary<int, Model> _models = new Dictionary<int, Model>(); private static readonly Dictionary<int, Who> _who = new Dictionary<int, Who>(); private static readonly List<int> _drop = new List<int>();
        private static float _scanAt, _lookAt; private static bool _dead; private static int _said; private static Model _busy;
        public static Func<Transform, bool> Mine; public static float Near = 1.8f, Far = 4f, Gear = 6f; public static int Test = -1; public static string Dump; // tests: 0..2 = always this version

        public static void OnLevel() { Forget(); _scanAt = Time.unscaledTime + 5f; }

        public static void Forget()
        {
            foreach (var w in _who.Values) try { if (w.At != 0 && w.S != null) w.Shown = w.Own; } catch { }
            _who.Clear(); foreach (var g in _gear) if (g.Off) foreach (var x in g.Parts) try { if (x != null) x.forceRenderingOff = false; } catch { }
            _gear.Clear();
            foreach (var m in _models.Values) if (m.Less != null) foreach (var x in m.Less) if (x != null) UnityEngine.Object.Destroy(x);
            _models.Clear(); _seen.Clear(); _all = null; _allAt = Time.unscaledTime + 7f;
            if (_busy != null) _busy.State = -1; if (_reading != null) _reading.M.State = -1; // still in the works: gets thrown away once it is done
        }

        public static void Tick(Camera head, Camera lens)
        {
            if (_dead || head == null) return;
            try
            {
                float now = Time.unscaledTime;
                if (now > _scanAt) { _scanAt = now + 3f; Scan(); } else Things(now);
                if (_reading != null) Reading();
                else if (_busy != null) { if (_busy.Work.IsCompleted) try { Finish(); } catch (Exception e) { if (_said++ < 60) Mod.Log.Msg($"Lighter model for {_busy?.Name}: not possible ({e.Message.Split('\n')[0]})"); if (_busy != null) Done(_busy, false); } }
                else foreach (var w in _who.Values) if (w.M.State == 0 && w.Wants && Fast.Alive(w.P)) { if (w.Own == null) w.M.State = -1; else Begin(w); break; }
                if (now > _lookAt) { _lookAt = now + 0.25f; float zoom = lens != null ? Mathf.Clamp(Mathf.Tan(lens.fieldOfView * 0.5f * Mathf.Deg2Rad) * Mathf.Max(1f, lens.aspect), 0.05f, 1f) : 1f; Pick(head.transform.position, lens != null ? lens.transform.position : (Vector3?)null, zoom * zoom); }
            }
            catch (Exception e) { _dead = true; Mod.Log.Warning("Lighter far models: off (" + e + ")"); try { Forget(); } catch { } }
        }

        private static void Scan()
        {
            _drop.Clear(); foreach (var k in _who) if (!Fast.Alive(k.Value.P)) _drop.Add(k.Key); foreach (int k in _drop) _who.Remove(k);
            foreach (var s in UnityEngine.Object.FindObjectsOfType<SkinnedMeshRenderer>()) if (s != null) Add(s, s, null);
            Gears();
        }

        // The small stuff every other player carries (holsters, shells, the avatar switcher on the arm) is a dozen extra things to draw per person and only a
        // few dots big from further away.
        private sealed class Kit { public Transform R; public IntPtr P; public List<Renderer> Parts; public bool Off; }
        private static readonly List<Kit> _gear = new List<Kit>();
        private static void Gears()
        {
            for (int i = _gear.Count - 1; i >= 0; i--) if (!Fast.Alive(_gear[i].P)) _gear.RemoveAt(i);
            foreach (var r in UnityEngine.Object.FindObjectsOfType<Il2CppSLZ.Marrow.PhysicsRig>())
            {
                if (r == null || r.m_pelvis == null || (Mine != null && Mine(r.transform))) continue; var p = r.m_pelvis; Kit k = null; foreach (var g in _gear) if (g.P == p.Pointer) k = g;
                if (k == null) _gear.Add(k = new Kit { R = p, P = p.Pointer }); var parts = new List<Renderer>();
                foreach (var x in r.GetComponentsInChildren<MeshRenderer>(true)) if (x != null) { parts.Add(x); if (k.Off) x.forceRenderingOff = true; }
                if (k.Parts != null && k.Off) foreach (var x in k.Parts) if (x != null && !x.transform.IsChildOf(r.transform)) x.forceRenderingOff = false; // taken away from there
                k.Parts = parts;
            }
        }

        // Everything else that is heavy (guns, gear, props). There can be thousands of things in a level, so they are looked through a few at a time.
        private static Il2CppArrayBase<MeshRenderer> _all; private static int _at; private static float _allAt;
        private static void Things(float now)
        {
            if (_all == null) { if (now < _allAt) return; _allAt = now + 12f; _all = UnityEngine.Object.FindObjectsOfType<MeshRenderer>(); _at = 0; return; }
            for (int n = 0; n < 25 && _at < _all.Length; n++) { var r = _all[_at++]; if (r == null || _seen.Contains(r.GetInstanceID())) continue; _seen.Add(r.GetInstanceID()); if (r.isPartOfStaticBatch) continue; var f = r.GetComponent<MeshFilter>(); if (f != null) Add(r, null, f); }
            if (_at >= _all.Length) _all = null;
        }
        private static readonly HashSet<int> _seen = new HashSet<int>();

        private static void Add(Renderer s, SkinnedMeshRenderer k, MeshFilter f)
        {
            int id = s.GetInstanceID(); if (_who.ContainsKey(id)) return;
            var mesh = k != null ? k.sharedMesh : f.sharedMesh; if (mesh == null) return; int mid = mesh.GetInstanceID();
            if (!_models.TryGetValue(mid, out var m)) { int t = 0; for (int i = 0; i < mesh.subMeshCount; i++) t += (int)(mesh.GetIndexCount(i) / 3); _models[mid] = m = new Model { Full = t, Name = mesh.name, State = t < 1500 || mesh.vertexCount > 200000 ? -1 : 0 }; }
            if (f != null && m.State < 0) return; // small: nothing to win
            if ((Mine != null && Mine(s.transform)) || s.GetComponentInParent<LODGroup>() != null || Lod(s.name)) return;
            float inside = mesh.bounds.size.magnitude, real = s.bounds.size.magnitude; if (m.State == 0 && inside > 1e-6f && real > 1e-4f) m.Scale = real / inside; // many models are made in centimeters or inches
            _who[id] = new Who { S = s, K = k, F = f, P = s.Pointer, Own = mesh, M = m };
        }

        // Already one of several versions of a part
        private static bool Lod(string n) { int i = n.IndexOf("LOD", StringComparison.OrdinalIgnoreCase); return i >= 0 && i + 3 < n.Length && n[i + 3] >= '1' && n[i + 3] <= '9'; }

        private static void Pick(Vector3 eye, Vector3? lens, float zoom)
        {
            foreach (var g in _gear)
            {
                if (!Fast.Alive(g.P)) continue; var at = g.R.position; float d = (at - eye).sqrMagnitude; if (lens != null) d = Mathf.Min(d, (at - lens.Value).sqrMagnitude * zoom);
                bool off = Test < 0 && d > Gear * Gear * (g.Off ? 0.85f : 1.15f); if (off == g.Off) continue; g.Off = off; foreach (var x in g.Parts) if (x != null) x.forceRenderingOff = off;
            }
            foreach (var w in _who.Values)
            {
                if (w.M.State < 0 || !Fast.Alive(w.P)) continue;
                var box = w.S.bounds; float d = box.SqrDistance(eye); if (lens != null) d = Mathf.Min(d, box.SqrDistance(lens.Value) * zoom); d = Mathf.Sqrt(d);
                int to = d > Far * (w.At == 2 ? 0.92f : 1.08f) ? 2 : d > Near * (w.At >= 1 ? 0.92f : 1.08f) ? 1 : 0; if (Test >= 0) to = Test;
                w.Wants = to > 0; if (!w.S.isVisible) w.Wants = false; if (w.M.State != 2) continue; // worked out the first time somebody is that far away
                while (to > 0 && w.M.Less[to - 1] == null) to--;
                if (to == w.At) continue;
                var cur = w.Shown; if (cur != w.Own && (w.At == 0 || cur != w.M.Less[w.At - 1])) { w.At = 0; w.Own = cur; w.M = new Model { State = -1 }; continue; } // somebody else changed the model: theirs now
                w.Shown = to == 0 ? w.Own : w.M.Less[to - 1]; w.At = to;
            }
        }

        // ---- reading a model back from the graphics chip (the game doesn't keep a copy in memory). It is asked for once and arrives a few pictures later, so
        // nothing ever waits for it.
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, AsyncRequestNativeArrayData*, AsyncGPUReadbackRequest*, void> _ask = (delegate* unmanaged[Cdecl]<IntPtr, AsyncRequestNativeArrayData*, AsyncGPUReadbackRequest*, void>)Find("UnityEngine.Rendering.AsyncGPUReadback::Request_Internal_GraphicsBuffer_1_Injected");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, void> _free = (delegate* unmanaged[Cdecl]<IntPtr, void>)Find("UnityEngine.GraphicsBuffer::DestroyBuffer");
        private static IntPtr Find(string name) { try { return Il2CppInterop.Runtime.IL2CPP.il2cpp_resolve_icall(name); } catch { return IntPtr.Zero; } }

        private sealed class Ask { public GraphicsBuffer B; public IntPtr To; public int Size; public AsyncGPUReadbackRequest Req; }
        private static readonly List<Ask> _asks = new List<Ask>(); private static Who _reading; private static Raw _raw; private static int _waited;

        private static void Request(GraphicsBuffer b, int size)
        {
            if (b != null) { GC.SuppressFinalize(b); Il2CppSystem.GC.SuppressFinalize(b); } // its own clean-up is missing in this game and would close it
            if (_ask == null || _free == null || b == null || b.m_Ptr == IntPtr.Zero || size <= 0) throw new Exception("no way to read models here");
            var a = new Ask { B = b, Size = size, To = System.Runtime.InteropServices.Marshal.AllocHGlobal(size) }; _asks.Add(a);
            var n = new AsyncRequestNativeArrayData { nativeArrayBuffer = a.To, lengthInBytes = size }; AsyncGPUReadbackRequest q; _ask(b.Pointer, &n, &q); a.Req = q;
        }

        // Memory is only given back once the chip is done with it.
        private static void Clean() { foreach (var a in _asks) { try { if (a.B.m_Ptr != IntPtr.Zero) _free(a.B.Pointer); a.B.m_Ptr = IntPtr.Zero; } catch { } if (a.To != IntPtr.Zero) System.Runtime.InteropServices.Marshal.FreeHGlobal(a.To); } _asks.Clear(); _reading = null; _raw = null; }

        private static Raw Start(Mesh m)
        {
            var r = new Raw { Corners = m.vertexCount, Streams = m.vertexBufferCount, Attrs = m.vertexAttributeCount, Subs = m.subMeshCount };
            r.Desc = new int[r.Attrs * 4]; r.PosAt = -1; var at = new int[8];
            for (int i = 0; i < r.Attrs; i++)
            {
                var d = m.GetVertexAttribute(i); int a = (int)d.attribute, f = (int)d.format, n = d.dimension, s = d.stream; r.Desc[i * 4] = a; r.Desc[i * 4 + 1] = f; r.Desc[i * 4 + 2] = n; r.Desc[i * 4 + 3] = s;
                if (a == 12 || a == 13) r.Skin = true;
                if (a == 0) { r.PosAt = at[s]; r.PosIn = s; r.PosKind = f; }
                at[s] += n * (f == 0 || f >= 10 ? 4 : f == 1 || f == 4 || f == 5 || f == 8 || f == 9 ? 2 : 1);
            }
            if (r.PosAt < 0 || (r.PosKind != 0 && r.PosKind != 1)) return null;
            for (int s = 0; s < r.Subs; s++) if (m.GetTopology(s) != MeshTopology.Triangles) return null;
            r.Stride = new int[r.Streams]; r.Data = new byte[r.Streams][];
            for (int s = 0; s < r.Streams; s++) if ((r.Stride[s] = m.GetVertexBufferStride(s)) <= 0) return null;
            for (int s = 0; s < r.Streams; s++) Request(m.GetVertexBuffer(s), r.Stride[s] * r.Corners);
            r.Wide = m.indexFormat == IndexFormat.UInt32; r.From = new int[r.Subs]; r.Count = new int[r.Subs]; r.Base = new int[r.Subs]; int all = 0;
            for (int s = 0; s < r.Subs; s++) { r.From[s] = (int)m.GetIndexStart(s); r.Count[s] = (int)m.GetIndexCount(s); r.Base[s] = (int)m.GetBaseVertex(s); all = Math.Max(all, r.From[s] + r.Count[s]); }
            var e = m.bounds.extents; r.Size = Mathf.Max(e.x, Mathf.Max(e.y, e.z)) * 2f; Request(m.GetIndexBuffer(), all * (r.Wide ? 4 : 2)); return r;
        }

        // On the side (not on the game's own thread): the raw bytes into something to work with.
        private static bool Take(Raw r)
        {
            for (int s = 0; s < r.Streams; s++) { r.Data[s] = new byte[r.Len[s]]; System.Runtime.InteropServices.Marshal.Copy(r.Mem[s], r.Data[s], 0, r.Len[s]); }
            r.Pos = new float[r.Corners * 3];
            fixed (byte* p = r.Data[r.PosIn]) for (int i = 0; i < r.Corners; i++) { byte* q = p + i * r.Stride[r.PosIn] + r.PosAt; for (int k = 0; k < 3; k++) { float v = r.PosKind == 0 ? ((float*)q)[k] : (float)((Half*)q)[k]; if (!(Math.Abs(v) < 1e6f)) return false; r.Pos[i * 3 + k] = v; } }
            byte* raw = (byte*)r.Mem[r.Streams]; var idx = new List<int>(r.Len[r.Streams] / (r.Wide ? 4 : 2)); var sub = new List<int>(idx.Capacity / 3);
            for (int s = 0; s < r.Subs; s++) for (int i = 0; i < r.Count[s]; i++) { int v = (r.Wide ? ((int*)raw)[r.From[s] + i] : ((ushort*)raw)[r.From[s] + i]) + r.Base[s]; if (v < 0 || v >= r.Corners) return false; idx.Add(v); if (i % 3 == 0) sub.Add(s); }
            r.Idx = idx.ToArray(); r.Sub = sub.ToArray(); return true;
        }

        private static void Begin(Who w)
        {
            w.M.State = 1; _waited = 0; _reading = w;
            try { _raw = Start(w.Own); } catch (Exception e) { if (_said++ < 6) Mod.Log.Warning($"Lighter model for {w.M.Name}: can't be read ({e.Message})"); _raw = null; }
            if (_raw == null) w.M.State = -1; // what was already asked for is still waited for below
        }

        private static void Reading()
        {
            bool bad = false; foreach (var a in _asks) { if (!a.Req.done) { if (_waited++ < 100000) return; } else if (a.Req.hasError) bad = true; }
            var m = _reading.M; var r = _raw; if (r == null || bad) { Clean(); if (bad && _said++ < 60) Mod.Log.Msg($"Lighter model for {m.Name}: couldn't be read"); m.State = -1; return; }
            r.Mem = new IntPtr[_asks.Count]; r.Len = new int[_asks.Count]; for (int i = 0; i < _asks.Count; i++) { r.Mem[i] = _asks[i].To; r.Len[i] = _asks[i].Size; _asks[i].To = IntPtr.Zero; }
            Clean(); m.R = r; _busy = m;
            m.Work = Task.Run(() =>
            {
                bool ok = false; try { ok = Take(r); } catch { }
                foreach (var x in r.Mem) System.Runtime.InteropServices.Marshal.FreeHGlobal(x);
                if (!ok) return; try { if (Dump != null) Save(m); Work(m); } catch { m.Lv = null; }
            });
        }

        private static void Work(Model m)
        {
            var r = m.R; m.Err = new float[2]; var lv = new Ready[2]; int before = m.Full; int[] idx = r.Idx, sub = r.Sub;
            for (int l = 0; l < 2; l++)
            {
                Simplify.Run(r.Pos, idx, sub, (int)(m.Full * (l == 0 ? 0.35f : 0.12f)), Math.Min(r.Size * (l == 0 ? 0.01f : 0.025f), (l == 0 ? 0.004f : 0.012f) / m.Scale), out idx, out sub, out m.Err[l]);
                m.Tris[l] = sub.Length; if (sub.Length > before * 0.8f) continue; lv[l] = Pack(r, idx, sub); before = sub.Length;
            }
            m.Lv = lv;
        }

        private static Ready Pack(Raw r, int[] idx, int[] sub)
        {
            var o = new Ready { Map = new int[r.Corners], Order = new int[idx.Length], Start = new int[r.Subs + 1], Data = new byte[r.Streams][] }; int n = 0, at = 0; // Map: 0 = not used
            for (int i = 0; i < idx.Length; i++) if (o.Map[idx[i]] == 0) o.Map[idx[i]] = ++n;
            o.Corners = n;
            for (int s = 0; s < r.Streams; s++) { int st = r.Stride[s]; var b = o.Data[s] = new byte[n * st]; for (int i = 0; i < r.Corners; i++) if (o.Map[i] > 0) Buffer.BlockCopy(r.Data[s], i * st, b, (o.Map[i] - 1) * st, st); }
            for (int s = 0; s < r.Subs; s++) { o.Start[s] = at; for (int t = 0; t < sub.Length; t++) if (sub[t] == s) for (int e = 0; e < 3; e++) o.Order[at++] = o.Map[idx[t * 3 + e]] - 1; } // grouped by material
            o.Start[r.Subs] = at; return o;
        }

        // ---- the finished versions become models the game can draw, a little in every picture
        private static Mesh _own; private static int _step, _frame; private static Il2CppStructArray<Vector3> _a, _b, _c;

        private static void Finish()
        {
            var m = _busy;
            if (_own == null)
            {
                if (m.Lv != null) foreach (var w in _who.Values) if (w.M == m && w.Own != null) { _own = w.Own; break; }
                if (_own == null) { Done(m, false); return; }
                _step = -1; _frame = 0;
            }
            long until = System.Diagnostics.Stopwatch.GetTimestamp() + System.Diagnostics.Stopwatch.Frequency / 1000; // 1 ms, then the next picture goes first
            do
            {
                if (_own == null) { Done(m, false); return; }
                if (_step < 0) { var l = m.Lv[-_step - 1]; if (l != null) l.Out = Build(_own, m.R, l); _step = _step == -1 ? -2 : 0; continue; }
                if (_step >= _own.blendShapeCount) { foreach (var l in m.Lv) if (l != null && l.Out != null) { l.Out.bounds = _own.bounds; l.Out.UploadMeshData(true); } Done(m, true); return; }
                Shape(m, _step, _frame); if (++_frame >= _own.GetBlendShapeFrameCount(_step)) { _step++; _frame = 0; }
            } while (System.Diagnostics.Stopwatch.GetTimestamp() < until);
        }

        private static void Done(Model m, bool ok)
        {
            _busy = null; _own = null; _a = _b = _c = null; var lv = m.Lv; m.Lv = null; m.R = null; m.Work = null;
            if (!ok || m.State == -1) { if (lv != null) foreach (var l in lv) if (l != null && l.Out != null) UnityEngine.Object.Destroy(l.Out); m.State = -1; return; }
            m.Less = new[] { lv[0]?.Out, lv[1]?.Out }; m.State = m.Less[0] == null && m.Less[1] == null ? -1 : 2; if (m.Less[0] == null) m.Less[0] = m.Less[1];
            if (_said++ < 60) Mod.Log.Msg($"Lighter model for {m.Name}: {m.Full} -> {m.Tris[0]} / {m.Tris[1]} triangles, off by {m.Err[0] * m.Scale * 1000f:0.0} / {m.Err[1] * m.Scale * 1000f:0.0} mm");
        }

        private static Mesh Build(Mesh own, Raw r, Ready l)
        {
            const MeshUpdateFlags quiet = MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds; int n = l.Corners, at = l.Order.Length;
            var o = new Mesh { name = own.name + " (far)", hideFlags = HideFlags.HideAndDontSave };
            fixed (int* d = r.Desc) o.SetVertexBufferParamsFromPtr(n, (IntPtr)d, r.Attrs);
            for (int s = 0; s < r.Streams; s++)
            {
                if (o.GetVertexBufferStride(s) != r.Stride[s]) { UnityEngine.Object.Destroy(o); return null; }
                fixed (byte* p = l.Data[s]) o.InternalSetVertexBufferData(s, (IntPtr)p, 0, 0, n, r.Stride[s], quiet);
            }
            bool wide = n > 65535; o.SetIndexBufferParams(at, wide ? IndexFormat.UInt32 : IndexFormat.UInt16);
            if (wide) fixed (int* p = l.Order) o.InternalSetIndexBufferData((IntPtr)p, 0, 0, at, 4, quiet);
            else { var sh = new ushort[at]; for (int i = 0; i < at; i++) sh[i] = (ushort)l.Order[i]; fixed (ushort* p = sh) o.InternalSetIndexBufferData((IntPtr)p, 0, 0, at, 2, quiet); }
            o.subMeshCount = r.Subs;
            for (int s = 0; s < r.Subs; s++) { var d = new SubMeshDescriptor(l.Start[s], l.Start[s + 1] - l.Start[s], MeshTopology.Triangles); o.SetSubMesh_Injected(s, ref d, MeshUpdateFlags.DontValidateIndices); }
            if (r.Skin) o.bindposes = own.bindposes; o.bounds = own.bounds; return o;
        }

        // Face shapes (talking, body sliders) have to stay the same ones in the same order. (Lists need a long as their size: an int would be taken for an address.)
        private static void Shape(Model m, int s, int f)
        {
            int all = m.R.Corners; if (_a == null) { _a = new Il2CppStructArray<Vector3>((long)all); _b = new Il2CppStructArray<Vector3>((long)all); _c = new Il2CppStructArray<Vector3>((long)all); }
            _own.GetBlendShapeFrameVertices(s, f, _a, _b, _c); string name = _own.GetBlendShapeName(s); if (s > 0 && name == _own.GetBlendShapeName(s - 1)) name += " " + s; /* two in a row with one name would become one */ float weight = _own.GetBlendShapeFrameWeight(s, f); Vector3* pa = (Vector3*)(_a.Pointer + 4 * IntPtr.Size), pb = (Vector3*)(_b.Pointer + 4 * IntPtr.Size);
            foreach (var l in m.Lv)
            {
                if (l == null || l.Out == null) continue; int n = l.Corners; var x = new Il2CppStructArray<Vector3>((long)n); var y = new Il2CppStructArray<Vector3>((long)n); var z = new Il2CppStructArray<Vector3>((long)n);
                Vector3* px = (Vector3*)(x.Pointer + 4 * IntPtr.Size), py = (Vector3*)(y.Pointer + 4 * IntPtr.Size); for (int i = 0; i < all; i++) { int to = l.Map[i] - 1; if (to >= 0) { px[to] = pa[i]; py[to] = pb[i]; } }
                l.Out.AddBlendShapeFrame(name, weight, x, y, z);
            }
        }

        private static void Save(Model m)
        {
            var r = m.R; string f = System.IO.Path.Combine(Dump, "mesh_" + string.Concat(m.Name.Split(System.IO.Path.GetInvalidFileNameChars())) + ".bin");
            using var w = new System.IO.BinaryWriter(System.IO.File.Create(f)); w.Write(r.Corners); foreach (float v in r.Pos) w.Write(v); w.Write(r.Idx.Length); foreach (int v in r.Idx) w.Write(v); foreach (int v in r.Sub) w.Write(v);
        }
        public static string Now { get { int a = 0, b = 0, c = 0; foreach (var w in _who.Values) { if (w.At == 0) a++; else if (w.At == 1) b++; else c++; } return $"{a} full, {b} lighter, {c} lightest"; } }
    }
}
