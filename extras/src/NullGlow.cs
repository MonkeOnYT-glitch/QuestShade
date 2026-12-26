using System;
using System.Collections.Generic;
using Il2CppSLZ.Marrow.Pool;
using UnityEngine;
using UnityEngine.Rendering;

namespace QuestShadeExtras
{
    // Glowing Nullbodies: every Nullbody NPC gets a glowing rim, drawn on a copy of its skinned mesh that shares its bones
    // (so it animates with it). Two copies each: one for the headset (stereo) and one for the in-game camera (mono),
    // on layers only that view draws, like the flashlight beams.
    internal static class NullGlow
    {
        private const int MaxNpcs = 6;

        private sealed class Glow { public Transform Npc; public bool Sparks; public readonly List<(SkinnedMeshRenderer src, SkinnedMeshRenderer head, SkinnedMeshRenderer lens)> Copies = new List<(SkinnedMeshRenderer, SkinnedMeshRenderer, SkinnedMeshRenderer)>(); }
        private static readonly Dictionary<IntPtr, Glow> _glows = new Dictionary<IntPtr, Glow>();
        private static Material _matHead, _matLens;
        private static float _nextScan, _nextFull; private static readonly HashSet<IntPtr> _bodies = new HashSet<IntPtr>(); // meshes and roots looked at already
        private static readonly HashSet<IntPtr> _not = new HashSet<IntPtr>(); // NPCs that turned out not to be nullbodies
        private static bool _on, _logged, _namesLogged, _stereo;
        private static Color _color;

        public static void OnLevel() { _bodies.Clear(); _glows.Clear(); _not.Clear(); _nextFull = 0f; NullColor.Sweep(); NullZap.Sweep(); _nextScan = Time.unscaledTime + 4f; }

        public static void Tick(Config cfg, Vector3 player, bool on)
        {
            bool want = on && cfg.NullbodyGlow && ShaderPack.Load() && ShaderPack.Glow != null;
            if (!want) { if (_on) { Clear(); NullColor.Restore(); NullZap.Restore(); _on = false; } return; }
            _on = true;
            if (!Ensure(cfg)) return;
            float now = Time.unscaledTime;
            int hl = Link.HeadsetLayer, ll = Link.LensLayer;
            // Keep the camera copies on whatever layer the camera currently draws alone (it changes when the camera opens / closes).
            // One of them a frame: asking every mesh of six NPCs every frame took up to 1 ms.
            int turn = 0, at = _glows.Count > 0 ? Time.frameCount % Math.Max(3, _glows.Count) : 0;
            foreach (var g in _glows.Values)
                if (turn++ == at) foreach (var (s, h, l) in g.Copies)
                {
                    try
                    {
                        // The body has four detail levels and the game shows one at a time: only that one glows.
                        bool seen = s != null && s.enabled && s.isVisible;
                        if (h != null && h.enabled != seen) h.enabled = seen;
                        if (h != null && hl >= 0 && h.gameObject.layer != hl) h.gameObject.layer = hl;
                        if (l != null) { bool show = ll >= 0 && seen; if (show && l.gameObject.layer != ll) l.gameObject.layer = ll; if (l.enabled != show) l.enabled = show; }
                    }
                    catch { }
                }
            if (now < _nextScan) return;
            _nextScan = now + 3f;
            Scan(cfg, player, hl, ll);
        }

        private static bool Ensure(Config cfg)
        {
            if (_matHead == null) { _matHead = new Material(ShaderPack.Glow) { hideFlags = HideFlags.HideAndDontSave }; _stereo = ShaderPack.HeadsetActive; ShaderPack.SetStereo(_matHead, _stereo); _color = default; }
            if (_matLens == null) { _matLens = new Material(ShaderPack.Glow) { hideFlags = HideFlags.HideAndDontSave }; ShaderPack.SetStereo(_matLens, false); _color = default; }
            // The headset can come on after this was made: without this, the right eye got the left eye's picture.
            bool stereo = ShaderPack.HeadsetActive;
            if (stereo != _stereo) { _stereo = stereo; ShaderPack.SetStereo(_matHead, stereo); }
            if (_color != cfg.NullbodyColor) { _color = cfg.NullbodyColor; NullColor.Recolor(_color); NullZap.Recolor(_color); _matHead.SetColor("_Color", _color); _matLens.SetColor("_Color", _color); }
            return true;
        }

        private static bool Named(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            s = s.ToLowerInvariant();
            return s.Contains("nullbody") || s.Contains("null body") || s.Contains("null_body") || s.Contains("null-body");
        }

        // BONELAB barcodes are mostly ID strings, not names, so check everything that can carry the name: the object,
        // the crate's barcode and title, and the body's mesh names.
        private static bool IsNullbody(Transform root, Poolee p)
        {
            try
            {
                if (Named(root.name)) return true;
                if (p != null)
                {
                    if (Named(p.gameObject.name)) return true;
                    try { var crate = p.SpawnableCrate; if (crate != null && (Named(crate.Barcode.ID) || Named(crate.Title))) return true; } catch { }
                }
                foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                    if (smr != null && smr.sharedMesh != null && (Named(smr.sharedMesh.name) || Named(smr.gameObject.name))) return true;
            }
            catch { }
            return false;
        }

