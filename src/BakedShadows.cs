using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace QuestShade
{
    // BONELAB's levels, and modded ones, have most of their shadows painted into light textures. Those can't move, and QuestShade's own
    // shadows fall on top of them. This makes lighter copies of the textures once, when a level (or a part of it) loads: the dark parts
    // come up, the lit parts stay the same. Nothing happens per frame. The game's own textures are put back when it is switched off.
    internal static class BakedShadows
    {
        private static readonly Dictionary<int, (Texture2D ours, Texture2D orig)> _made = new Dictionary<int, (Texture2D, Texture2D)>(); // the game's texture -> ours
        private static readonly HashSet<int> _ours = new HashSet<int>(), _bad = new HashSet<int>();
        private static Material _mat; private static RenderTexture _sum, _mean;
        private static float _at = -1f, _k = -1f; private static int _scenes = -1; private static bool _failed, _checked, _dirty; private static float _safeAt;
        private static readonly int KId = Shader.PropertyToID("_QS_LmK"), MeanId = Shader.PropertyToID("_QS_LmMean");
        private static string Guard => System.IO.Path.Combine(Config.Root, "baked-shadows.txt");

        public static void OnLevel() { _scenes = -1; _at = Time.unscaledTime + 2f; _bad.Clear(); }

        public static void Tick(Config cfg)
        {
            if (_failed || ShaderPack.Lightmap == null) return;
            float now = Time.unscaledTime, k = cfg.Enabled ? Mathf.Clamp01(cfg.LightenBaked) : 0f;
            if (_safeAt > 0f && now > _safeAt) { _safeAt = 0f; try { System.IO.File.Delete(Guard); } catch { } }
            if (k != _k) { if (_k >= 0f) _at = now + 0.4f; _k = k; _dirty = true; }
            // Levels that load in pieces bring new light textures with every piece.
            int scenes = SceneManager.sceneCount;
            if (scenes != _scenes) { _scenes = scenes; _at = now + 1f; }
            if (_at < 0f || now < _at) return;
            _at = -1f;
            try { if (Run(k)) _at = now + 0.05f; }
            catch (Exception e) { _failed = true; Mod.Log.Warning("Baked shadows: turned off after an error (not a crash): " + e); }
        }

        // One texture at a time; true = there is more to do.
        private static bool Run(float k)
        {
            var maps = LightmapSettings.lightmaps;
            if (maps == null || maps.Length == 0) return false;
            if (_dirty) { _dirty = false; Restore(maps); if (k <= 0.01f) return false; maps = LightmapSettings.lightmaps; }
            if (k <= 0.01f) return false;
            if (!_checked)
            {
                _checked = true;
                try { if (System.IO.File.Exists(Guard) && System.IO.File.ReadAllText(Guard) == Mod.BuildVersion) { _failed = true; Mod.Log.Warning("Baked shadows: the game closed while they were being lightened last time, so this stays off in this version. Delete baked-shadows.txt to try again."); return false; } } catch { }
                try { System.IO.File.WriteAllText(Guard, Mod.BuildVersion); } catch { }
                _safeAt = Time.unscaledTime + 8f;
            }
            bool changed = false, more = false; int made = 0; var used = new HashSet<int>();
            for (int i = 0; i < maps.Length * 2; i++)
            {
                bool mask = (i & 1) != 0;
                var d = maps[i / 2]; var t = d == null ? null : mask ? d.shadowMask : d.lightmapColor;
                if (t == null) continue;
                int id = t.GetInstanceID();
                if (_ours.Contains(id)) { used.Add(id); continue; }
                if (_bad.Contains(id)) continue;
                if (!_made.TryGetValue(id, out var m) || m.ours == null)
                {
                    if (made++ > 0) { more = true; continue; }
                    var o = Lighten(t, k, maps.Length, mask);
                    if (o == null) { _bad.Add(id); continue; }
                    _made[id] = m = (o, t); _ours.Add(o.GetInstanceID());
                }
                used.Add(m.ours.GetInstanceID());
                if (mask) d.shadowMask = m.ours; else d.lightmapColor = m.ours;
                maps[i / 2] = d; changed = true;
            }
            if (changed) LightmapSettings.lightmaps = maps;
            if (!more)
            {
                // Parts of the level that are gone.
                List<int> gone = null;
                foreach (var kv in _made) if (kv.Value.ours == null || !used.Contains(kv.Value.ours.GetInstanceID())) (gone ??= new List<int>()).Add(kv.Key);
                if (gone != null) foreach (var g in gone) { var o = _made[g].ours; _made.Remove(g); if (o != null) { _ours.Remove(o.GetInstanceID()); UnityEngine.Object.Destroy(o); } }
            }
            return more;
        }

        private static void Restore(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<LightmapData> maps)
        {
            bool changed = false;
            for (int i = 0; i < maps.Length; i++)
            {
                var d = maps[i]; if (d == null) continue;
                Texture2D t = d.lightmapColor, s = d.shadowMask;
                foreach (var m in _made.Values)
                {
                    if (m.ours == null || m.orig == null) continue;
                    if (t != null && m.ours.Pointer == t.Pointer) { d.lightmapColor = m.orig; maps[i] = d; changed = true; }
                    if (s != null && m.ours.Pointer == s.Pointer) { d.shadowMask = m.orig; maps[i] = d; changed = true; }
                }
            }
            if (changed) LightmapSettings.lightmaps = maps;
            foreach (var m in _made.Values) if (m.ours != null) UnityEngine.Object.Destroy(m.ours);
            _made.Clear(); _ours.Clear();
        }

        private static Texture2D Lighten(Texture2D t, float k, int count, bool mask)
        {
            // Half size is plenty for light, and keeps it as small as the game's own squeezed texture.
            int div = t.width > 512 ? count > 4 && t.width > 1024 ? 4 : 2 : 1;
            int w = Mathf.Max(4, t.width / div), h = Mathf.Max(4, t.height / div);
            string fmt = t.graphicsFormat.ToString();
            bool hdr = fmt.Contains("Float");
            if (!hdr && !mask) { Mod.Log.Msg($"Baked shadows: '{t.name}' keeps its light in a way this can't read ({fmt}), left alone"); return null; }
            if (_mat == null) _mat = new Material(ShaderPack.Lightmap) { name = "QuestShade_Lightmap", hideFlags = HideFlags.HideAndDontSave };
            if (_sum == null) _sum = Small(16); if (_mean == null) _mean = Small(1);
            var was = RenderTexture.active;
            _mat.SetFloat(KId, k);
            if (!mask) { Graphics.Blit(t, _sum, _mat, 0); Graphics.Blit(_sum, _mean, _mat, 1); _mat.SetTexture(MeanId, _mean); }
            var rt = new RenderTexture(w, h, 0, mask ? RenderTextureFormat.ARGB32 : RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            { useMipMap = true, autoGenerateMips = false, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            rt.Create();
            Graphics.Blit(t, rt, _mat, mask ? 3 : 2);
            rt.GenerateMips();
            RenderTexture.active = was;
            var o = new Texture2D(w, h, mask ? TextureFormat.RGBA32 : TextureFormat.RGBAHalf, true, true)
            { name = "QuestShade_Lightmap", filterMode = FilterMode.Bilinear, wrapMode = t.wrapMode, anisoLevel = t.anisoLevel, hideFlags = HideFlags.HideAndDontSave };
            o.Apply(false, true);
            Graphics.CopyTexture(rt, o);
            rt.Release(); UnityEngine.Object.Destroy(rt);
            Mod.Log.Msg($"Baked shadows: lightened '{t.name}' ({t.width}x{t.height} {fmt} -> {w}x{h})");
            return o;
        }

        private static RenderTexture Small(int n)
        {
            var r = new RenderTexture(n, n, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear) { filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave };
            r.Create(); return r;
        }
    }
}
