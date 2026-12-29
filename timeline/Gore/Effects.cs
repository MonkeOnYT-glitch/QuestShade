#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;

namespace TimelineGore
{
    // What blood is made of: the pictures built into the mod (drawn by tools/art) on the game's own standard material.
    internal static class Art
    {
        public static Material Stain, Wet, Puddle;
        public static Texture2D Wound;
        private static PhysicMaterial _skin;
        private static bool _failed;

        // Where each picture is in blood.png, in pixels from the top left.
        public static readonly (int x, int y, int size)[] Big = { (0, 0, 512), (512, 0, 512) }, Small = { (0, 512, 256), (256, 512, 256), (512, 512, 256), (768, 512, 256) },
            Runs = { (0, 768, 256), (256, 768, 256) }, Drops = { (512, 768, 256), (768, 768, 256) };

        public static void UV((int x, int y, int size) cell, out float left, out float bottom, out float size)
        {
            left = cell.x / 1024f; size = cell.size / 1024f; bottom = 1f - cell.y / 1024f - size;
        }

        public static bool Ready()
        {
            if (Geo.Alive(Stain) && Geo.Alive(Wet) && Geo.Alive(Puddle) && Geo.Alive(Wound)) return true;
            if (_failed) return false;
            _failed = true; // until it worked: a broken picture must not be tried again every frame

            Shader shader = null;
            foreach (var name in new[] { "SLZ/LitMAS/LitMAS Standard", "Universal Render Pipeline/Lit (PBR Workflow)", "Universal Render Pipeline/Lit" })
            {
                shader = Shader.Find(name);
                if (Geo.Alive(shader)) { Mod.Log.Msg("Blood material: " + name); break; }
            }
            if (!Geo.Alive(shader)) { Mod.Log.Warning("No material for blood found"); return false; }

            Wound = Load("wound.png", true, false);
            Wound.wrapModeU = TextureWrapMode.Clamp; Wound.wrapModeV = TextureWrapMode.Repeat;

            Stain = Make(shader, 0.84f);
            Stain.SetTexture("_BaseMap", Load("blood.png", false, true));
            Stain.SetTexture("_BumpMap", Load("blood_n.png", true, true));
            if (Stain.HasProperty("_Normals")) Stain.SetFloat("_Normals", 1f);
            Stain.SetVector("_BaseColor", Color4(1.18f, 1.1f, 1.1f, 1f));
            SeeThrough(Stain, 2800);

            Puddle = Make(shader, 0.95f);
            Puddle.SetTexture("_BaseMap", Load("pool.png", false, true));
            Puddle.SetTexture("_BumpMap", Load("pool_n.png", true, true));
            if (Puddle.HasProperty("_Normals")) Puddle.SetFloat("_Normals", 1f);
            Puddle.SetVector("_BaseColor", Color4(1.18f, 1.1f, 1.1f, 1f));
            SeeThrough(Puddle, 2790); // under the stains, so what drips into it still shows

            Wet = Make(shader, 0.93f);
            Wet.SetVector("_BaseColor", Color4(0.25f, 0.0037f, 0.003f, 1f)); // about the red of the pictures
            _failed = false;
            return true;
        }

        public static Vector4 Color4(float r, float g, float b, float a) { Vector4 v = default; v.x = r; v.y = g; v.z = b; v.w = a; return v; }

        // Half in the shade: in full it mirrors the grey sky and fog, and blood looks pink.
        // Metal, shade and shine come from a picture, and without one the surface is polished metal.
        private static Material Make(Shader shader, float shine)
        {
            var m = new Material(shader) { hideFlags = HideFlags.DontUnloadUnusedAsset };
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", shine);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
            m.SetTexture("_MetallicGlossMap", Plain(0, 140, (byte)(shine * 255f)));
            return m;
        }

        // Fades by the picture's alpha and leaves nothing, not even shine, where that is zero.
        public static void SeeThrough(Material m, int queue)
        {
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 2f);
            m.SetFloat("_BlendSrc", 5f); m.SetFloat("_BlendDst", 10f); m.SetFloat("_ZWrite", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.renderQueue = queue;
        }

        public static Texture2D Plain(byte r, byte g, byte b)
        {
            var data = new byte[64];
            for (int i = 0; i < 64; i += 4) { data[i] = r; data[i + 1] = g; data[i + 2] = b; data[i + 3] = 255; }
            var t = new Texture2D(4, 4, TextureFormat.RGBA32, false, true) { hideFlags = HideFlags.DontUnloadUnusedAsset };
            t.LoadRawTextureData(new Il2CppStructArray<byte>(data));
            t.Apply(false, true);
            return t;
        }

