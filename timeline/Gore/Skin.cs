#nullable disable
using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppSLZ.Marrow.Warehouse;
using UnityEngine;
using UnityEngine.Rendering;

namespace TimelineGore
{
    // The game's character material can draw wounds. Here it is used see-through, as a layer of nothing but blood that goes over
    // whatever an avatar is made of. The material has to come from one of the game's own avatars.
    internal static class WoundLayer
    {
        // Small ones first. Which of them use the material isn't known beforehand.
        private static readonly string[] _from = { "SLZ.BONELAB.Core.Avatar.PeasantFemaleA", "SLZ.BONELAB.Content.Avatar.Nullbody", "c3534c5a-94b2-40a4-912a-24a8506f6c79", "SLZ.BONELAB.Content.Avatar.Anime", "SLZ.BONELAB.Content.Avatar.FordBW", "fa534c5a83ee4ec6bd641fec424c4142.Avatar.Heavy" };
        private static Shader _shader; private static int _next; private static bool _looked, _asking;
        private static Texture2D _dull;
        public const int Slots = 32; // one matrix for each hit

        public static bool Ready => Geo.Alive(_shader);
        public static bool Wanted => Settings.SkinWounds && !Guard.Off(Guard.Layer);
        public static bool Usable => Wanted && Ready;

        private static bool Suits(Material m) => Geo.Alive(m) && m.HasProperty("_HitRamp") && m.HasProperty("_NumberOfHits") && m.HasProperty("_BlendSrc") && m.HasProperty("_Surface");

        public static void Prepare()
        {
            if (!Wanted || Ready || _asking) return;
            if (!_looked)
            {
                _looked = true;
                var found = Shader.Find("SLZ/LitMAS/LitMAS Posespace");
                if (Geo.Alive(found)) { Use(found, "the game"); return; }
            }
            Ask();
        }

        private static void Ask()
        {
            var registry = AssetWarehouse.Instance?._crateRegistry;
            if (registry == null) return;
            while (_next < _from.Length)
            {
                string code = _from[_next++];
                var barcode = new Barcode(code);
                if (!registry.ContainsKey(barcode)) continue;
                _asking = true;
                registry[barcode].TryCast<SpawnableCrate>().LoadAsset(new Action<GameObject>(go => Mod.Try("looking for the wound material", () =>
                {
                    _asking = false;
                    if (Geo.Alive(go))
                        foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                            foreach (var m in r.sharedMaterials)
                                if (Suits(m)) { Use(m.shader, go.name); return; }
                    if (_next < _from.Length) Ask(); else Mod.Log.Warning("The wound material wasn't found, avatars get blood patches");
                })));
                return;
            }
        }

        private static void Use(Shader shader, string from)
        {
            _shader = shader;
            _shader.hideFlags = HideFlags.DontUnloadUnusedAsset;
            Mod.Log.Msg($"Wound material: {shader.name}, from {from}");
        }

        // After a level change it may be gone, and is looked for again.
        public static void Forget() { if (!Ready) { _next = 0; _looked = false; } _asking = false; }

        public static Material Make()
        {
            Guard.Step(Guard.Layer, "a picture for the shine");
            if (!Geo.Alive(_dull)) _dull = Art.Plain(0, 255, 60);
            Guard.Step(Guard.Layer, "a new material");
            var m = new Material(_shader);
            Guard.Step(Guard.Layer, "its shine and color");
            m.SetTexture("_MetallicGlossMap", _dull);
            m.SetVector("_BaseColor", Art.Color4(0.12f, 0.002f, 0.002f, 0f));
            Guard.Step(Guard.Layer, "making it see-through");
            Art.SeeThrough(m, 2900);
            Guard.Step(Guard.Layer, "the wound picture");
            Dress(m);
            return m;
        }

        public static void Dress(Material m)
        {
            m.SetTexture("_HitRamp", Art.Wound);
            m.SetVector("_HitColor", Art.Color4(0.12f, 0.002f, 0.002f, 1f));
        }
    }

    // The wounds of one actor: ovals placed on the body as it was modelled (before it is posed), so they stay in the skin as it moves.
    internal sealed class Skin
    {
        private const int Most = 24; // the material has room for 32, but looks at all of them for every pixel
        private static readonly int RampId = Shader.PropertyToID("_HitRamp"), HitsId = Shader.PropertyToID("_NumberOfHits"), OvalsId = Shader.PropertyToID("EllipsoidPosArray");
        private static bool _explained, _sentOnce;

