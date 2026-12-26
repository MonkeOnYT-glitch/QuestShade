using System;
using System.Collections.Generic;
using UnityEngine;

namespace QuestShade
{
    // The lamp that lights you the most: things near it cast shadows away from it and it throws a pool of light in its own colour.
    // One lamp at a time, and it takes the place of the sun's shadow map (the sun doesn't shine through a ceiling anyway), so it costs
    // about the same as without it. It uses the flashlight's part of the shader.
    internal static class Lamps
    {
        private sealed class Lamp
        {
            public Light L; public Transform T, Root; public bool Moves;
            public float X, Y, Z, DX, DY, DZ, Power, Range, Cos, E; public int Kind; // 0 spot, 1 point, 2 panel
        }
        private static readonly List<Lamp> _all = new List<Lamp>(), _near = new List<Lamp>();
        private static readonly HashSet<int> _known = new HashSet<int>();
        private static float _findAt = -1f, _pickAt, _roofAt, _full = 1f; private static int _scenes = -1, _logs;
        private static bool _roof, _failed, _headLogged;
        private static Lamp _cur; private static Vector3 _drawnAt; private static float _staticAt;

        private const float FixedGain = 0.8f, LooseGain = 2.5f;
        public static float K { get; private set; }           // how far the lamp has taken over, 0..1
        public static bool On => _cur != null && K > 0.01f;
        public static Vector3 Pos, Aim; public static float Fov, Range, Share, Gain; public static Color Tint;
        public static bool WallsOld;                          // the walls around this lamp have to be drawn again
        public static Transform Skip => _cur != null ? _cur.Root : null; // a lamp doesn't stand in its own light

        public static void OnLevel() { _all.Clear(); _near.Clear(); _known.Clear(); _cur = null; K = 0f; _scenes = -1; _findAt = Time.unscaledTime + 3f; }

        // A lamp that was spawned or can be picked up: told to us by the search for nearby objects.
        public static void AddProp(Transform root)
        {
            try { foreach (var l in root.GetComponentsInChildren<Light>(false)) Add(l, root); } catch { }
        }

        private static void Add(Light l, Transform prop)
        {
            if (l == null || !_known.Add(l.GetInstanceID())) return;
            var type = l.type; int kind = type == LightType.Spot ? 0 : type == LightType.Point ? 1 : type == LightType.Rectangle || type == LightType.Disc ? 2 : -1;
            if (kind < 0) return;
            if (prop == null) { var rb = l.GetComponentInParent<Rigidbody>(); if (rb != null) prop = rb.transform; }
            var c = l.color; float power = l.intensity * (c.r * 0.3f + c.g * 0.6f + c.b * 0.1f);
            if (kind == 2) power *= 2f;
            if (power < 0.05f) { _known.Remove(l.GetInstanceID()); return; }
            var o = new Lamp { L = l, T = l.transform, Root = prop, Kind = kind, Power = power, Moves = prop != null || l.bakingOutput.lightmapBakeType != LightmapBakeType.Baked };
            o.Range = Mathf.Clamp(kind == 2 ? 12f : l.range, 3f, 20f);
            o.Cos = kind == 0 ? Mathf.Cos(Mathf.Min(l.spotAngle, 160f) * 0.5f * Mathf.Deg2Rad) : kind == 1 ? -2f : 0.1f;
            Place(o); _all.Add(o);
        }

        private static void Place(Lamp o) { var p = o.T.position; var f = o.T.forward; o.X = p.x; o.Y = p.y; o.Z = p.z; o.DX = f.x; o.DY = f.y; o.DZ = f.z; }

        // sun: how bright the level's real sun is (0 = none).
        public static void Tick(Config cfg, Vector3 head, float sun, bool flashlight)
        {
            if (_failed) return;
            try { Run(cfg, head, sun, flashlight); }
            catch (Exception e) { _failed = true; _cur = null; K = 0f; Mod.Log.Warning("Lamps: turned off after an error (not a crash): " + e); }
        }

        private static void Run(Config cfg, Vector3 head, float sun, bool flashlight)
        {
            float now = Time.unscaledTime, dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            if (!cfg.LampLight) { _cur = null; K = 0f; return; }
            int scenes = UnityEngine.SceneManagement.SceneManager.sceneCount;
            if (scenes != _scenes) { if (_scenes >= 0) _findAt = now + 2f; _scenes = scenes; }
            if (_findAt >= 0f && now >= _findAt)
            {
                _findAt = -1f;
                foreach (var l in UnityEngine.Object.FindObjectsOfType<Light>()) Add(l, null);
                if (_logs++ < 3) Mod.Log.Msg($"Lamps: {_all.Count} in this level");
            }
            if (now >= _roofAt)
            {
                // Under a roof, or in a level without a real sun: lamps count.
                _roofAt = now + 0.5f; _roof = sun < 0.3f;
                if (!_roof) _roof = Physics.Raycast(head + Vector3.up * 0.3f, Vector3.up, 40f, Mask(), QueryTriggerInteraction.Ignore);
            }
            Lamp want = _cur;
            if (now >= _pickAt) { _pickAt = now + 0.4f; want = flashlight || !_roof ? null : Pick(head); if (want == null && _cur != null) _gone = true; else _gone = false; _next = want; }
            bool leave = _gone || flashlight || (_next != null && _next != _cur) || (_cur != null && _cur.L == null);
            // One fades out before the next fades in, so a shadow never jumps.
            K = Mathf.MoveTowards(K, _cur != null && !leave ? 1f : 0f, dt * 4f);
            if (leave && K <= 0f) { _cur = null; if (_next != null && !flashlight && _next.L != null) Start(_next, head); }
            else if (_cur == null && _next != null && _next.L != null && !flashlight) Start(_next, head);
            if (_cur == null) return;

            if (_cur.Moves)
            {
                Place(_cur);
                float i = _cur.L.isActiveAndEnabled ? _cur.L.intensity : 0f; // it can flicker, be switched off or be shot
                _full = Mathf.Max(_full, i); Gain = (_baked ? FixedGain : LooseGain) * Mathf.Clamp01(i / Mathf.Max(_full, 0.01f));
                Pos = new Vector3(_cur.X, _cur.Y, _cur.Z);
                if (_cur.Kind != 1) Aim = new Vector3(_cur.DX, _cur.DY, _cur.DZ);
                if ((Pos - _drawnAt).sqrMagnitude > 0.01f && now > _staticAt + 0.3f) WallsOld = true;
            }
            if (_cur.Kind == 1 && Vector3.Angle(Aim, head - Vector3.up * 0.5f - Pos) > 50f && now > _staticAt + 1f) { Aim = AimAt(head); WallsOld = true; }
            if (now > _staticAt + 10f) { if (WallShadows.LampWallsMoved()) WallsOld = true; else _staticAt = now; } // doors
            if (WallsOld) { _staticAt = now; _drawnAt = Pos; }
        }
        private static Lamp _next; private static bool _gone, _baked;

