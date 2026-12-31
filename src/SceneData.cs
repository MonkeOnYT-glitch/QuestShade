using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Il2CppSLZ.Marrow.Interaction;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.Universal.Internal;

namespace QuestShade
{
    // Real 3D data for DLSS 5. With every picture of a recording it keeps how far away everything is (a small depth picture), where the camera
    // is, and where hands, arms, what you hold, NPCs and other players are. The PC works out from that how each dot moved, instead of guessing,
    // and which dark edges are only DLSS 5 thinking that a gun lies on the floor.
    // Runs only while recording (or taking a photo) with DLSS 5 on. Never asks the physics anything, and puts nothing extra on the headset's picture.
    internal static class SceneData
    {
        public static bool On = true; // ini only
        private const int W = SceneFile.W, H = SceneFile.H, MaxThings = 220, MaxAround = 12, Me = 1, Held = 2, Alive = 3, Prop = 4;

        internal sealed class Fly { public SceneFile.Shot Shot; public AsyncGPUReadbackRequest Req; public bool Asked, Copied, Timed, Dropped; }
        private sealed class Thing { public Transform T; public ushort Id; public float Reach; }
        private sealed class Group { public IntPtr Key; public readonly List<Thing> Things = new List<Thing>(); public bool Seen; }

        private static SceneFile _file; private static Camera _cam; private static Transform _camT; private static UniversalRenderer _renderer;
        private static RenderTexture _rt; private static Material _mat; private static CopyDepthPass _pass; private static bool _failed, _photo, _photoTurned;
        private static readonly List<Fly> _flying = new List<Fly>(); private static Fly _now, _photoFly;
        private static readonly ConcurrentDictionary<string, SceneFile> _finished = new ConcurrentDictionary<string, SceneFile>();
        private static int _names;

        private static readonly int ZId = Shader.PropertyToID("_QS_Z"), SizeId = Shader.PropertyToID("_QS_ZSize"), DepthId = Shader.PropertyToID("_CameraDepthTexture");

        public static bool Recording => _file != null;

        // ---------- two safety nets ----------
        // A hard crash can't be caught. So a small file says that the 3D data is starting, and it's gone again after ten seconds of video (or once the
        // photo is there). Still there the next time: the game went down right then, and clips go without 3D data until the next QuestShade.
        private const float Safe = 10f; private const double TooSlow = 2.0; private const int Count = 120;
        private static bool _looked, _marked; private static float _safeAt; private static long _spent; private static int _counted;
        private static string MarkFile => Path.Combine(Config.Root, "3ddata.txt");
        private static bool Crashed()
        {
            if (_looked) return false;
            _looked = true;
            try { if (!File.Exists(MarkFile) || File.ReadAllText(MarkFile).Trim() != Mod.BuildVersion) return false; } catch { return false; }
            _failed = true; Mod.Log.Warning("3D data for DLSS 5 is off: last time the game closed right when it started. Clips are sent without it. To try again, delete UserData/QuestShade/3ddata.txt");
            return true;
        }
        private static void Mark() { _safeAt = Time.unscaledTime + Safe; if (_marked) return; try { File.WriteAllText(MarkFile, Mod.BuildVersion); _marked = true; } catch { } }
        public static void Fine() { if (!_marked) return; _marked = false; try { File.Delete(MarkFile); } catch { } }

        // Looks every two to four seconds of video how long it takes per picture. Too long on this headset: this clip and the next ones go without.
        private static void Spent(long since, bool picture) { if (picture) _counted++; if (_counted > 0) _spent += Prof.Now - since; }
        private static void Check() // never while the camera draws: stopping throws away the texture it draws into
        {
            if (_file == null) return;
            if (_marked && Time.unscaledTime > _safeAt) Fine();
            if (_counted < Count) return;
            double ms = _spent * 1000.0 / System.Diagnostics.Stopwatch.Frequency / _counted; _spent = 0; _counted = 0;
            if (ms > TooSlow) Fail(new Exception($"it takes {ms:0.0} ms per picture on this headset, that costs too many fps"));
        }
        // True once a preset or overlay bends the picture in a way the PC can't follow.
        public static Func<Vector4> Bend;

        // ---------- start and stop ----------