        private static Texture2D Load(string file, bool linear, bool mips)
        {
            using var stream = typeof(Art).Assembly.GetManifestResourceStream("TimelineGore." + file);
            using var bytes = new MemoryStream();
            stream.CopyTo(bytes);
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, mips, linear) { hideFlags = HideFlags.DontUnloadUnusedAsset, wrapMode = TextureWrapMode.Clamp, filterMode = mips ? FilterMode.Trilinear : FilterMode.Bilinear };
            if (!ImageConversion.LoadImage(t, new Il2CppStructArray<byte>(bytes.ToArray()), true)) Mod.Log.Warning("Couldn't read " + file);
            if (mips) t.anisoLevel = 4; // floors are seen at a slant
            return t;
        }

        // Bodies don't slide or bounce.
        public static PhysicMaterial SkinPhysics
        {
            get
            {
                if (Geo.Alive(_skin)) return _skin;
                _skin = new PhysicMaterial { hideFlags = HideFlags.DontUnloadUnusedAsset };
                _skin.dynamicFriction = 0.85f; _skin.staticFriction = 0.95f; _skin.bounciness = 0f;
                _skin.frictionCombine = PhysicMaterialCombine.Average; _skin.bounceCombine = PhysicMaterialCombine.Minimum;
                return _skin;
            }
        }
    }

    // Decides what bleeds where, and keeps the pools under bodies.
    internal static class Effects
    {
        private const int MostPools = 24;
        private static readonly System.Random _random = new System.Random();
        private static Mesh _poolShape;
        private static readonly List<(GameObject go, float start, float size, Vector3 at)> _pools = new List<(GameObject, float, float, Vector3)>();
        private static int _ragdollLayer = -1;

        public static int WorldMask => ~(1 << 2);

        // Blood falls past bodies, or an arm underneath would keep the pool from forming.
        public static int StainMask => RagdollLayer > 0 ? WorldMask & ~(1 << RagdollLayer) : WorldMask;

        // A layer that lands on the floor but doesn't shove the player around, if the game has one.
        public static int RagdollLayer
        {
            get
            {
                if (_ragdollLayer >= 0) return _ragdollLayer;
                int ground = Math.Max(0, LayerMask.NameToLayer("Static")), player = LayerMask.NameToLayer("Player"), fallback = 0;
                for (int pass = 0; pass < 2; pass++)
                    foreach (var name in new[] { "Deciverse", "Decaverse", "Dynamic", "EnemyColliders" })
                    {
                        int l = LayerMask.NameToLayer(name);
                        if (l < 0 || Physics.GetIgnoreLayerCollision(l, 0) || Physics.GetIgnoreLayerCollision(l, ground)) continue;
                        if (pass == 0 && player >= 0 && !Physics.GetIgnoreLayerCollision(l, player)) continue;
                        Mod.Log.Msg($"Ragdolls use layer {name}");
                        return _ragdollLayer = l;
                    }
                Mod.Log.Msg("Ragdolls use the default layer");
                return _ragdollLayer = fallback;
            }
        }

        public static float R(float from, float to) => from + (float)_random.NextDouble() * (to - from);
        public static T Any<T>(T[] from) => from[_random.Next(from.Length)];

        // Done while a level loads, so the first shot doesn't stutter.
        public static void Preload() { if (Art.Ready()) WoundLayer.Prepare(); }

        // A direction a bit off from another one.
        internal static Vector3 Around(Vector3 dir, float spread) => Geo.Norm(Geo.V(dir.x + R(-spread, spread), dir.y + R(-spread, spread), dir.z + R(-spread, spread)));

        // A little comes back out of the entry. Most follows the bullet out of the other side and lands on what is behind.
        public static void Hit(Vector3 entry, Vector3 normal, Vector3 exit, Vector3 dir, float amount, bool through)
        {
            if (!Art.Ready()) return;
            for (int i = (int)(13.5f * amount); i > 0; i--) Drops.Add(entry, Geo.Mul(Around(normal, 0.6f), R(0.6f, 2.8f)), R(0.0007f, 0.0017f), false);
            for (int i = (int)(6 * amount); i > 0; i--) Drops.Add(entry, Geo.Mul(Around(normal, 0.5f), R(0.4f, 1.6f)), R(0.002f, 0.0042f), true);
            // What is underneath gets it too.
            Stains.Splatter(entry, Geo.Norm(Geo.V(normal.x * 0.4f + R(-0.2f, 0.2f), -1f, normal.z * 0.4f + R(-0.2f, 0.2f))), 2.5f, amount * R(0.1f, 0.17f), Any(Art.Small), false);
            if (!through) return;

            for (int i = (int)(39 * amount); i > 0; i--) Drops.Add(exit, Geo.Mul(Around(dir, 0.32f), R(2.5f, 9f)), R(0.0006f, 0.0016f), false);
            for (int i = (int)(19.5f * amount); i > 0; i--) Drops.Add(exit, Geo.Mul(Around(dir, 0.4f), R(1.2f, 6f)), R(0.0018f, 0.0045f), true);
            for (int i = (int)(6 * amount); i > 0; i--) Drops.Add(exit, Geo.Mul(Around(dir, 0.45f), R(1.5f, 4.5f)), R(0.0045f, 0.008f), true); // thick lumps

            Stains.Splatter(exit, Geo.Norm(Geo.V(dir.x + R(-0.05f, 0.05f), dir.y - R(0f, 0.08f), dir.z + R(-0.05f, 0.05f))), 3.5f, amount * R(0.245f, 0.39f), Any(Art.Big), true);
            for (int i = 0; i < 2; i++) Stains.Splatter(exit, Geo.Norm(Geo.V(dir.x + R(-0.3f, 0.3f), dir.y + R(-0.5f, 0.1f), dir.z + R(-0.3f, 0.3f))), 3.5f, amount * R(0.073f, 0.16f), Any(Art.Small), false);
            Stains.Splatter(exit, Geo.Norm(Geo.V(dir.x * 0.5f + R(-0.25f, 0.25f), -1f, dir.z * 0.5f + R(-0.25f, 0.25f))), 2.5f, amount * R(0.17f, 0.26f), Any(Art.Big), false);
        }

        // A blade flings blood along its swing, something blunt squirts it out sideways.
        public static void Swing(Vector3 at, Vector3 normal, Vector3 dir, bool blade)
        {
            if (!Art.Ready()) return;
            for (int i = 0; i < 24; i++) Drops.Add(at, Geo.Add(Geo.Mul(Around(blade ? dir : normal, 0.35f), R(1f, 4.5f)), Geo.Mul(normal, R(0.2f, 1f))), i % 2 == 0 ? R(0.0007f, 0.0016f) : R(0.002f, 0.0048f), i % 2 == 1);
            Stains.Splatter(at, Geo.Norm(Geo.V(dir.x * 0.6f, -1f, dir.z * 0.6f)), 2.5f, R(0.14f, 0.24f), Any(Art.Small), false);
        }

        // Slowly spreads under a body: a big one, and smaller ones around it that run into it.
        public static void Pool(Vector3 at, float height)
        {
            if (!Art.Ready()) return;
            float size = R(0.92f, 1.2f) * height / 1.75f, turn = R(0f, 6.283f);
            if (!Puddle(at, size, 0f)) return;
            for (int i = 0; i < 3; i++)
            {
                float a = turn + i * 2.094f + R(-0.5f, 0.5f), far = size * R(0.45f, 0.7f);
                Puddle(Geo.V(at.x + MathF.Cos(a) * far, at.y, at.z + MathF.Sin(a) * far), size * R(0.4f, 0.65f), R(2f, 9f));
            }
        }

        // Is this already well inside a pool? Then a drop just disappears in it.
        public static bool InPool(Vector3 at)
        {
            float now = _pools.Count > 0 ? Time.time : 0f;
            foreach (var (go, start, size, middle) in _pools)
            {
                if (!Geo.Alive(go)) continue;
                if (Geo.Dist(middle, at) < Spread(now, start, size) * 0.42f) return true;
            }
            return false;
        }

        private static float Spread(float now, float start, float size)
        {
            float k = Math.Clamp((now - start) / 35f, 0f, 1f);
            return 0.02f + (size - 0.02f) * (1f - (1f - k) * (1f - k));
        }

        private static bool Puddle(Vector3 at, float size, float later)
        {
            Vector3 down = Geo.V(0f, -1f, 0f);
            if (!Physics.Raycast(Geo.Along(at, down, -0.05f), down, out var hit, 2f, StainMask, QueryTriggerInteraction.Ignore) || Geo.Alive(hit.rigidbody) || hit.normal.y < 0.85f) return false;

            var go = new GameObject("GorePool");
            if (!Geo.Alive(_poolShape)) _poolShape = PoolMesh();
            go.AddComponent<MeshFilter>().sharedMesh = _poolShape;
            var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = Art.Puddle; r.shadowCastingMode = ShadowCastingMode.Off;
            // Turned any way around the floor's own up.
            Vector3 side = Geo.AnyPerpendicular(hit.normal), other = Geo.Cross(hit.normal, side); float a = R(0f, 6.283f);
            go.transform.SetPositionAndRotation(Geo.Along(hit.point, hit.normal, 0.0011f + _pools.Count % 12 * 0.0001f), Quaternion.LookRotation(hit.normal, Geo.Along(Geo.Mul(side, MathF.Cos(a)), other, MathF.Sin(a))));
            go.transform.localScale = Geo.V(0.001f, 0.001f, 1f);

            if (_pools.Count >= MostPools) { Remove(_pools[0].go); _pools.RemoveAt(0); }
            _pools.Add((go, Time.time + later, size, hit.point));
            return true;
        }

        private static Mesh PoolMesh()
        {
            var v = new Vector3[4]; var no = new Vector3[4]; var ta = new Vector4[4]; var uv = new Vector2[4];
            for (int i = 0; i < 4; i++)
            {
                float x = i == 1 || i == 2 ? 1f : 0f, y = i >= 2 ? 1f : 0f;
                v[i] = Geo.V(x * 2f - 1f, y * 2f - 1f, 0f); no[i] = Geo.V(0f, 0f, 1f); ta[i] = Art.Color4(1f, 0f, 0f, 1f);
                Vector2 c = default; c.x = x; c.y = y; uv[i] = c;
            }
            var m = new Mesh { hideFlags = HideFlags.DontUnloadUnusedAsset };
            m.vertices = new Il2CppStructArray<Vector3>(v); m.normals = new Il2CppStructArray<Vector3>(no); m.tangents = new Il2CppStructArray<Vector4>(ta); m.uv = new Il2CppStructArray<Vector2>(uv);
            m.triangles = new Il2CppStructArray<int>(new[] { 0, 1, 2, 0, 2, 3 });
            m.RecalculateBounds();
            return m;
        }
        // For avatars that can't be painted: a blood picture bent around the body.
        public static (GameObject go, Mesh mesh) Patch(Vector3 point, Vector3 normal, Vector3 along, float radius, float size)
        {
            if (!Art.Ready()) return (null, null);
            const int steps = 6, side = steps + 1;
            Art.UV(Any(Art.Small), out float left, out float bottom, out float part);
            var v = new Vector3[side * side]; var no = new Vector3[v.Length]; var ta = new Vector4[v.Length]; var uv = new Vector2[v.Length]; var t = new List<int>();
            for (int y = 0, i = 0; y < side; y++)
                for (int x = 0; x < side; x++, i++)
                {
                    float fx = x / (float)steps, fy = y / (float)steps, a = Math.Clamp((fx * 2f - 1f) * size / radius, -1.3f, 1.3f), sin = MathF.Sin(a), cos = MathF.Cos(a);
                    v[i] = Geo.V(sin * radius, (fy * 2f - 1f) * size, (cos - 1f) * radius);
                    no[i] = Geo.V(sin, 0f, cos); ta[i] = Art.Color4(cos, 0f, -sin, 1f);
                    Vector2 c = default; c.x = left + part * fx; c.y = bottom + part * fy; uv[i] = c;
                    if (x < steps && y < steps) t.AddRange(new[] { i, i + 1, i + side + 1, i, i + side + 1, i + side });
                }
            var m = new Mesh();
            m.vertices = new Il2CppStructArray<Vector3>(v); m.normals = new Il2CppStructArray<Vector3>(no); m.tangents = new Il2CppStructArray<Vector4>(ta); m.uv = new Il2CppStructArray<Vector2>(uv);
            m.triangles = new Il2CppStructArray<int>(t.ToArray());
            m.RecalculateBounds();

            var go = new GameObject("GoreWound");
            go.AddComponent<MeshFilter>().sharedMesh = m;
            var r = go.AddComponent<MeshRenderer>(); r.sharedMaterial = Art.Stain; r.shadowCastingMode = ShadowCastingMode.Off;
            go.transform.SetPositionAndRotation(Geo.Along(point, normal, 0.004f), Quaternion.LookRotation(normal, along));
            return (go, m);
        }

        public static void Tick()
        {
            float now = Time.time;
            for (int i = 0; i < _pools.Count; i++)
            {
                var (go, start, size, _) = _pools[i];
                float k = (now - start) / 35f;
                if (k < 0f || k > 1.02f || !Geo.Alive(go)) continue;
                float s = Spread(now, start, size);
                go.transform.localScale = Geo.V(s, s, 1f);
            }
            Drops.Tick(Time.deltaTime);
            long since = Cost.Start;
            Stains.Tick(now);
            Cost.Add(Cost.Stains, since);
            Cost.Tick(Drops.Count);
        }

        public static void Remove(UnityEngine.Object o) { if (Geo.Alive(o)) UnityEngine.Object.Destroy(o); }

        public static void Clear() { foreach (var p in _pools) Remove(p.go); _pools.Clear(); Drops.Clear(); Stains.Clear(); }

        // The level took everything with it.
        public static void Forget() { _pools.Clear(); Drops.Forget(); Stains.Forget(); }
    }
}
