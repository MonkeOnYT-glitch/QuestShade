using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace QuestShade
{
    // Walls, floors, pillars, shelves: everything in the level that can't move, drawn with its real mesh into a second shadow map.
    // These things stay put, so the map is kept and only drawn again when you have walked a bit, the sun turned, a new part of the
    // level loaded or a few seconds passed (doors and lifts move now and then). In between it costs the CPU next to nothing.
    // Level meshes are merged by Unity (static batching), so copies can't be made of them: the renderers themselves are drawn.
    internal static class WallShadows
    {
        private const float Range = 18f, Depth = 120f, Walk = 3f, Refresh = 10f;
        public static ShadowRes Quality = ShadowRes.High; private static int Res = 2048; // the level is only drawn again when you walk, so fps doesn't change its size
        private const int MaxDraws = 400, PerFrame = 60;

        private struct Item { public Renderer R; public Vector3 C, E; public int Subs; public uint Solid; public bool Sun; public float D; public Material[] Cut; }
        private static readonly List<Item> _items = new List<Item>(), _draw = new List<Item>();
        private static Il2CppArrayBase<MeshRenderer> _found;
        private static int _next, _scenes = -1, _static = -2;
        private static readonly int SMOriginId = Shader.PropertyToID("_QS_SMOrigin"), SMDirId = Shader.PropertyToID("_QS_SMDir"), SMModeId = Shader.PropertyToID("_QS_SMMode");
        private static float _findAt = -1f, _drawnAt = -99f, _roofAt, _clip = 1e6f, _drawnClip;
        private static Vector3 _at, _dir;
        private static bool _ready, _dirty, _logged, _failed;
        private static readonly ShadowTiles _tile = new ShadowTiles("_QS_SWTile");
        private static RenderTexture _rt;
        private static Material _mat;
        private static CommandBuffer _cb;
        private static Vector4 _origin;

        public static Func<Transform, bool> InRig; // part of a player (anyone's): those have their own shadows

        private static readonly int TexId = Shader.PropertyToID("_QS_SWTex"), MId = Shader.PropertyToID("_QS_SW"), VPId = Shader.PropertyToID("_QS_SWVP"),
            OriginId = Shader.PropertyToID("_QS_SWOrigin"), DrawId = Shader.PropertyToID("_QS_SWDraw"), DirId = Shader.PropertyToID("_QS_SWDir"), ParamsId = Shader.PropertyToID("_QS_SWParams");

        public static void OnLevel()
        {
            _flOn = 0; _flDraw.Clear(); _sunItems = 0;
            _items.Clear(); _draw.Clear(); _found = null; _next = 0; _ready = false; _logged = false; _scenes = -1;
            _findAt = Time.unscaledTime + 3f; _job = null;
            Shader.SetGlobalVector(OriginId, Vector4.zero);
        }

        public static void Off() { if (_ready) Shader.SetGlobalVector(OriginId, Vector4.zero); _ready = false; }

        // Per camera: w is the darkness, 0 for cameras without shadows.
        public static void BeginCamera(float dark) { if (_ready) Shader.SetGlobalVector(OriginId, new Vector4(_origin.x, _origin.y, _origin.z, dark * _open)); }
        private static float _open = 1f; private static bool _guess; // a guessed sun only throws wall shadows under the open sky

        // Crash guard: the file is there while the first few maps of this session are drawn, and gone once that went fine.
        private static string Guard => System.IO.Path.Combine(Config.Root, "wall-shadows.txt");
        private static bool _checked; private static int _maps; private static float _safeAt;

        // sun: draw the sun's map too, not only keep the list of level objects ready for the flashlight.
        public static void Tick(Vector3 head, Vector3 dir, bool sun, bool guess = false)
        {
            _guess = guess; _open = !guess ? 1f : _ready ? Mathf.MoveTowards(_open, _clip < 1e5f ? 0f : 1f, Mathf.Min(Time.unscaledDeltaTime, 0.1f)) : 0f;
            if (_failed || ShaderPack.WallCaster == null) return;
            if (!_checked)
            {
                _checked = true;
                try { if (System.IO.File.Exists(Guard) && System.IO.File.ReadAllText(Guard) == Mod.BuildVersion) { _failed = true; Mod.Log.Warning("Wall shadows: the game closed while they were starting last time, so they stay off in this version. Delete wall-shadows.txt to try again."); return; } } catch { }
            }
            try { Run(head, dir, sun); }
            catch (Exception e) { _failed = true; Off(); Mod.Log.Warning("Wall shadows: turned off after an error (not a crash): " + e); }
        }

        private static Vector3 _foundAt; private static float _foundT;
        private static void Run(Vector3 head, Vector3 dir, bool sun)
        {
            float now = Time.unscaledTime;
            int scenes = SceneManager.sceneCount;
            if (scenes != _scenes) { if (_scenes >= 0 || _findAt < 0f) _findAt = now + 1.5f; _scenes = scenes; } // the level streamed a part in or out
            if (_findAt >= 0f && now >= _findAt && _found == null) { _findAt = -1f; _foundAt = head; _foundT = now; _found = UnityEngine.Object.FindObjectsOfType<MeshRenderer>(); _next = 0; _fresh.Clear(); }
            // Things that appeared after the level loaded, once you are somewhere else.
            else if (_found == null && _findAt < 0f && now - _foundT > 20f && (head - _foundAt).sqrMagnitude > 625f) _findAt = now;
            if (_found != null) Sort();
            if (_sunItems == 0 || !sun) { _job = null; Off(); return; }

            // Indoors the sun would be blocked by the ceiling and the whole room would go dark (its baked light is dark enough already),
            // so only what is below the ceiling over your head casts.
            if (now >= _roofAt)
            {
                _roofAt = now + 0.5f;
                float clip = 1e6f;
                int pl = 0; try { pl = Shadows.PlayerLayers != null ? Shadows.PlayerLayers() & ~1 : 0; } catch { }
                var hits = Physics.RaycastAll(head, Vector3.up, 40f, ~(1 << 2) & ~pl, QueryTriggerInteraction.Ignore);
                if (hits != null) foreach (var h in hits)
                { var c = h.collider; if (c == null || c.attachedRigidbody != null || h.normal.y > -0.3f) continue; clip = Mathf.Min(clip, h.point.y - 0.05f); }
                _clip = clip;
            }
            if (_guess && _clip < 1e5f && _open <= 0f) { _job = null; Off(); return; }
            float age = now - _drawnAt;
            bool again = !_ready || (_job == null && Res != ShadowMap.Size(Quality)) || (_dirty && age > 0.5f) || age > Refresh || (head - _at).sqrMagnitude > Walk * Walk
                || (age > 0.25f && Vector3.Angle(dir, _dir) > 0.3f) || (age > 0.5f && Mathf.Abs(_clip - _drawnClip) > 0.3f);
            if (_maps > 0 && _safeAt > 0f && now > _safeAt) { _safeAt = 0f; try { System.IO.File.Delete(Guard); } catch { } }
            if (again && _maps++ == 0) { _safeAt = now + 5f; try { System.IO.File.WriteAllText(Guard, Mod.BuildVersion); } catch { } }
            if (again && _job == null) _job = Draw(head, dir.normalized);
            if (_job != null) { long t0 = Prof.Now; if (!_job.MoveNext()) _job = null; Prof.Add("(drawing wall shadows)", t0); }
        }

        // Looks at a few renderers per frame: a level has thousands.
        private static bool _painted; private static int _sunItems;
        private static readonly List<Item> _fresh = new List<Item>();
        private static void Sort()
        {
            int end = Mathf.Min(_next + PerFrame, _found.Length);
            if (_static == -2) _static = LayerMask.NameToLayer("Static");
            int pl = 0; try { pl = Shadows.PlayerLayers != null ? Shadows.PlayerLayers() & ~1 : 0; } catch { }
            // A level with its light painted in has the shadows of its walls in there already. A second one from here never matched those and
            // ended somewhere on the ground, at a line that walked along with you. Only small things that were left out of it still cast.
            if (_next == 0) { _painted = false; try { var lm = LightmapSettings.lightmaps; _painted = lm != null && lm.Length > 0; } catch { } }
            for (; _next < end; _next++)
            {
                try
                {
                    var r = _found[_next];
                    if (r == null) continue; // switched off right now is fine: levels switch parts on when you get near, and that is looked at when drawing
                    var go = r.gameObject;
                    if ((pl & (1 << go.layer)) != 0) continue;
                    var b = r.bounds; var e = b.extents;
                    if (e.x < 0.08f && e.y < 0.08f && e.z < 0.08f) continue;
                    if (e.x > 150f && e.z > 150f && e.y > 60f) continue; // a sky dome
                    string name = go.name;
                    if (name.StartsWith("QuestShade", StringComparison.Ordinal) || Shadows.LowDetail(r.transform)) continue;
                    if (go.layer != _static && (r.GetComponentInParent<Rigidbody>() != null || r.GetComponentInParent<Il2CppSLZ.Marrow.Interaction.MarrowEntity>() != null)) continue; // can be moved: has its own shadow
                    if (InRig != null && InRig(r.transform)) continue;
                    uint solid = 0; int n = 0; Material[] cut = null;
                    foreach (var m in r.sharedMaterials)
                    {
                        if (n >= 32) break;
                        if (m != null && m.renderQueue < 2450) solid |= 1u << n;
                        else if (m != null && m.renderQueue < 2900) { var cm = Shadows.CutFor(m); if (cm != null) { cut ??= new Material[32]; cut[n] = cm; } else if (Shadows.Dense(m)) solid |= 1u << n; }
                        n++;
                    }
                    if (solid == 0 && cut == null) continue; // glass, light shafts, decals
                    _fresh.Add(new Item { R = r, C = b.center, E = e, Subs = n, Solid = solid, Cut = cut, Sun = !_painted || ((r.lightmapIndex < 0 || r.lightmapIndex >= 0xFFFE) && e.x < 3f && e.y < 4f && e.z < 3f) });
                }
                catch { }
            }
            if (_next < _found.Length) return;
            int total = _found.Length; _found = null;
            _items.Clear(); _items.AddRange(_fresh); _sunItems = 0; foreach (var it in _items) if (it.Sun) _sunItems++;
            Mod.Log.Msg($"Wall shadows: {_items.Count} walls / fixed objects, {_sunItems} cast from the sun{(_painted ? " (this level has the rest painted in)" : "")}");
             _fresh.Clear(); _dirty = true; Lamps.WallsOld = true;
            if (!_logged) { _logged = true; Mod.Log.Msg($"Wall shadows: {_items.Count} fixed level objects can cast ({total} looked at)"); }
        }

        // ---- The flashlight: everything fixed inside its cone, added to the map that already has your hands, props and NPCs in it.
        private const int MaxFlash = 90;
        private static CommandBuffer _flCb; private static readonly List<Item> _flDraw = new List<Item>(); private static int _flOn; private static bool _flFailed;
        private static float _flPickAt; private static Vector3 _flAt, _flDir;

        public static void DrawFlash(RenderTexture rt, Vector3 at, Vector3 fwd, float angle, float range, Matrix4x4 vp)
        {
            if (_flFailed || _failed || _items.Count == 0 || ShaderPack.WallCaster == null || rt == null) return;
            try
            {
                long t0 = Prof.Now;
                if (_mat == null) _mat = new Material(ShaderPack.WallCaster) { name = "QuestShade_WallCaster", hideFlags = HideFlags.HideAndDontSave };
                if (_mat.passCount < 2) { _flFailed = true; return; }
                // Which walls: worked out a few times a second with some room around the beam, not every frame.
                float now = Time.unscaledTime;
                if (now >= _flPickAt || _flOn == 0 || (at - _flAt).sqrMagnitude > 0.25f || Vector3.Angle(fwd, _flDir) > 8f) { _flPickAt = now + 0.5f; _flAt = at; _flDir = fwd; PickFlash(_flDraw, at, fwd, angle * 0.5f + 12f, range, MaxFlash, false); if (_flOn++ == 0) Mod.Log.Msg($"Flashlight: {_flDraw.Count} walls / fixed objects block the beam"); RecordFlash(rt); }
                if (_flDraw.Count == 0) return;
                Shader.SetGlobalMatrix(VPId, vp);
                Shader.SetGlobalVector(DrawId, new Vector4(at.x, at.y, at.z, 0f));
                Graphics.ExecuteCommandBuffer(_flCb);
                Prof.Add("(drawing flashlight walls)", t0);
            }
            catch (Exception e) { _flFailed = true; Mod.Log.Warning("Flashlight walls: turned off after an error (not a crash): " + e); }
        }

        private static void RecordFlash(RenderTexture rt)
        {
            _flCb ??= new CommandBuffer { name = "QuestShade flashlight walls" };
            _flCb.Clear();
            _flCb.SetRenderTarget(new RenderTargetIdentifier(rt));
            foreach (var it in _flDraw)
            {
                if (it.R == null || !it.R.enabled || !it.R.gameObject.activeInHierarchy) continue;
                for (int s = 0; s < it.Subs; s++) if ((it.Solid & (1u << s)) != 0) _flCb.DrawRenderer(it.R, _mat, s, 1);
            }
        }

        // Once per lamp, into a picture of its own: how far its light gets before it hits a wall.
        private static CommandBuffer _lpCb; private static readonly List<Item> _lpDraw = new List<Item>();
        public static void DrawLamp(RenderTexture rt, Vector3 at, Vector3 fwd, float angle, float range, Matrix4x4 vp)
        {
            if (_mat == null && ShaderPack.WallCaster != null) _mat = new Material(ShaderPack.WallCaster) { name = "QuestShade_WallCaster", hideFlags = HideFlags.HideAndDontSave };
            _lpCb ??= new CommandBuffer { name = "QuestShade lamp walls" };
            _lpCb.Clear();
            _lpCb.SetRenderTarget(new RenderTargetIdentifier(rt));
            _lpCb.ClearRenderTarget(false, true, new Color(1000f, 0f, 0f, 1f));
            if (!_failed && _mat != null && _mat.passCount >= 2)
            {
                PickFlash(_lpDraw, at, fwd, angle * 0.5f + 5f, range, 140, true);
                foreach (var it in _lpDraw)
                {
                    if (it.R == null || !it.R.enabled || !it.R.gameObject.activeInHierarchy) continue;
                    for (int s = 0; s < it.Subs; s++) if ((it.Solid & (1u << s)) != 0) _lpCb.DrawRenderer(it.R, _mat, s, 1);
                }
            }
            Shader.SetGlobalMatrix(VPId, vp);
            Shader.SetGlobalVector(DrawId, new Vector4(at.x, at.y, at.z, 0f));
            Graphics.ExecuteCommandBuffer(_lpCb);
        }

        private static void PickFlash(List<Item> to, Vector3 at, Vector3 fwd, float half, float range, int max, bool lamp)
        {
            to.Clear();
            float cos = Mathf.Cos(half * Mathf.Deg2Rad), sin = Mathf.Sin(half * Mathf.Deg2Rad);
            for (int i = 0; i < _items.Count; i++)
            {
                var it = _items[i]; var e = it.E;
                it.D = Gap(it.C.x - at.x, e.x) + Gap(it.C.y - at.y, e.y) + Gap(it.C.z - at.z, e.z);
                if (it.D > range * range) continue;
                // The lamp's own shade and holder, or the post it hangs on.
                if (lamp && it.D <= 0.0025f && e.x < 0.8f && e.y < 0.8f && e.z < 0.8f) continue;
                if (lamp && it.D <= 0f && (e.x < 0.8f || e.y < 0.8f || e.z < 0.8f)) continue;
                float vx = it.C.x - at.x, vy = it.C.y - at.y, vz = it.C.z - at.z;
                float r = (float)Math.Sqrt(e.x * e.x + e.y * e.y + e.z * e.z), along = vx * fwd.x + vy * fwd.y + vz * fwd.z, d2 = vx * vx + vy * vy + vz * vz;
                if (along < -r || along > range + r) continue;
                // Ball against cone.
                float side = (float)Math.Sqrt(Math.Max(0f, d2 - along * along));
                if (d2 > r * r && side * cos - along * sin > r) continue;
                to.Add(it);
            }
            if (to.Count > max) { to.Sort((a, b) => a.D.CompareTo(b.D)); to.RemoveRange(max, to.Count - max); }
        }

        // Spread over about ten frames (it was one frame of 35-45 ms every two metres you walked); the map you have stays up until then.
        // Plain numbers on purpose: in a mod every Vector3 sum is a slow call into the game, and this is thousands of them.
        private static System.Collections.IEnumerator _job;
        private const int RecordPerFrame = 40;
        private static float Abs(float v) => v < 0f ? -v : v;
        private static float Gap(float d, float e) { d = Abs(d) - e; return d > 0f ? d * d : 0f; }

        private static System.Collections.IEnumerator Draw(Vector3 head, Vector3 dir)
        {
            float clip = _clip; _dirty = false;
            if (_mat == null) _mat = new Material(ShaderPack.WallCaster) { name = "QuestShade_WallCaster", hideFlags = HideFlags.HideAndDontSave };
            int size = ShadowMap.Size(Quality);
            if (_rt != null && Res != size) { _rt.Release(); UnityEngine.Object.Destroy(_rt); _rt = null; Shader.SetGlobalVector(OriginId, Vector4.zero); _ready = false; }
            Res = size;
            if (_rt == null)
            {
                var fmt = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RHalf) ? RenderTextureFormat.RHalf : RenderTextureFormat.RFloat;
                _rt = new RenderTexture(Res, Res, 16, fmt, RenderTextureReadWrite.Linear)
                { name = "QuestShade_WallShadowMap", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, useMipMap = false, hideFlags = HideFlags.HideAndDontSave };
            }
            if (!_rt.IsCreated()) _rt.Create();
            _cb ??= new CommandBuffer { name = "QuestShade wall shadows" };

            var rot = Quaternion.LookRotation(dir, Mathf.Abs(dir.y) > 0.99f ? Vector3.forward : Vector3.up);
            Vector3 right = rot * Vector3.right, up = rot * Vector3.up;
            float texel = 2f * Range / Res;
            // Whole texels, so edges stay put when the map moves along with you.
            Vector3 center = right * (Mathf.Round(Vector3.Dot(head, right) / texel) * texel) + up * (Mathf.Round(Vector3.Dot(head, up) / texel) * texel) + dir * Vector3.Dot(head, dir);
            Vector3 origin = center - dir * (Depth * 0.5f);

            _draw.Clear();
            for (int i = 0; i < _items.Count; i++)
            {
                var it = _items[i]; var e = it.E;
                if (!it.Sun || it.C.y - e.y > clip) continue;
                float vx = it.C.x - origin.x, vy = it.C.y - origin.y, vz = it.C.z - origin.z;
                if (Abs(vx * right.x + vy * right.y + vz * right.z) > Range + Abs(right.x) * e.x + Abs(right.y) * e.y + Abs(right.z) * e.z) continue;
                if (Abs(vx * up.x + vy * up.y + vz * up.z) > Range + Abs(up.x) * e.x + Abs(up.y) * e.y + Abs(up.z) * e.z) continue;
                float z = vx * dir.x + vy * dir.y + vz * dir.z, rz = Abs(dir.x) * e.x + Abs(dir.y) * e.y + Abs(dir.z) * e.z;
                if (z + rz < 0f || z - rz > Depth) continue;
                it.D = Gap(it.C.x - head.x, e.x) + Gap(it.C.y - head.y, e.y) + Gap(it.C.z - head.z, e.z);
                _draw.Add(it);
            }
            if (_draw.Count > MaxDraws) { _draw.Sort((a, b) => a.D.CompareTo(b.D)); _draw.RemoveRange(MaxDraws, _draw.Count - MaxDraws); }

            var view = Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) * Matrix4x4.TRS(origin, rot, Vector3.one).inverse;
            var proj = Matrix4x4.Ortho(-Range, Range, -Range, Range, 0.02f, Depth);
            _cb.Clear();
            _cb.SetGlobalMatrix(VPId, GL.GetGPUProjectionMatrix(proj, true) * view);
            // Counted from your head, like the other map: counted from 30 m up, the floor's distance only had steps of 3 cm, and every floor
            // and wall put lines and speckles on itself.
            _cb.SetGlobalVector(DrawId, new Vector4(center.x, center.y, center.z, clip));
            // (What the see-through ones use; the other map sets its own right before it draws.)
            _cb.SetGlobalVector(SMOriginId, new Vector4(center.x, center.y, center.z, 0f)); _cb.SetGlobalVector(SMDirId, new Vector4(dir.x, dir.y, dir.z, 0f)); _cb.SetGlobalFloat(SMModeId, 0f);
            _cb.SetRenderTarget(new RenderTargetIdentifier(_rt), RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
            _cb.ClearRenderTarget(true, true, new Color(1000f, 0f, 0f, 1f));
            int drawn = 0, atOnce = _ready ? RecordPerFrame : 100;
            for (int i = 0; i < _draw.Count; i++)
            {
                if (i % atOnce == atOnce - 1) yield return null;
                var it = _draw[i];
                if (it.R == null || !it.R.enabled || !it.R.gameObject.activeInHierarchy) continue;
                for (int s = 0; s < it.Subs; s++)
                    if ((it.Solid & (1u << s)) != 0) _cb.DrawRenderer(it.R, _mat, s, 0);
                    else if (it.Cut != null && it.Cut[s] != null && it.C.y + it.E.y < clip) _cb.DrawRenderer(it.R, it.Cut[s], s, 0);
                drawn++;
            }
            _tile.Record(_cb, _rt, 128, 128);
            yield return null;
            Graphics.ExecuteCommandBuffer(_cb);
            _tile.Use();
            Shader.SetGlobalMatrix(MId, Matrix4x4.TRS(new Vector3(0.5f, 0.5f, 0f), Quaternion.identity, new Vector3(0.5f, 0.5f, 1f)) * proj * view);
            Shader.SetGlobalVector(DirId, new Vector4(dir.x, dir.y, dir.z, 1f / Res));
            Shader.SetGlobalVector(ParamsId, new Vector4(texel, 0f, 0f, 0f));
            Shader.SetGlobalTexture(TexId, _rt);
            _origin = center; _at = head; _dir = dir; _drawnAt = Time.unscaledTime; _drawnClip = clip;
            if (!_ready) Mod.Log.Msg($"Wall shadows on: {drawn} walls / fixed objects around you{(clip < 1e5f ? ", indoors (the ceiling doesn't cast)" : "")}");
            _ready = true;
        }
    }
}