        private static bool Ready(Camera cam, UniversalAdditionalCameraData data)
        {
            if (!On || _failed || cam == null || data == null || ShaderPack.Scene == null || Crashed()) return false;
            _cam = cam; _camT = cam.transform; _renderer = data.scriptableRenderer?.TryCast<UniversalRenderer>();
            if (_renderer == null) return false;
            if (_mat == null) { _mat = new Material(ShaderPack.Scene) { hideFlags = HideFlags.HideAndDontSave }; _mat.SetVector(SizeId, new Vector4(W, H, 0, 0)); }
            if (_rt == null)
            {
                _rt = new RenderTexture(W, H * 2, 0, RenderTextureFormat.R8, RenderTextureReadWrite.Linear) { name = "QuestShade_Scene", useMipMap = false, filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave };
                _rt.Create();
            }
            if (_pass == null)
            {
                _pass = new CopyDepthPass((RenderPassEvent)510, _mat);
                _pass.ConfigureInput(ScriptableRenderPassInput.Depth);
            }
            return true;
        }

        public static void Begin(Camera cam, UniversalAdditionalCameraData data)
        {
            Throw();
            try
            {
                if (!Ready(cam, data)) return;
                Mark(); _spent = 0; _counted = -30; // the first second doesn't count, everything is new then
                _file = new SceneFile(Path.Combine(PhotoSaver.TempFolder, "s" + Environment.TickCount64 + "-" + ++_names + ".dlss5scene"));
                _groups.Clear(); _me = _left = _right = null; _ids = 0; _nextLook = _nextAround = 0f; _most = 0;
            }
            catch (Exception e) { Fail(e); }
        }

        // The video is finished. What belongs to it waits for Dlss5.Keep, which runs on another thread.
        public static void End(string video)
        {
            Fine(); if (_file == null) return;
            try { Poll(); } catch (Exception e) { Fail(e); return; }
            var f = _file; _file = null; _now = null; _flying.Clear(); Release();
            if (video == null) { new System.Threading.Thread(() => Delete(f)) { IsBackground = true }.Start(); return; }
            _finished[Path.GetFileName(video)] = f;
            Mod.Log.Msg($"3D data: {f.Frames} pictures so far, up to {_most} things each");
        }

