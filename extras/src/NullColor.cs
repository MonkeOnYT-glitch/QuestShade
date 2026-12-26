using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace QuestShadeExtras
{
    // Nullbodies in any colour. Everything orange about them sits in four pictures on one material (skin, wires, edge ramp, wounds),
    // so those are repainted and the game keeps drawing the body itself: same detail, both eyes, every camera.
    internal static class NullColor
    {
        private static readonly int[] Ids = { Shader.PropertyToID("_BaseMap"), Shader.PropertyToID("_WireColor"), Shader.PropertyToID("g_tBRDFMap"), Shader.PropertyToID("_HitRamp") };
        private static readonly int ModeId = Shader.PropertyToID("_QS_BloodMode"), TileId = Shader.PropertyToID("_QS_BloodTile"), TintId = Shader.PropertyToID("_QS_PaintTint");

        private sealed class Painted { public Texture Src; public RenderTexture Rt; }
        private static readonly Dictionary<IntPtr, Painted> _bySrc = new Dictionary<IntPtr, Painted>(), _byOurs = new Dictionary<IntPtr, Painted>();
        private static readonly Dictionary<IntPtr, Material> _mats = new Dictionary<IntPtr, Material>();
        private static Material _paint; private static Color _color; private static bool _broken, _logged;

        public static void Apply(Renderer r, Color color)
        {
            if (_broken || r == null || ShaderPack.BloodPaint == null) return;
            try
            {
                _color = color;
                foreach (var m in r.sharedMaterials)
                {
                    if (m == null || _mats.ContainsKey(m.Pointer)) continue;
                    if (!m.HasProperty(Ids[1])) continue; // only the Nullbody's material has wires
                    int n = 0;
                    foreach (var id in Ids)
                    {
                        if (!m.HasProperty(id)) continue;
                        var t = m.GetTexture(id); if (t == null) continue;
                        if (_byOurs.ContainsKey(t.Pointer)) { n++; continue; } // a copy of a material that's already painted
                        if (!_bySrc.TryGetValue(t.Pointer, out var p)) p = Make(t);
                        m.SetTexture(id, p.Rt); n++;
                    }
                    _mats[m.Pointer] = m;
                    if (!_logged) { _logged = true; Mod.Log.Msg($"Nullbody colour: {n} picture(s) repainted on '{m.name}'"); }
                }
            }
            catch (Exception e) { _broken = true; Mod.Log.Warning("Nullbody colour: " + e.Message); Restore(); }
        }

        public static void Recolor(Color color)
        {
            _color = color;
            foreach (var p in _bySrc.Values) if (p.Src != null && p.Rt != null) Draw(p);
        }

        // After a level change: forget what the game unloaded.
        public static void Sweep()
        {
            var dead = new List<IntPtr>();
            foreach (var kv in _mats) if (kv.Value == null) dead.Add(kv.Key);
            foreach (var k in dead) _mats.Remove(k);
            dead.Clear();
            foreach (var kv in _bySrc) if (kv.Value.Src == null) dead.Add(kv.Key);
            foreach (var k in dead) { var p = _bySrc[k]; _bySrc.Remove(k); if (p.Rt != null) { _byOurs.Remove(p.Rt.Pointer); Free(p.Rt); } }
        }

        public static void Restore()
        {
            foreach (var m in _mats.Values)
            {
                try
                {
                    if (m == null) continue;
                    foreach (var id in Ids) { if (!m.HasProperty(id)) continue; var t = m.GetTexture(id); if (t != null && _byOurs.TryGetValue(t.Pointer, out var p)) m.SetTexture(id, p.Src); }
                }
                catch { }
            }
            foreach (var p in _bySrc.Values) Free(p.Rt);
            _mats.Clear(); _bySrc.Clear(); _byOurs.Clear();
        }

        private static Painted Make(Texture src)
        {
            int w = Mathf.Clamp(src.width, 16, 1024), h = Mathf.Clamp(src.height, 1, 1024);
            var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            { name = "QuestShade_Null", useMipMap = true, autoGenerateMips = true, wrapMode = src.wrapMode, filterMode = FilterMode.Trilinear, anisoLevel = src.anisoLevel, hideFlags = HideFlags.HideAndDontSave };
            rt.Create();
            var p = new Painted { Src = src, Rt = rt };
            Draw(p);
            _bySrc[src.Pointer] = p; _byOurs[rt.Pointer] = p;
            return p;
        }

        private static void Draw(Painted p)
        {
            if (_paint == null) _paint = new Material(ShaderPack.BloodPaint) { name = "QuestShade_NullPaint", hideFlags = HideFlags.HideAndDontSave };
            _paint.SetFloat(ModeId, 3f); _paint.SetFloat(TileId, 1f); _paint.SetVector(TintId, new Vector4(_color.r, _color.g, _color.b, 1f));
            var was = RenderTexture.active;
            Graphics.Blit(p.Src, p.Rt, _paint);
            RenderTexture.active = was;
        }

        private static void Free(RenderTexture rt) { if (rt != null) { rt.Release(); UnityEngine.Object.Destroy(rt); } }
    }
}
