using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace QuestShade
{
    // Walls, floors, pillars, shelves: everything in the level that can't move, drawn with its real mesh into a second shadow map.
    // These things stay put, so the map is kept and only drawn again when you have walked a bit, the sun turned, a new part of the
    // level loaded or something in it moved (doors and lifts). In between it costs next to nothing.
    // Level meshes are merged by Unity (static batching), so copies can't be made of them: the renderers themselves are drawn.
    // There are two of these maps: you see one while the other is drawn, a small portion every frame. (All at once was a hitch every few steps.)
    internal static unsafe partial class WallShadows
    {
        private const float Range = 18f, Depth = 120f, Walk = 3f, Refresh = 10f;
        public static ShadowRes Quality = ShadowRes.High; private static int Res = 2048; // the level is only drawn again when you walk, so fps doesn't change its size
        private const int MaxDraws = 400, Portion = 40, PortionTris = 80000; // the last two: how much of it goes into one frame

        private static readonly List<Item> _draw = new List<Item>();
        private static readonly int SMOriginId = Shader.PropertyToID("_QS_SMOrigin"), SMDirId = Shader.PropertyToID("_QS_SMDir"), SMModeId = Shader.PropertyToID("_QS_SMMode"), SMZoomId = Shader.PropertyToID("_QS_SMZoom");
        private static float _drawnAt = -99f, _checkAt, _roofAt, _clip = 1e6f, _drawnClip, _atX, _atY, _atZ, _dirX, _dirY, _dirZ;
        private static bool _ready, _dirty, _failed;
        private static readonly ShadowTiles _tile = new ShadowTiles("_QS_SWTile");
        private static RenderTexture _rt, _back;
        private static Material _mat; private static IntPtr _matP;
        private static CommandBuffer _cb;
        private static Vector4 _origin;

        public static Func<Transform, bool> InRig; // part of a player (anyone's): those have their own shadows

        private static readonly int TexId = Shader.PropertyToID("_QS_SWTex"), MId = Shader.PropertyToID("_QS_SW"), VPId = Shader.PropertyToID("_QS_SWVP"),
            OriginId = Shader.PropertyToID("_QS_SWOrigin"), DrawId = Shader.PropertyToID("_QS_SWDraw"), DirId = Shader.PropertyToID("_QS_SWDir"), ParamsId = Shader.PropertyToID("_QS_SWParams");

        public static void OnLevel()
        {
            _flOn = 0; _flDraw.Clear(); _lpDraw.Clear(); _draw.Clear(); _close.Clear(); _ready = false; _job = null;
            ForgetLevel();
            Shader.SetGlobalVector(OriginId, Vector4.zero);
        }

        public static void Off() { if (_ready) Shader.SetGlobalVector(OriginId, Vector4.zero); _ready = false; }

        // Per camera: w is the darkness, 0 for cameras without shadows.
        public static void BeginCamera(float dark) { if (_ready) Fast.Set(OriginId, _origin.x, _origin.y, _origin.z, dark * _open); }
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

        private static void Run(Vector3 head, Vector3 dir, bool sun)
        {
            float now = Time.unscaledTime;
            Look(now, head.x, head.y, head.z);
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
            float len = (float)Math.Sqrt(dir.x * dir.x + dir.y * dir.y + dir.z * dir.z); if (len < 1e-5f) return;
            float dx = dir.x / len, dy = dir.y / len, dz = dir.z / len;
            if (_job == null)
            {
                float age = now - _drawnAt, wx = head.x - _atX, wy = head.y - _atY, wz = head.z - _atZ;
                bool again = !_ready || Res != Want() || (_dirty && age > 0.5f) || wx * wx + wy * wy + wz * wz > Walk * Walk
                    || (age > 0.25f && dx * _dirX + dy * _dirY + dz * _dirZ < 0.9999863f) // turned by 0.3 degrees
                    || (age > 0.5f && Abs(_clip - _drawnClip) > 0.3f);
                // Doors and lifts: looked after every few seconds, drawn again only if one of them did move. (It was drawn again every time.)
                if (!again && now > _checkAt) { _checkAt = now + Refresh; again = age > 60f; for (int i = 0; i < _draw.Count && !again; i++) again = _draw[i].Rev != _draw[i].Sun; }
                if (again) { if (_maps++ == 0) { _safeAt = now + 5f; try { System.IO.File.WriteAllText(Guard, Mod.BuildVersion); } catch { } } _job = Draw(head, dx, dy, dz); }
            }
            if (_maps > 0 && _safeAt > 0f && now > _safeAt) { _safeAt = 0f; try { System.IO.File.Delete(Guard); } catch { } }
            if (_job != null) { long t0 = Prof.Now; if (!_job.MoveNext()) _job = null; Prof.Add("(drawing wall shadows)", t0); }
        }

        // Plain numbers on purpose: in a mod every Vector3 sum is a slow call into the game, and this is thousands of them.
        private static System.Collections.IEnumerator _job;
        private static float Abs(float v) => v < 0f ? -v : v;
        private static float Gap(float d, float e) { d = Abs(d) - e; return d > 0f ? d * d : 0f; }

        private static bool Caster()
        {
            if (_mat == null && ShaderPack.WallCaster != null) { _mat = new Material(ShaderPack.WallCaster) { name = "QuestShade_WallCaster", hideFlags = HideFlags.HideAndDontSave }; _matP = Fast.Of(_mat); }
            return _mat != null;
        }

        private static RenderTexture Map(int size, string name)
        {
            var fmt = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.RHalf) ? RenderTextureFormat.RHalf : RenderTextureFormat.RFloat;
            var rt = new RenderTexture(size, size, 0, fmt, RenderTextureReadWrite.Linear)
            { name = name, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, useMipMap = false, hideFlags = HideFlags.HideAndDontSave };
            rt.Create(); return rt;
        }

        // Soft edges only look at every third dot (or every fourth, when they are finer), always the same ones: then only those are drawn.
        private static int Between(int full) => Math.Max(3, (int)Math.Round(0.023f / (2f * Range / full)));
        private static int Want() { int full = ShadowMap.Size(Quality); return ShadowMap.SoftOn ? 4 * (int)Math.Round(full / (4f * Between(full))) : full; }

        private static System.Collections.IEnumerator Draw(Vector3 head, float dx, float dy, float dz)
        {
            float clip = _clip; _dirty = false;
            if (!Caster()) yield break;
            int size = Want(), full = ShadowMap.Size(Quality);
            if (Res != size) { foreach (var t in new[] { _rt, _back }) if (t != null) { t.Release(); UnityEngine.Object.Destroy(t); } _rt = _back = null; Shader.SetGlobalVector(OriginId, Vector4.zero); _ready = false; }
            Res = size;
            if (_back == null) _back = Map(Res, "QuestShade_WallShadowMap"); else if (!_back.IsCreated()) _back.Create();
            _cb ??= new CommandBuffer { name = "QuestShade wall shadows" };

            var dir = new Vector3(dx, dy, dz);
            var rot = Quaternion.LookRotation(dir, Abs(dy) > 0.99f ? Vector3.forward : Vector3.up);
            Vector3 right = rot * Vector3.right, up = rot * Vector3.up;
            float texel = 2f * Range / size;
            // Whole texels, so edges stay put when the map moves along with you.
            Vector3 center = right * (Mathf.Round(Vector3.Dot(head, right) / texel) * texel) + up * (Mathf.Round(Vector3.Dot(head, up) / texel) * texel) + dir * Vector3.Dot(head, dir);
            Vector3 origin = center - dir * (Depth * 0.5f);
            Pick(head.x, head.y, head.z, origin, right, up, dx, dy, dz, clip);

            var view = Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) * Matrix4x4.TRS(origin, rot, Vector3.one).inverse;
            var proj = Matrix4x4.Ortho(-Range, Range, -Range, Range, 0.02f, Depth);
            var vp = GL.GetGPUProjectionMatrix(proj, true) * view;
            int at = 0, drawn = 0, frames = 0;
            do
            {
                at = Record(at, vp, center, dx, dy, dz, clip, ref drawn);
                Graphics.ExecuteCommandBuffer(_cb); frames++;
                yield return null;
            } while (at < _draw.Count);

            // All of it is there: the small copy, and from now on this is the one you see.
            int side = size < full ? size / 4 : 128;
            _cb.Clear(); _tile.Record(_cb, _back, side, side, flat: true);
            Graphics.ExecuteCommandBuffer(_cb);
            (_rt, _back) = (_back, _rt);
            _tile.Use();
            Shader.SetGlobalMatrix(MId, Matrix4x4.TRS(new Vector3(0.5f, 0.5f, 0f), Quaternion.identity, new Vector3(0.5f, 0.5f, 1f)) * proj * view);
            Shader.SetGlobalVector(DirId, new Vector4(dx, dy, dz, 1f / Res));
            Shader.SetGlobalVector(ParamsId, new Vector4(2f * Range / full, size < full ? 1f : Between(full), 0f, 0f));
            Shader.SetGlobalTexture(TexId, _rt);
            _origin = center; _atX = head.x; _atY = head.y; _atZ = head.z; _dirX = dx; _dirY = dy; _dirZ = dz; _drawnAt = Time.unscaledTime; _checkAt = _drawnAt + Refresh; _drawnClip = clip;
            if (!_ready) Mod.Log.Msg($"Wall shadows on: {drawn} walls / fixed objects around you, drawn over {frames + 1} frames{(clip < 1e5f ? ", indoors (the ceiling doesn't cast)" : "")}");
            _ready = true;
        }

        // What stands inside the map, the nearest ones if it is too much.
        private static void Pick(float hx, float hy, float hz, Vector3 origin, Vector3 right, Vector3 up, float dx, float dy, float dz, float clip)
        {
            float ox = origin.x, oy = origin.y, oz = origin.z, rx = right.x, ry = right.y, rz = right.z, ux = up.x, uy = up.y, uz = up.z;
            _draw.Clear();
            for (int i = 0; i < _items.Count; i++)
            {
                var it = _items[i];
                if (!it.Casts || it.Y - it.EY > clip) continue;
                float vx = it.X - ox, vy = it.Y - oy, vz = it.Z - oz;
                if (Abs(vx * rx + vy * ry + vz * rz) > Range + Abs(rx) * it.EX + Abs(ry) * it.EY + Abs(rz) * it.EZ) continue;
                if (Abs(vx * ux + vy * uy + vz * uz) > Range + Abs(ux) * it.EX + Abs(uy) * it.EY + Abs(uz) * it.EZ) continue;
                float z = vx * dx + vy * dy + vz * dz, far = Abs(dx) * it.EX + Abs(dy) * it.EY + Abs(dz) * it.EZ;
                if (z + far < 0f || z - far > Depth) continue;
                it.D = Gap(it.X - hx, it.EX) + Gap(it.Y - hy, it.EY) + Gap(it.Z - hz, it.EZ);
                _draw.Add(it);
            }
            if (_draw.Count > MaxDraws) { _draw.Sort(ByDistance); _draw.RemoveRange(MaxDraws, _draw.Count - MaxDraws); }
        }
        private static readonly Comparison<Item> ByDistance = (a, b) => a.D.CompareTo(b.D);

        // One frame's portion, starting at object number i. Returns where the next one starts.
        private static int Record(int i, Matrix4x4 vp, Vector3 center, float dx, float dy, float dz, float clip, ref int drawn)
        {
            bool first = i == 0;
            _cb.Clear(); IntPtr list = Fast.Of(_cb);
            _cb.SetGlobalMatrix(VPId, vp);
            // Counted from your head, like the other map: counted from 30 m up, the floor's distance only had steps of 3 cm, and every floor
            // and wall put lines and speckles on itself.
            Fast.Set(_cb, list, DrawId, center.x, center.y, center.z, clip);
            Fast.Set(_cb, list, DirId, dx, dy, dz, 1f / Res);
            // (What the see-through ones use; the other map sets its own right before it draws.)
            Fast.Set(_cb, list, SMOriginId, center.x, center.y, center.z, 0f); Fast.Set(_cb, list, SMDirId, dx, dy, dz, 0f); _cb.SetGlobalFloat(SMModeId, 0f); _cb.SetGlobalFloat(SMZoomId, 0f);
            _cb.SetRenderTarget(new RenderTargetIdentifier(_back), first ? RenderBufferLoadAction.DontCare : RenderBufferLoadAction.Load, RenderBufferStoreAction.Store, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
            if (first) _cb.ClearRenderTarget(false, true, new Color(1000f, 0f, 0f, 1f));
            int draws = 0; long tris = 0;
            for (; i < _draw.Count; i++)
            {
                var it = _draw[i];
                if (draws > 0 && (draws >= Portion || tris + it.Tris > PortionTris)) break;
                if (Fast.Exists(it.R, it.P)) Check(it);
                it.Sun = it.Rev;
                if (!Fast.Shown(it.R, it.P)) continue;
                for (int s = 0; s < it.Subs; s++)
                    if ((it.Solid & (1u << s)) != 0) { Fast.Draw(_cb, list, it.R, it.P, _mat, _matP, s, 0); draws++; }
                    else if (it.Cut != null && it.Cut[s] != null && it.Y + it.EY < clip) { Fast.Draw(_cb, list, it.R, it.P, it.Cut[s], Fast.Of(it.Cut[s]), s, 0); draws++; }
                tris += it.Tris; drawn++;
            }
            // The map you see meanwhile still belongs to its own direction.
            Fast.Set(_cb, list, DirId, _dirX, _dirY, _dirZ, 1f / Res);
            return i;
        }

        // ---- The flashlight: everything fixed inside its cone, added to the map that already has your hands, props and NPCs in it.
        private const int MaxFlash = 90;
        private static CommandBuffer _flCb; private static readonly List<Item> _flDraw = new List<Item>(); private static int _flOn; private static bool _flFailed;
        private static float _flPickAt; private static Vector3 _flAt, _flDir; private static IntPtr _flOf;

        public static void DrawFlash(RenderTexture rt, Vector3 at, Vector3 fwd, float angle, float range, Matrix4x4 vp, float fine)
        {
            if (_flFailed || _failed || _items.Count == 0 || rt == null || !Caster()) return;
            try
            {
                long t0 = Prof.Now;
                if (_flOn == 0 && _mat.passCount < 2) { _flFailed = true; return; }
                // Which walls: worked out a few times a second with some room around the beam, not every frame.
                float now = Time.unscaledTime, mx = at.x - _flAt.x, my = at.y - _flAt.y, mz = at.z - _flAt.z;
                if (now >= _flPickAt || _flOn == 0 || _flOf != rt.Pointer || mx * mx + my * my + mz * mz > 0.25f || fwd.x * _flDir.x + fwd.y * _flDir.y + fwd.z * _flDir.z < 0.990268f) // 8 degrees
                { _flPickAt = now + 0.5f; _flOf = rt.Pointer; _flAt = at; _flDir = fwd; PickFlash(_flDraw, at, fwd, angle * 0.5f + 12f, range, MaxFlash, false); if (_flOn++ == 0) Mod.Log.Msg($"Flashlight: {_flDraw.Count} walls / fixed objects block the beam"); RecordFlash(rt); }
                if (_flDraw.Count == 0) return;
                Shader.SetGlobalMatrix(VPId, vp);
                Fast.Set(DrawId, at.x, at.y, at.z, fine);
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
            DrawAll(_flCb, _flDraw);
        }

        private static void DrawAll(CommandBuffer cb, List<Item> what)
        {
            IntPtr list = Fast.Of(cb);
            foreach (var it in what)
            {
                if (!Fast.Shown(it.R, it.P)) continue;
                for (int s = 0; s < it.Subs; s++) if ((it.Solid & (1u << s)) != 0) Fast.Draw(cb, list, it.R, it.P, _mat, _matP, s, 1);
            }
        }

        // Once per lamp, into a picture of its own: how far its light gets before it hits a wall.
        private static CommandBuffer _lpCb; private static readonly List<Item> _lpDraw = new List<Item>();
        public static void DrawLamp(RenderTexture rt, Vector3 at, Vector3 fwd, float angle, float range, Matrix4x4 vp)
        {
            _lpCb ??= new CommandBuffer { name = "QuestShade lamp walls" };
            _lpCb.Clear();
            _lpCb.SetRenderTarget(new RenderTargetIdentifier(rt));
            _lpCb.ClearRenderTarget(false, true, new Color(1000f, 0f, 0f, 1f));
            if (!_failed && Caster() && _mat.passCount >= 2)
            {
                PickFlash(_lpDraw, at, fwd, angle * 0.5f + 5f, range, 140, true);
                foreach (var it in _lpDraw) { if (Fast.Exists(it.R, it.P)) Check(it); it.Lamp = it.Rev; }
                DrawAll(_lpCb, _lpDraw);
            }
            Shader.SetGlobalMatrix(VPId, vp);
            Fast.Set(DrawId, at.x, at.y, at.z, 1f);
            Graphics.ExecuteCommandBuffer(_lpCb);
        }
        // Did a door near the lamp open or close since its walls were drawn?
        public static bool LampWallsMoved() { for (int i = 0; i < _lpDraw.Count; i++) if (_lpDraw[i].Rev != _lpDraw[i].Lamp) return true; return false; }

        // What is near enough for a flashlight or a lamp at all: a big level has thousands that aren't.
        private static readonly List<Item> _close = new List<Item>(); private static float _closeX, _closeY, _closeZ; private static int _closeVer = -1;
        private const float CloseBy = 32f;

        private static void PickFlash(List<Item> to, Vector3 at, Vector3 fwd, float half, float range, int max, bool lamp)
        {
            float ax = at.x, ay = at.y, az = at.z, fx = fwd.x, fy = fwd.y, fz = fwd.z, mx = ax - _closeX, my = ay - _closeY, mz = az - _closeZ;
            if (_closeVer != _itemsVer || mx * mx + my * my + mz * mz > 16f)
            {
                _closeVer = _itemsVer; _closeX = ax; _closeY = ay; _closeZ = az; _close.Clear();
                for (int i = 0; i < _items.Count; i++) { var it = _items[i]; if (Gap(it.X - ax, it.EX) + Gap(it.Y - ay, it.EY) + Gap(it.Z - az, it.EZ) < CloseBy * CloseBy) _close.Add(it); }
            }
            to.Clear();
            float cos = (float)Math.Cos(half * Mathf.Deg2Rad), sin = (float)Math.Sin(half * Mathf.Deg2Rad);
            for (int i = 0; i < _close.Count; i++)
            {
                var it = _close[i]; float ex = it.EX, ey = it.EY, ez = it.EZ, vx = it.X - ax, vy = it.Y - ay, vz = it.Z - az;
                it.D = Gap(vx, ex) + Gap(vy, ey) + Gap(vz, ez);
                if (it.D > range * range) continue;
                // The lamp's own shade and holder, or the post it hangs on.
                if (lamp && it.D <= 0.0025f && ex < 0.8f && ey < 0.8f && ez < 0.8f) continue;
                if (lamp && it.D <= 0f && (ex < 0.8f || ey < 0.8f || ez < 0.8f)) continue;
                float r = (float)Math.Sqrt(ex * ex + ey * ey + ez * ez), along = vx * fx + vy * fy + vz * fz, d2 = vx * vx + vy * vy + vz * vz;
                if (along < -r || along > range + r) continue;
                // Ball against cone.
                float side = (float)Math.Sqrt(Math.Max(0f, d2 - along * along));
                if (d2 > r * r && side * cos - along * sin > r) continue;
                to.Add(it);
            }
            if (to.Count > max) { to.Sort(ByDistance); to.RemoveRange(max, to.Count - max); }
        }
    }
}