        // Any thread. Sticks it to the end of the copy that goes to the server, and says how many bytes that added. attach = false: just clean up.
        // The same video under another name (PC, where DLSS 5 works on a copy).
        public static void Same(string was, string now) { if (_finished.TryRemove(Path.GetFileName(was), out var f)) _finished[Path.GetFileName(now)] = f; }
        public static long Attach(string video, bool attach)
        {
            if (!_finished.TryRemove(Path.GetFileName(video), out var f)) return 0;
            try
            {
                if (!attach) return 0;
                if (!f.Finish(8000)) { Mod.Log.Warning("3D data: still being packed, sending the video without it"); return 0; }
                if (f.Error != null) throw f.Error;
                if (f.Frames == 0 || f.Size > 1500000000) return 0;
                long was = new FileInfo(video).Length;
                try
                {
                    using var o = new FileStream(video, FileMode.Append, FileAccess.Write); using var i = new FileStream(f.Path, FileMode.Open, FileAccess.Read);
                    var h = new byte[4]; i.Read(h, 0, 4); o.Write(Size(i.Length), 0, 4); i.CopyTo(o, 1 << 18);
                    Mod.Log.Msg($"3D data: {f.Frames} pictures, {i.Length / 1e6:0.0} MB with a {was / 1e6:0.0} MB video ({f.PackMs / Math.Max(1, f.Frames):0.0} ms each to pack, on its own thread)");
                    return i.Length;
                }
                catch { using (var o = new FileStream(video, FileMode.Open, FileAccess.Write)) o.SetLength(was); throw; }
            }
            catch (Exception e) { Mod.Log.Warning("3D data: not sent with this one: " + e.Message); return 0; }
            finally { Delete(f); }
        }
        public static byte[] Size(long n) => new[] { (byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n }; // the length an MP4 part starts with
        private static void Delete(SceneFile f) { try { f.Finish(8000); File.Delete(f.Path); } catch { } }

        private static void Throw() { var f = _file; _file = null; _now = null; _flying.Clear(); if (f != null) new System.Threading.Thread(() => Delete(f)) { IsBackground = true }.Start(); }
        private static void Release() { if (_rt != null && _photoFly == null) { _rt.Release(); UnityEngine.Object.Destroy(_rt); _rt = null; } }
        private static void Fail(Exception e) { _failed = true; Fine(); _photo = false; _photoFly = null; Throw(); try { Release(); } catch { } Mod.Log.Warning("3D data for DLSS 5 stopped, clips are sent without it: " + e.Message); }

        // ---------- every picture ----------

        // Right before the camera draws: everything stands where it will be in the picture.
        public static void Frame(Camera cam)
        {
            if ((_file == null && !_photo) || _failed || cam == null || _cam == null || cam.Pointer != _cam.Pointer) return;
            long t = Prof.Now;
            try
            {
                if (_now != null && _file != null && !_photo) _file.Drop(_now.Shot);
                var s = _photo ? new SceneFile.Shot() : _file.Get(); _now = new Fly { Shot = s };
                _camT.get_localToWorldMatrix_Injected(out var m); cam.get_projectionMatrix_Injected(out var p);
                var c = s.Cam; Pose(m, c, 0); float near = p.m23 / (p.m22 - 1f), far = p.m23 / (p.m22 + 1f);
                if (!(near > 0f) || !(far > near)) { near = cam.nearClipPlane; far = cam.farClipPlane; }
                c[7] = p.m00; c[8] = p.m11; c[9] = p.m02; c[10] = p.m12; c[11] = near; c[12] = far;
                var b = Bend != null ? Bend() : Vector4.zero; c[13] = b.x; c[14] = b.y; c[15] = b.z;
                _mat.SetVector(ZId, new Vector4(1f / near - 1f / far, 1f / far, SceneFile.Steps, 0));
                _pass.Setup(new RenderTargetHandle(new RenderTargetIdentifier(DepthId)), new RenderTargetHandle(new RenderTargetIdentifier(_rt)));
                _renderer.EnqueuePass(_pass);
                if (!_photo) { Look(); Things(s, m, p); }
            }
            catch (Exception e) { Fail(e); }
            Prof.Add("cam: 3D data", t); if (!_photo && !_failed) Spent(t, true);
        }

        // One frame later, when the finished picture goes to the encoder. The recorder tells later which moment of the video it became.
        public static Fly Submit()
        {
            var f = _now; _now = null; if (f == null || _file == null) return null;
            try { f.Req = AsyncGPUReadback.Request(_rt, 0, (Il2CppSystem.Action<AsyncGPUReadbackRequest>)null); f.Asked = true; _flying.Add(f); return f; }
            catch (Exception e) { Fail(e); return null; }
        }
        public static void Time_(Fly f, long pts) { if (f != null) { f.Shot.Pts = pts; f.Timed = true; } }
        public static void Drop(Fly f) { if (f != null) f.Dropped = true; }

        private static void Copy(Fly f)
        {
            if (f.Copied || !f.Req.done) return;
            f.Copied = true; if (f.Req.hasError || f.Req.layerDataSize < SceneFile.Raw) return;
            Marshal.Copy(f.Req.GetDataRaw(0), f.Shot.Depth, 0, SceneFile.Raw); f.Shot.HasDepth = true;
        }

        // Every frame while recording: a finished copy can only be read in the frame it arrives in.
        public static void Poll()
        {
            if (_file == null || _flying.Count == 0) return;
            long t = Prof.Now;
            foreach (var f in _flying) Copy(f);
            while (_flying.Count > 0)
            {
                var f = _flying[0]; if (!f.Copied || !(f.Timed || f.Dropped)) break;
                _flying.RemoveAt(0); if (f.Timed && !f.Dropped) _file.Add(f.Shot); else _file.Drop(f.Shot);
            }
            if (_flying.Count > 30) { foreach (var f in _flying) _file.Drop(f.Shot); _flying.Clear(); }
            Prof.Add("cam: 3D data", t); Spent(t, false);
        }
        public static void Tick() { try { Poll(); Check(); } catch (Exception e) { Fail(e); } }

        // ---------- photos: one depth picture, for the shadows ----------

        public static void PhotoBegin(Camera cam, UniversalAdditionalCameraData data) { try { _photo = false; _photoFly = null; _photo = !Recording && Ready(cam, data); if (_photo) Mark(); } catch (Exception e) { Fail(e); } }
        public static void PhotoShot(bool turned)
        {
            if (!_photo) return;
            _photo = false; _photoTurned = turned; var f = _now; _now = null; if (f == null) return;
            try { f.Req = AsyncGPUReadback.Request(_rt, 0, (Il2CppSystem.Action<AsyncGPUReadbackRequest>)null); _photoFly = f; } catch (Exception e) { Fail(e); }
        }
        public static void PhotoPoll() { if (_photoFly != null) try { Copy(_photoFly); } catch (Exception e) { Fail(e); } }
        public static byte[] PhotoTake()
        {
            var f = _photoFly; _photoFly = null; if (f == null) return null;
            try { if (_file == null) Release(); if (!f.Shot.HasDepth) return null; f.Shot.Pts = 0; return SceneFile.One(f.Shot, _photoTurned); } catch (Exception e) { Fail(e); return null; }
        }

        // ---------- who and what is around ----------

        private static readonly List<Group> _groups = new List<Group>(); private static Group _me, _left, _right;
        private static readonly List<(Transform root, Transform avatar)> _around = new List<(Transform, Transform)>();
        private static int _ids, _most; private static float _nextLook, _nextAround;

        private static void Things(SceneFile.Shot s, in Matrix4x4 c, in Matrix4x4 p)
        {
            float tx = Mathf.Abs(p.m00), ty = Mathf.Abs(p.m11), lx = Mathf.Sqrt(tx * tx + 1f), ly = Mathf.Sqrt(ty * ty + 1f); int n = 0;
            foreach (var g in _groups)
                for (int i = Shadows.HideBody && (g == _me || g == _left || g == _right) ? -1 : g.Things.Count - 1; i >= 0; i--) // left out of the picture: not in its data either
                {
                    var t = g.Things[i]; Matrix4x4 m;
                    try { t.T.get_localToWorldMatrix_Injected(out m); } catch { g.Things.RemoveAt(i); continue; } // it was destroyed
                    // Leave out what the camera can't see. A bit more than the picture, so it's there already when it comes in.
                    float x = m.m03 - c.m03, y = m.m13 - c.m13, z = m.m23 - c.m23, r = t.Reach * 1.3f + 0.1f;
                    float cx = Mathf.Abs(x * c.m00 + y * c.m10 + z * c.m20), cy = Mathf.Abs(x * c.m01 + y * c.m11 + z * c.m21), cz = x * c.m02 + y * c.m12 + z * c.m22;
                    if (cx * tx - cz > r * lx || cy * ty - cz > r * ly || n >= MaxThings) continue;
                    s.Room(n + 1); s.Ids[n] = t.Id; Pose(m, s.Pose, n * SceneFile.ThingFloats); n++;
                }
            s.N = n; if (n > _most) _most = n;
        }

        // Place and turn of something, without its size: x y z, then a quaternion.
        private static void Pose(in Matrix4x4 m, float[] o, int at)
        {
            o[at] = m.m03; o[at + 1] = m.m13; o[at + 2] = m.m23;
            float zx = m.m02, zy = m.m12, zz = m.m22, l = Mathf.Sqrt(zx * zx + zy * zy + zz * zz); if (l < 1e-9f) { o[at + 3] = o[at + 4] = o[at + 5] = 0; o[at + 6] = 1; return; }
            zx /= l; zy /= l; zz /= l; float yx = m.m01, yy = m.m11, yz = m.m21, d = yx * zx + yy * zy + yz * zz; yx -= d * zx; yy -= d * zy; yz -= d * zz;
            l = Mathf.Max(1e-9f, Mathf.Sqrt(yx * yx + yy * yy + yz * yz)); yx /= l; yy /= l; yz /= l;
            float xx = yy * zz - yz * zy, xy = yz * zx - yx * zz, xz = yx * zy - yy * zx, tr = xx + yy + zz, a, b, c, w;
            if (tr > 0f) { float q = Mathf.Sqrt(tr + 1f) * 2f; w = q / 4f; a = (yz - zy) / q; b = (zx - xz) / q; c = (xy - yx) / q; }
            else if (xx > yy && xx > zz) { float q = Mathf.Sqrt(1f + xx - yy - zz) * 2f; w = (yz - zy) / q; a = q / 4f; b = (yx + xy) / q; c = (zx + xz) / q; }
            else if (yy > zz) { float q = Mathf.Sqrt(1f + yy - xx - zz) * 2f; w = (zx - xz) / q; a = (yx + xy) / q; b = q / 4f; c = (zy + yz) / q; }
            else { float q = Mathf.Sqrt(1f + zz - xx - yy) * 2f; w = (xy - yx) / q; a = (zx + xz) / q; b = (zy + yz) / q; c = q / 4f; }
            o[at + 3] = a; o[at + 4] = b; o[at + 5] = c; o[at + 6] = w;
        }

        // A few times a second: did you change avatar, pick something up, or did somebody come near? At most one new one is measured each time.
        private static void Look()
        {
            float now = Time.unscaledTime; if (now < _nextLook) return;
            _nextLook = now + 0.1f;
            try { if (Mine()) return; } catch (Exception e) { Once("yourself", e); }
            if (now < _nextAround) return;
            _nextAround = now + 0.3f;
            try { Around(); } catch (Exception e) { Once("what is around you", e); }
        }
        private static string _said; private static void Once(string what, Exception e) { if (_said == what) return; _said = what; Mod.Log.Warning($"3D data: couldn't look at {what}: {e.Message}"); }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool Mine()
        {
            var rm = BoneLib.Player.RigManager; var av = rm != null ? rm.avatar : null; var key = av != null ? av.Pointer : IntPtr.Zero;
            if ((_me?.Key ?? IntPtr.Zero) != key) { Swap(ref _me, key); if (av != null) Body(_me, av, true); return true; }
            return Hand(BoneLib.Player.LeftHand, ref _left, null) || Hand(BoneLib.Player.RightHand, ref _right, _left);
        }

        private static bool Hand(Il2CppSLZ.Marrow.Hand h, ref Group g, Group other)
        {
            var go = h != null ? h.m_CurrentAttachedGO : null; var key = go != null ? go.Pointer : IntPtr.Zero;
            if ((g?.Key ?? IntPtr.Zero) == key) return false;
            Swap(ref g, key); if (go == null) return true;
            var ent = go.GetComponentInParent<MarrowEntity>(); if (ent == null) return true; // a wall, a ladder
            Entity(g, ent, Held); return true;
        }
        private static void Swap(ref Group g, IntPtr key) { if (g != null) _groups.Remove(g); g = key != IntPtr.Zero ? new Group { Key = key } : null; if (g != null) _groups.Add(g); }

        private static void Around()
        {
            _around.Clear(); Shadows.Around(_around, MaxAround);
            foreach (var g in _groups) g.Seen = g == _me || g == _left || g == _right;
            bool fresh = false;
            foreach (var (root, avatar) in _around)
            {
                var o = avatar != null ? avatar : root; if (o == null) continue;
                Group have = null; foreach (var g in _groups) if (g.Key == o.Pointer) { have = g; break; }
                if (have != null) { have.Seen = true; continue; }
                if (fresh) continue;
                fresh = true; have = new Group { Key = o.Pointer, Seen = true }; _groups.Add(have);
                if (avatar != null) { var av = avatar.GetComponent<Il2CppSLZ.VRMK.Avatar>(); if (av != null) Body(have, av, false); continue; }
                bool npc = root.GetComponentInChildren<Il2CppSLZ.Marrow.AI.AIBrain>() != null; int parts = 0;
                foreach (var e in root.GetComponentsInChildren<MarrowEntity>()) if (e != null && parts++ < 3) Entity(have, e, npc ? Alive : Prop);
            }
            _groups.RemoveAll(g => !g.Seen);
        }

        // ---------- how big each part is ----------

        private static readonly MemoryStream _new = new MemoryStream();
        private static void Add(Group g, Transform t, int kind, Vector3 mid, Vector3 half)
        {
            if (_ids >= 6000 || t == null || !(half.x + half.y + half.z < 30f)) return;
            var i = new Thing { T = t, Id = (ushort)_ids++, Reach = mid.magnitude + half.magnitude }; g.Things.Add(i);
            using var w = new BinaryWriter(_new, System.Text.Encoding.UTF8, true);
            w.Write(i.Id); w.Write((byte)kind); w.Write(mid.x); w.Write(mid.y); w.Write(mid.z); w.Write(half.x); w.Write(half.y); w.Write(half.z);
        }
        private static void Flush() { if (_new.Length == 0) return; _file?.Things(_new.ToArray()); _new.SetLength(0); }

        // World to the thing's own place and turn, in metres.
        private struct Frame3
        {
            private Vector3 _p, _x, _y, _z;
            public Frame3(Transform t) { _p = t.position; var q = t.rotation; _x = q * Vector3.right; _y = q * Vector3.up; _z = q * Vector3.forward; }
            public Vector3 In(Vector3 w) { w -= _p; return new Vector3(Vector3.Dot(w, _x), Vector3.Dot(w, _y), Vector3.Dot(w, _z)); }
        }

        private static void Entity(Group g, MarrowEntity e, int kind)
        {
            var bodies = e.Bodies; if (bodies == null) return;
            float more = kind == Held ? 0.03f : kind == Alive ? 0.06f : 0.02f; int n = 0;
            foreach (var b in bodies)
            {
                if (b == null || n >= 24) continue;
                var cols = b.Colliders; if (cols == null) continue;
                var f = new Frame3(b.transform); var lo = Vector3.one * 1e9f; var hi = -lo; int k = 0;
                foreach (var c in cols)
                {
                    if (c == null || c.isTrigger || k >= 16) continue;
                    if (!Shape(c, out var mid, out var half)) continue;
                    k++; var m = c.transform.localToWorldMatrix;
                    for (int i = 0; i < 8; i++)
                    {
                        var w = f.In(m.MultiplyPoint3x4(mid + new Vector3((i & 1) != 0 ? half.x : -half.x, (i & 2) != 0 ? half.y : -half.y, (i & 4) != 0 ? half.z : -half.z)));
                        lo = Vector3.Min(lo, w); hi = Vector3.Max(hi, w);
                    }
                }
                if (k == 0) continue;
                n++; Add(g, b.transform, kind, (lo + hi) * 0.5f, (hi - lo) * 0.5f + Vector3.one * more);
            }
            Flush();
        }

        private static bool Shape(Collider c, out Vector3 mid, out Vector3 half)
        {
            mid = half = Vector3.zero;
            var b = c.TryCast<BoxCollider>(); if (b != null) { mid = b.center; half = b.size * 0.5f; return true; }
            var k = c.TryCast<CapsuleCollider>();
            if (k != null) { float r = k.radius, h = Mathf.Max(r, k.height * 0.5f); mid = k.center; half = new Vector3(r, r, r); half[k.direction] = h; return true; }
            var s = c.TryCast<SphereCollider>(); if (s != null) { mid = s.center; half = Vector3.one * s.radius; return true; }
            var x = c.TryCast<MeshCollider>(); var mesh = x != null ? x.sharedMesh : null; if (mesh != null) { var o = mesh.bounds; mid = o.center; half = o.extents; return true; }
            return false;
        }

        // Unity's numbers for the bones of a human: from which one to which one, and how thick that is (part of the body's height).
        private static readonly (int bone, int next, float thick)[] Bones =
        {
            (0, 7, .10f), (7, 8, .10f), (8, 9, .11f), (9, 10, .05f), (10, -1, .085f), (1, 3, .055f), (2, 4, .055f), (3, 5, .04f), (4, 6, .04f), (5, 19, .035f), (6, 20, .035f),
            (13, 15, .036f), (14, 16, .036f), (15, 17, .03f), (16, 18, .03f), (17, 30, .03f), (18, 45, .03f)
        };

        private static void Body(Group g, Il2CppSLZ.VRMK.Avatar av, bool fingers)
        {
            var an = av.animator; if (an == null || !an.isHuman) return;
            var head = an.GetBoneTransform(HumanBodyBones.Head); var hips = an.GetBoneTransform(HumanBodyBones.Hips); if (head == null || hips == null) return;
            float tall = av.height; if (!(tall > 0.1f && tall < 60f)) tall = (head.position - hips.position).magnitude * 2.6f;
            void One(Transform a, Vector3 to, float r)
            {
                var f = new Frame3(a); var d = f.In(to); var lo = Vector3.Min(Vector3.zero, d); var hi = Vector3.Max(Vector3.zero, d);
                Add(g, a, Me, (lo + hi) * 0.5f, (hi - lo) * 0.5f + Vector3.one * r);
            }
            foreach (var (bone, next, thick) in Bones)
            {
                var a = an.GetBoneTransform((HumanBodyBones)bone); if (a == null) continue;
                var b = next >= 0 ? an.GetBoneTransform((HumanBodyBones)next) : null;
                if (bone == 10) One(a, a.position + (a.position - hips.position).normalized * tall * 0.07f, tall * thick);
                else if (b != null) One(a, b.position, tall * thick * 1.25f);
                else One(a, a.position, tall * thick * 1.5f);
            }
            if (fingers)
                for (int i = 24; i < 54; i++)
                {
                    var a = an.GetBoneTransform((HumanBodyBones)i); if (a == null) continue;
                    var b = (i - 24) % 3 < 2 ? an.GetBoneTransform((HumanBodyBones)(i + 1)) : null; var up = a.parent;
                    One(a, b != null ? b.position : up != null ? a.position + (a.position - up.position) * 0.9f : a.position, tall * 0.0085f);
                }
            Flush();
        }
    }
}