        private sealed class Part
        {
            public SkinnedMeshRenderer Renderer; public Il2CppReferenceArray<Material> Before; public GameObject Over; public bool Own, Shown; public Material Blood;
            public readonly List<Material> Materials = new List<Material>();
            public readonly Dictionary<IntPtr, int> Found = new Dictionary<IntPtr, int>(); public Transform[] Bones; public Frame[] FromBone; // bone space to the unposed body
            public Il2CppStructArray<Matrix4x4> Sent; public float[] Numbers; public readonly List<Oval> Ovals = new List<Oval>();
        }

        private struct Oval
        {
            public Vector3 Center, Drift, X, Y, Z; // in the unposed body, axes as long as the oval's radii
            public float Start, Grow, From;
        }

        private readonly List<Part> _parts = new List<Part>();
        private float _next, _growUntil;

        private readonly List<SkinnedMeshRenderer> _waiting = new List<SkinnedMeshRenderer>(); private readonly string _name; private bool _finished;
        public bool Finished => _finished;

        public readonly bool HadLayer = WoundLayer.Usable;
        public bool Works => _parts.Count > 0;

        public Skin(Il2CppSLZ.VRMK.Avatar avatar)
        {
            _name = avatar.gameObject.name;
            if (!HadLayer) { _finished = true; return; } // blood patches are used
            foreach (var r in avatar.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if (!Geo.Alive(r) || !r.enabled || !Geo.Alive(r.sharedMesh)) continue;
                _waiting.Add(r);
            }
        }

        // One piece of clothing at a time, long before anybody gets hit. Nothing changes on the avatar until there is a wound.
        public void Prepare()
        {
            if (_finished) return;
            if (_waiting.Count > 0)
            {
                var r = _waiting[_waiting.Count - 1]; _waiting.RemoveAt(_waiting.Count - 1);
                if (Geo.Alive(r)) Mod.Try("reading the skin", () => Add(r));
                if (_waiting.Count > 0) return;
            }
            _finished = true;
            if (!_explained || !Works) Mod.Log.Msg($"{_name}: {_parts.Count} part(s) get wounds in the skin{(Works ? "" : ", so blood patches are used")}");
            _explained = true;
            Guard.Pause(Guard.Layer); // goes on with the first wound
        }

        private void Add(SkinnedMeshRenderer r)
        {
            var before = r.sharedMaterials; var mesh = r.sharedMesh;
            bool own = false;
            foreach (var m in before) if (Geo.Alive(m) && m.HasProperty(RampId) && m.HasProperty(HitsId)) own = true;

            // Every avatar made with the Marrow SDK has the unposed body stored in the second texture coordinate. It needs all three numbers.
            int size = mesh.HasVertexAttribute(VertexAttribute.TexCoord1) ? mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord1) : 0;
            if (!_explained) Mod.Log.Msg($"  {r.gameObject.name}: {(before.Length > 0 && Geo.Alive(before[0]) ? before[0].shader.name : "no material")}, {before.Length} material(s), {mesh.subMeshCount} piece(s), unposed body {size}{(own ? ", shows wounds by itself" : "")}");
            if (size < 3) return;

            Step("reading the skeleton");
            var bones = r.bones; var poses = mesh.bindposes;
            if (bones == null || poses == null) return;
            int n = Math.Min(bones.Length, poses.Length);
            if (n == 0) return;
            var numbers = Raw.Read(poses, n);
            Step($"{n} bones");

            var p = new Part { Renderer = r, Before = before, Bones = new Transform[n], FromBone = new Frame[n], Sent = new Il2CppStructArray<Matrix4x4>((long)WoundLayer.Slots), Numbers = new float[WoundLayer.Slots * 16] };
            var flat = Flat(numbers);
            for (int i = 0; i < n; i++) { p.Bones[i] = bones[i]; p.FromBone[i] = Frame.Inverse(flat, i * 16); }
            p.Own = own;
            if (!own) { Step("adding the layer"); Cover(p, r, mesh, before); }
            _parts.Add(p);
            Step("ready");
        }

        private static void Show(Part p)
        {
            if (p.Shown || !Geo.Alive(p.Renderer)) return;
            p.Shown = true;
            var r = p.Renderer; p.Before = r.sharedMaterials;
            if (p.Own)
            {
                Step("using its own material");
                // Its own copies, or every actor with this avatar would get the same wounds.
                foreach (var m in r.materials)
                    if (Geo.Alive(m) && m.HasProperty(RampId) && m.HasProperty(HitsId)) { WoundLayer.Dress(m); p.Materials.Add(m); }
            }
            else if (Geo.Alive(p.Over))
            {
                Step("showing the second skin");
                var over = p.Over.GetComponent<SkinnedMeshRenderer>(); var mesh = r.sharedMesh;
                for (int i = 0; i < mesh.blendShapeCount; i++) { float w = r.GetBlendShapeWeight(i); if (w != 0f) over.SetBlendShapeWeight(i, w); }
                p.Over.SetActive(true);
            }
            else if (p.Before.Length > 0)
            {
                Step("putting it on the avatar");
                var two = new Il2CppReferenceArray<Material>(2L); two[0] = p.Before[0]; two[1] = p.Blood;
                r.sharedMaterials = two;
            }
        }