        private static void Scan(Config cfg, Vector3 player, int hl, int ll)
        {
            try
            {
                // Forget NPCs that were destroyed.
                List<IntPtr> gone = null;
                foreach (var kv in _glows) { bool dead; try { dead = kv.Value.Npc == null; } catch { dead = true; } if (dead) (gone ??= new List<IntPtr>()).Add(kv.Key); }
                if (gone != null) foreach (var k in gone) _glows.Remove(k);
                foreach (var g in _glows.Values) if (!g.Sparks) g.Sparks = NullZap.Apply(g.Npc, cfg.NullbodyColor);

                // Only NPCs have an AI brain: far fewer objects to look through than every pooled item in the level.
                var found = new List<(Transform root, Poolee p, float d)>();
                var seen = new HashSet<IntPtr>();
                void Look(Transform root, Poolee p)
                {
                    if (root == null || _glows.ContainsKey(root.Pointer) || _not.Contains(root.Pointer) || !seen.Add(root.Pointer)) return;
                    if (!IsNullbody(root, p)) { _not.Add(root.Pointer); return; }
                    found.Add((root, p, (root.position - player).sqrMagnitude));
                }
                // With QuestShade the ones near you are known already, from the shadows. Searching the whole game takes 8 ms, so that happens rarely.
                foreach (var t in Link.Npcs) if (t != null && t.gameObject.activeInHierarchy) Look(t, t.GetComponent<Poolee>());
                float now = Time.unscaledTime; bool full = now >= _nextFull;
                if (full)
                {
                    _nextFull = now + (Link.NpcsKnown ? 15f : 5f);
                    // Every NPC has a body, and a map has far fewer of those than scripts: searching for the scripts was an 8 ms stutter, more in big maps.
                    foreach (var body in UnityEngine.Object.FindObjectsOfType<SkinnedMeshRenderer>())
                    {
                        if (body == null || !_bodies.Add(body.Pointer)) continue;
                        var p = body.GetComponentInParent<Poolee>(); var root = p != null ? p.transform : body.transform.root;
                        if (root != null && _bodies.Add(root.Pointer) && root.GetComponentInChildren<Il2CppSLZ.Marrow.AI.AIBrain>() != null) Look(root, p);
                    }
                }
                if (full && found.Count == 0 && seen.Count > 0 && !_namesLogged)
                {
                    _namesLogged = true;
                    var names = new List<string>();
                    foreach (var brain in UnityEngine.Object.FindObjectsOfType<Il2CppSLZ.Marrow.AI.AIBrain>()) { if (brain == null) continue; var pp = brain.GetComponentInParent<Poolee>(); names.Add(pp != null ? pp.gameObject.name : brain.transform.root.name); if (names.Count >= 8) break; }
                    Mod.Log.Msg("Nullbody glow: NPCs nearby but none look like a Nullbody: " + string.Join(", ", names));
                }
                found.Sort((a, b) => a.d.CompareTo(b.d));
                foreach (var (root, p, _) in found)
                {
                    if (_glows.Count >= MaxNpcs) break;
                    var g = new Glow { Npc = root };
                    foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                    {
                        if (smr == null || smr.sharedMesh == null || !smr.enabled) continue;
                        NullColor.Apply(smr, cfg.NullbodyColor);
                        var head = Copy(smr, _matHead, hl >= 0 ? hl : smr.gameObject.layer);
                        var lens = ll >= 0 ? Copy(smr, _matLens, ll) : null;
                        g.Copies.Add((smr, head, lens));
                    }
                    if (g.Copies.Count > 0)
                    {
                        _glows[root.Pointer] = g;
                        if (!_logged) { _logged = true; Mod.Log.Msg($"Nullbody glow on ({g.Copies.Count} mesh(es) on '{root.name}')"); }
                    }
                }
            }
            catch (Exception e) { Mod.Log.Warning("Nullbody glow scan failed: " + e.Message); _nextScan = Time.unscaledTime + 15f; }
        }

        private static SkinnedMeshRenderer Copy(SkinnedMeshRenderer src, Material mat, int layer)
        {
            var go = new GameObject("QuestShade_NullGlow") { layer = layer };
            var t = go.transform;
            t.SetParent(src.transform.parent, false);
            t.localPosition = src.transform.localPosition; t.localRotation = src.transform.localRotation; t.localScale = src.transform.localScale;
            var r = go.AddComponent<SkinnedMeshRenderer>();
            r.sharedMesh = src.sharedMesh;
            r.bones = src.bones;
            r.rootBone = src.rootBone;
            r.localBounds = src.localBounds;
            r.quality = src.quality;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            int n = Mathf.Max(1, src.sharedMesh.subMeshCount);
            var mats = new Material[n];
            for (int i = 0; i < n; i++) mats[i] = mat;
            r.sharedMaterials = mats;
            return r;
        }

        private static void Clear()
        {
            foreach (var g in _glows.Values)
                foreach (var (_, h, l) in g.Copies)
                {
                    try { if (h != null) UnityEngine.Object.Destroy(h.gameObject); } catch { }
                    try { if (l != null) UnityEngine.Object.Destroy(l.gameObject); } catch { }
                }
            _glows.Clear();
            _logged = false;
        }
    }
}
