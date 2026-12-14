using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace QuestShade
{
    // Maps without a sun of their own: works out where the light comes from, so shadows fall the way the map looks.
    // In this order: a sun the map maker switched off, the light painted into the map, the sky, its big lamps. Each has to be clear about
    // one side, or it isn't used; then shadows keep their default slant. Worked out once per level (and again when a part streams in),
    // never from where you stand, so a shadow doesn't turn while you walk.
    internal static class SunGuess
    {
        public static bool Found { get; private set; }
        public static Vector3 Dir { get; private set; } = Vector3.down; // the way the light travels
        public static string From { get; private set; } = "";
        private static int _rank = 99;

        public static void Reset() { Found = false; From = ""; _rank = 99; }

        public static void Look()
        {
            int rank = 99; Vector3 to = Vector3.zero; string from = "";
            var lights = UnityEngine.Object.FindObjectsOfType<Light>(true);
            float top = 0.05f;
            foreach (var l in lights)
            {
                if (l == null || l.type != LightType.Directional || l.intensity <= top) continue;
                var d = -l.transform.forward; if (d.y < 0.03f) continue;
                top = l.intensity; to = d; rank = 0; from = "the map's own sun, which is " + (l.isActiveAndEnabled ? "very low" : "switched off");
            }
            if (rank > 1 && Painted(out var p)) { to = p; rank = 1; from = "the light painted into the map"; }
            if (rank > 2)
            {
                var v = L1(RenderSettings.ambientProbe, out float k); float m = v.magnitude;
                if (k > 0.18f && m > 1e-4f && v.y / m > 0.15f && Flat(v) > 0.35f) { to = v; rank = 2; from = "the sky"; }
            }
            if (rank > 3 && Big(lights, out var b)) { to = b; rank = 3; from = "the map's biggest lamps"; }
            if (rank > _rank || rank == 99) return; // what is known already is better
            _rank = rank; From = from; Found = true;
            // Light from the sky all around pulls a guess upwards, so only which side it comes from is taken as it is.
            float az = (float)Math.Atan2(to.x, to.z), el = (float)Math.Asin(Mathf.Clamp(to.y / to.magnitude, -1f, 1f)) * Mathf.Rad2Deg;
            el = Mathf.Clamp(el, 30f, 62f) * Mathf.Deg2Rad;
            float c = (float)Math.Cos(el);
            Dir = new Vector3(-(float)Math.Sin(az) * c, -(float)Math.Sin(el), -(float)Math.Cos(az) * c);
        }

        private static float Flat(Vector3 v) { float m = v.magnitude; return m < 1e-5f ? 0f : (float)Math.Sqrt(v.x * v.x + v.z * v.z) / m; }

        // Every light probe knows how much of its light comes from which side. The brightest tenth are the ones the sun reaches.
        private static bool Painted(out Vector3 dir)
        {
            dir = Vector3.zero;
            var lp = LightmapSettings.lightProbes; if (lp == null) return false;
            var all = lp.bakedProbes; int n = all != null ? all.Length : 0; if (n < 20) return false;
            int step = Math.Max(1, n / 600); var vs = new List<(Vector3 v, float m)>();
            for (int i = 0; i < n; i += step) { var v = L1(all[i], out _); float m = v.magnitude; if (m > 1e-4f && !float.IsNaN(m)) vs.Add((v, m)); }
            if (vs.Count < 10) return false;
            vs.Sort((a, b) => b.m.CompareTo(a.m));
            float sx = 0, sy = 0, sz = 0, sum = 0; int take = Math.Max(5, vs.Count / 10);
            // Counted by how many agree, not how bright: one probe next to a lamp would beat all the others.
            for (int i = 0; i < take; i++) { var (v, m) = vs[i]; sx += v.x / m; sy += v.y / m; sz += v.z / m; sum += 1f; }
            dir = new Vector3(sx, sy, sz); float len = dir.magnitude;
            return len / sum > 0.75f && dir.y / len > 0.2f && Flat(dir) > 0.2f;
        }

        // Some maps fake the sun with a few huge lamps.
        private static bool Big(IEnumerable<Light> lights, out Vector3 dir)
        {
            dir = Vector3.zero; float sum = 0f;
            foreach (var l in lights)
            {
                if (l == null || !l.isActiveAndEnabled || l.type != LightType.Spot || l.range < 60f || l.intensity < 1f) continue;
                var d = -l.transform.forward; if (d.y < 0.2f) continue;
                float w = l.intensity * l.range; dir += d * w; sum += w;
            }
            return sum > 0f && dir.magnitude / sum > 0.8f && Flat(dir) > 0.2f;
        }

        private static float W(float r, float g, float b) => r * 0.3f + g * 0.6f + b * 0.1f;
#if UNITY_EDITOR
        private static Vector3 L1(SphericalHarmonicsL2 s, out float k)
        {
            var v = new Vector3(W(s[0, 3], s[1, 3], s[2, 3]), W(s[0, 1], s[1, 1], s[2, 1]), W(s[0, 2], s[1, 2], s[2, 2]));
            k = v.magnitude / Mathf.Max(1e-4f, W(s[0, 0], s[1, 0], s[2, 0])); return v;
        }
#else
        private static Vector3 L1(SphericalHarmonicsL2 s, out float k)
        {
            var v = new Vector3(W(s.shr3, s.shg3, s.shb3), W(s.shr1, s.shg1, s.shb1), W(s.shr2, s.shg2, s.shb2));
            k = v.magnitude / Mathf.Max(1e-4f, W(s.shr0, s.shg0, s.shb0)); return v;
        }
#endif
    }
}