        private static void Step(string what) => Guard.Step(Guard.Layer, what);

        private static unsafe float[] Flat(Matrix4x4[] from)
        {
            var to = new float[from.Length * 16];
            long bytes = to.Length * 4L;
            fixed (Matrix4x4* a = from) fixed (float* b = to) Buffer.MemoryCopy(a, b, bytes, bytes);
            return to;
        }

        // The layer of blood over an avatar's own look.
        private static void Cover(Part p, SkinnedMeshRenderer r, Mesh mesh, Il2CppReferenceArray<Material> before)
        {
            var blood = WoundLayer.Make();
            p.Materials.Add(blood); p.Blood = blood;

            // One material too many draws the last piece a second time.
            if (mesh.subMeshCount == 1 && before.Length == 1) return;

            // More pieces need a second renderer on the same skeleton.
            Step("a second skin");
            var go = new GameObject("GoreSkin") { layer = r.gameObject.layer };
            go.SetActive(false);
            go.transform.SetParent(r.transform, false);
            var over = go.AddComponent<SkinnedMeshRenderer>();
            over.sharedMesh = mesh; over.bones = r.bones; over.rootBone = r.rootBone; over.localBounds = r.localBounds; over.quality = r.quality;
            over.shadowCastingMode = ShadowCastingMode.Off;
            Step("materials of the second skin");
            var all = new Il2CppReferenceArray<Material>((long)mesh.subMeshCount);
            for (int i = 0; i < mesh.subMeshCount; i++) all[i] = blood;
            over.sharedMaterials = all;
            p.Over = go;
        }

        // Looks up everything a hit will need, and the first time also goes through a whole wound without showing it.
        private static bool _rehearsed;
        public void Rehearse(Transform[] bones)
        {
            foreach (var p in _parts) foreach (var b in bones) if (Geo.Alive(b)) BoneIn(p, b);
            if (_rehearsed || !Works || !Geo.Alive(bones[1]) || _parts.Exists(p => p.Shown)) return; // never over real wounds
            _rehearsed = true; bool sent = _sentOnce;
            try { Paint(bones[1], bones[1].position, Geo.V(0f, 0f, 1f), Geo.V(0f, 1f, 0f), 0.001f, 0.001f, 0.001f, 1f, 0.01f, default, false); Tick(Time.time); }
            finally
            {
                foreach (var p in _parts)
                {
                    p.Ovals.Clear();
                    if (!p.Shown) continue;
                    p.Shown = false;
                    if (Geo.Alive(p.Over)) p.Over.SetActive(false); else if (Geo.Alive(p.Renderer)) p.Renderer.sharedMaterials = p.Before;
                    if (p.Own) { foreach (var m in p.Materials) Effects.Remove(m); p.Materials.Clear(); }
                }
                _growUntil = 0f; _next = 0f; _sentOnce = sent;
                Guard.Pause(Guard.Layer, true);
            }
        }

        private static int BoneIn(Part p, Transform bone)
        {
            if (!p.Found.TryGetValue(bone.Pointer, out int i)) p.Found[bone.Pointer] = i = Search(p, bone);
            return i >= 0 && Geo.Alive(p.Bones[i]) ? i : -1;
        }

        private static int Search(Part p, Transform bone)
        {
            for (int i = 0; i < p.Bones.Length; i++) if (Geo.Alive(p.Bones[i]) && p.Bones[i].Pointer == bone.Pointer) return i;
            for (int i = 0; i < p.Bones.Length; i++) if (Geo.Alive(p.Bones[i]) && p.Bones[i].IsChildOf(bone)) return i;
            return -1;
        }