        private static int Mask() { int pl = 0; try { pl = Shadows.PlayerLayers != null ? Shadows.PlayerLayers() & ~1 : 0; } catch { } return ~(1 << 2) & ~pl; }

        private static Vector3 AimAt(Vector3 head)
        {
            var to = head - Vector3.up * 0.5f - Pos; float m = to.magnitude;
            // A point lamp shines everywhere but the map sees 140 degrees: mostly down, leaning towards you.
            return m < 0.05f ? Vector3.down : (to / m + Vector3.down * 0.6f).normalized;
        }

        private static void Start(Lamp o, Vector3 head)
        {
            _cur = o; Place(o); _full = Mathf.Max(0.01f, o.L.intensity);
            Pos = new Vector3(o.X, o.Y, o.Z);
            Aim = o.Kind == 1 ? AimAt(head) : new Vector3(o.DX, o.DY, o.DZ);
            Fov = o.Kind == 0 ? Mathf.Clamp(o.L.spotAngle, 20f, 136f) : 136f;
            Range = o.Range;
            _baked = o.Root == null && o.L.bakingOutput.lightmapBakeType != LightmapBakeType.Realtime;
            // Most of a fixed lamp's light is painted into the level already; one you can carry lights nothing on Quest without this.
            Gain = _baked ? FixedGain : LooseGain;
            var c = o.L.color; float top = Mathf.Max(c.r, Mathf.Max(c.g, Mathf.Max(c.b, 0.01f)));
            Tint = Color.Lerp(new Color(c.r / top, c.g / top, c.b / top), Color.white, 0.25f);
            WallsOld = true;
            if (!_headLogged) { _headLogged = true; Mod.Log.Msg($"Lamps: '{o.L.name}' ({o.L.type}, {(_baked ? "fixed" : "can move")}) lights you now"); }
        }

        // Plain numbers: a level can have hundreds of lamps.
        private static Lamp Pick(Vector3 head)
        {
            float tx = head.x, ty = head.y - 0.4f, tz = head.z, sum = 0f; _near.Clear();
            for (int i = _all.Count - 1; i >= 0; i--)
            {
                var o = _all[i];
                float x = tx - o.X, y = ty - o.Y, z = tz - o.Z, d2 = x * x + y * y + z * z;
                if (d2 > 400f) continue;
                if (o.L == null) { _all.RemoveAt(i); continue; }
                if (o.Moves) { if (!o.L.isActiveAndEnabled || o.L.intensity < 0.05f) continue; Place(o); }
                if (d2 > o.Range * o.Range || d2 < 0.09f) continue;
                float d = (float)Math.Sqrt(d2), along = (x * o.DX + y * o.DY + z * o.DZ) / d;
                if (along < o.Cos) continue;
                o.E = o.Power / Math.Max(d2, 0.5f) * (o.Kind == 2 ? along : 1f);
                sum += o.E; _near.Add(o);
            }
            // The one you have stays until another is clearly stronger.
            _near.Sort((a, b) => (b.E * (b == _cur ? 1.5f : 1f)).CompareTo(a.E * (a == _cur ? 1.5f : 1f)));
            int mask = Mask();
            for (int i = 0; i < _near.Count && i < 4; i++)
            {
                var o = _near[i];
                if (o.E < 0.03f) break;
                var p = new Vector3(o.X, o.Y, o.Z); var to = new Vector3(tx - o.X, ty - o.Y, tz - o.Z); float d = to.magnitude; to /= d;
                // Walls in between? (Not the lamp's own housing, and not loose things.)
                if (d > 0.7f && Physics.Raycast(p + to * 0.35f, to, out var hit, d - 0.6f, mask, QueryTriggerInteraction.Ignore) && hit.collider != null && hit.collider.attachedRigidbody == null) continue;
                // In a room with many lamps the others light most of this one's shadow up again.
                Share = Mathf.Clamp(o.E / Math.Max(sum, 1e-4f) * 1.5f, 0.45f, 1f);
                return o;
            }
            return null;
        }
    }
}