        // An oval around a point in the world. It is deep along "into" so it reaches the skin even where that isn't exactly at the point.
        // It starts at a part of its size and soaks outward, and can creep in the direction of "drift" meanwhile.
        // Only a torn one has a hole in the middle: the others are cut above their middle.
        public void Paint(Transform bone, Vector3 at, Vector3 into, Vector3 up, float width, float height, float depth, float from, float seconds, Vector3 drift, bool torn)
        {
            Vector3 z = Geo.Norm(into), x = Geo.Cross(up, z);
            x = Geo.Len(x) < 0.01f ? Geo.AnyPerpendicular(z) : Geo.Norm(x);
            Vector3 y = Geo.Cross(z, x);
            if (!torn) at = Geo.Along(at, z, depth * 0.42f);

            foreach (var p in _parts)
            {
                int i = BoneIn(p, bone);
                if (i < 0) continue;
                Show(p);
                var b = p.Bones[i]; var m = p.FromBone[i];
                Vector3 Dir(Vector3 world) => m.Turn(b.InverseTransformVector(world));

                if (p.Ovals.Count >= Most) p.Ovals.RemoveAt(0);
                p.Ovals.Add(new Oval
                {
                    Center = m.Place(b.InverseTransformPoint(at)), Drift = Dir(drift),
                    X = Dir(Geo.Mul(x, width)), Y = Dir(Geo.Mul(y, height)), Z = Dir(Geo.Mul(z, depth)),
                    Start = Time.time, Grow = MathF.Max(seconds, 0.01f), From = from
                });
            }
            _growUntil = MathF.Max(_growUntil, Time.time + seconds + 0.2f);
            _next = 0f;
        }

        // Soaking is slow, ten steps a second is smooth enough. Nothing happens once it has stopped.
        public void Tick(float now)
        {
            if (now < _next || _growUntil <= 0f) return;
            _next = now + 0.1f;
            if (now > _growUntil) _growUntil = 0f;

            foreach (var p in _parts)
            {
                if (p.Ovals.Count == 0 || !Geo.Alive(p.Renderer)) continue;
                int count = 0;
                foreach (var o in p.Ovals)
                {
                    float k = Math.Clamp((now - o.Start) / o.Grow, 0f, 1f);
                    k = 1f - (1f - k) * (1f - k); // fast at first
                    Send(p.Numbers, count++, o, o.From + (1f - o.From) * k, k);
                }
                if (!_sentOnce) Step("sending the first wounds");
                Copy(p.Numbers, p.Sent);
                foreach (var m in p.Materials)
                    if (Geo.Alive(m)) { m.SetMatrixArray(OvalsId, p.Sent); m.SetInt(HitsId, count); }
                if (!_sentOnce) { _sentOnce = true; Step("the first wounds are on"); }
                Guard.Done(Guard.Layer); // whatever was started for this wound went well
            }
        }

        private static unsafe void Copy(float[] from, Il2CppStructArray<Matrix4x4> to)
        {
            var m = new Matrix4x4[from.Length / 16];
            long bytes = from.Length * 4L;
            fixed (float* a = from) fixed (Matrix4x4* b = m) Buffer.MemoryCopy(a, b, bytes, bytes);
            Raw.Write(m, to);
        }

        internal static Vector3 Inverse(Vector3 axis, float size) => Geo.Mul(axis, 1f / MathF.Max(Geo.Dot(axis, axis) * size, 1e-9f));

        private static void Send(float[] to, int i, Oval o, float size, float drifted) =>
            Send(to, i, Inverse(o.X, size), Inverse(o.Y, size), Inverse(o.Z, 1f), Geo.Along(o.Center, o.Drift, drifted));

        // The material wants the center in the last column, and axes that turn "one radius away" into 1. Matrices are stored column by column.
        // Packed, the three rows of every oval are stored as columns, one after the other through all matrices.
        internal static void Send(float[] to, int i, Vector3 x, Vector3 y, Vector3 z, Vector3 c)
        {
            bool packed = to.Length < 32 * 16;
            for (int row = 0; row < 3; row++)
            {
                float X = row == 0 ? x.x : row == 1 ? x.y : x.z, Y = row == 0 ? y.x : row == 1 ? y.y : y.z, Z = row == 0 ? z.x : row == 1 ? z.y : z.z, C = row == 0 ? c.x : row == 1 ? c.y : c.z;
                int at = packed ? (i * 3 + row) * 4 : i * 16 + row, step = packed ? 1 : 4;
                to[at] = X; to[at + step] = Y; to[at + step * 2] = Z; to[at + step * 3] = C;
            }
            if (!packed) to[i * 16 + 15] = 1f;
        }

        public void Clean()
        {
            foreach (var p in _parts)
            {
                if (p.Shown && Geo.Alive(p.Renderer)) p.Renderer.sharedMaterials = p.Before;
                Effects.Remove(p.Over);
                foreach (var m in p.Materials) Effects.Remove(m);
            }
            _parts.Clear(); _waiting.Clear(); _finished = true; _growUntil = 0f;
        }
    }
}
