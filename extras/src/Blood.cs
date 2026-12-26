using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace QuestShadeExtras
{
    // Blood colour / glow / your own texture. BONELAB draws blood in three ways, each needs its own trick:
    //  - wounds on bodies: the character materials' _HitColor + _HitRamp (no blood texture involved)
    //  - splashes and stains: nearly white pictures coloured red by the particle, so they get QuestShade's own blood shader
    //  - wet blobs: see-through materials with a plain colour
    // Everything is put back when switched off.
    internal static class Blood
    {
        private sealed class Entry { public Material M; public Action Undo; public RenderTexture Rt; public bool Ours; }
        private static readonly Dictionary<int, Entry> _mats = new Dictionary<int, Entry>();
        private static readonly HashSet<int> _seen = new HashSet<int>();
        private static readonly Dictionary<int, RenderTexture> _ramps = new Dictionary<int, RenderTexture>();
        private static readonly Dictionary<int, (Texture ramp, Vector4 color)> _rampOf = new Dictionary<int, (Texture, Vector4)>(); // ours -> the game's
        private static readonly int[] TexIds = { Shader.PropertyToID("_BaseMap"), Shader.PropertyToID("_MainTex"), Shader.PropertyToID("_BaseColorMap"), Shader.PropertyToID("_Albedo") };
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor"), TintId = Shader.PropertyToID("_QS_BloodTint"), ModeId = Shader.PropertyToID("_QS_BloodMode"),
            TileId = Shader.PropertyToID("_QS_BloodTile"), GlowId = Shader.PropertyToID("_QS_BloodGlow"), OwnId = Shader.PropertyToID("_QS_BloodOwn"),
            HitColorId = Shader.PropertyToID("_HitColor"), HitRampId = Shader.PropertyToID("_HitRamp"), ColorId = Shader.PropertyToID("_Color"), BaseMapId = Shader.PropertyToID("_BaseMap");
        private static Material _paint; private static float _next; private static string _key; private static bool _on, _logged, _decalsBroken;
        private static Texture2D _custom; private static string _customName;

        public static string Folder => Path.Combine(Config.Root, "Blood");
        public static string[] Files()
        {
            try { Directory.CreateDirectory(Folder); return Directory.GetFiles(Folder, "*.png").Select(Path.GetFileNameWithoutExtension).OrderBy(x => x).Take(40).ToArray(); }
            catch { return Array.Empty<string>(); }
        }

        // The headset draws both eyes at once and needs each splash placed separately for each eye; the in-game camera has one eye.
        // The same materials are used for both, so they are switched right before each camera draws. Without this both eyes got the
        // same flat picture, and stains floated in front of you instead of lying on the floor.
        private static bool _stereo;
        public static void BeginCamera(bool headset)
        {
            bool want = headset && ShaderPack.HeadsetActive;
            if (want == _stereo) return;
            _stereo = want;
            foreach (var e in _mats.Values) if (e.Ours) { try { if (e.M != null) ShaderPack.SetStereo(e.M, want); } catch { } }
        }

        public static void OnLevel() { Restore(); _next = Time.unscaledTime + 3f; _early = 1; _news = 0; }
        private static int _news, _early = 1; private static float _last = -99f;

        public static void Tick(Config cfg, bool on)
        {
            bool want = on && cfg.BloodOn && ShaderPack.Load() && ShaderPack.Blood != null;
            if (!want) { if (_on) { Restore(); _on = false; } return; }
            if (_run != null && _on && Config.Hex(cfg.BloodColor) + "|" + cfg.BloodGlow.ToString("0.00") + "|" + cfg.BloodTexture == _key) { if (!_run.MoveNext()) _run = null; return; }
            string key = Config.Hex(cfg.BloodColor) + "|" + cfg.BloodGlow.ToString("0.00") + "|" + cfg.BloodTexture;
            if (!_on || key != _key) { Restore(); _on = true; _key = key; _next = Mathf.Min(_next, Time.unscaledTime + 0.2f); }
            // New materials turn up as NPCs spawn and parts of the level load. Looking through everything the game has loaded takes 8 to
            // 20 ms in one go and can't be split, so it is done when there is something new, not every six seconds: each time was a stutter.
            float now = Time.unscaledTime; int news = Link.Npcs.Count * 64 + UnityEngine.SceneManagement.SceneManager.sceneCount;
            if (news != _news) { bool more = news > _news; _news = news; if (more) _next = Mathf.Min(_next, Mathf.Max(now + 1f, _last + 15f)); }
            if (now < _next) return;
            _last = now; _next = now + (_early > 0 ? 8f : Link.NpcsKnown ? 120f : 40f); if (_early > 0) _early--;
            _run = Scan(cfg);
        }
        // Thousands of materials: a few at a time, or it was a 15 ms stutter every time.
        private static System.Collections.IEnumerator _run;

        private static bool Named(string n)
        {
            if (string.IsNullOrEmpty(n)) return false;
            n = n.ToLowerInvariant();
            return n.Contains("blood") || n.Contains("gore") || n.Contains("bleed");
        }

        // Brighter than the level's light can make it, so it reads as glowing (and the headset bloom picks it up).
        private static Vector4 Bright(Config cfg, float gain)
        {
            var c = cfg.BloodColor.linear; float k = 1f + cfg.BloodGlow * gain;
            return new Vector4(c.r * k, c.g * k, c.b * k, 1f);
        }

        private static System.Collections.IEnumerator Scan(Config cfg)
        {
            List<int> dead = null;
            foreach (var kv in _mats) if (kv.Value.M == null) { Free(kv.Value.Rt); (dead ??= new List<int>()).Add(kv.Key); }
            if (dead != null) foreach (var k in dead) _mats.Remove(k);

            int bodies = 0, splashes = 0, blobs = 0; var names = new List<string>();
            void Note(string n) { if (names.Count < 10) names.Add(n); }
            var all = Resources.FindObjectsOfTypeAll<Material>(); int count = all.Length;
            yield return null;
            for (int i = 0; i < count; i++)
            {
                if (i % 150 == 149) yield return null;
                var m = all[i];
                if (m == null || !_seen.Add(m.GetInstanceID())) continue;
                string name = m.name;
                if (name.StartsWith("QuestShade", StringComparison.Ordinal)) continue;
                if (m.HasProperty(HitColorId) && m.HasProperty(HitRampId))
                {
                    var ramp = m.GetTexture(HitRampId);
                    if (ramp != null && Named(ramp.name)) { Wound(m, ramp, cfg); bodies++; } // robots use a metal ramp: left alone
                    continue;
                }
                int prop = -1; Texture tex = null;
                foreach (var id in TexIds) if (m.HasProperty(id)) { tex = m.GetTexture(id); if (tex != null) { prop = id; break; } }
                if (prop >= 0 && (Named(name) || Named(tex.name))) { Splash(m, tex, cfg); splashes++; Note(name); }
                else if (prop < 0 && m.HasProperty(ColorId) && (Named(name) || name.StartsWith("RoundDrip", StringComparison.Ordinal) || name.Contains("_Splatter"))) { Blob(m, cfg); blobs++; Note(name); }
            }
            yield return null;
            if (!_decalsBroken)
            {
                try
                {
                    foreach (var m in DecalMaterials())
                    {
                        if (_mats.ContainsKey(m.GetInstanceID())) continue;
                        var t = m.HasProperty(BaseMapId) ? m.GetTexture(BaseMapId) : null;
                        if (t != null) { Splash(m, t, cfg); splashes++; Note(m.name + " (stain)"); }
                    }
                }
                catch (Exception e) { _decalsBroken = true; Mod.Log.Warning("Blood stains: " + e.Message); }
            }
            if (bodies + splashes + blobs > 0 || !_logged)
            {
                _logged = true;
                Mod.Log.Msg($"Blood: {bodies} body material(s), {splashes} splash(es), {blobs} blob(s) recoloured, glow {cfg.BloodGlow:0.##}{(names.Count > 0 ? ": " + string.Join(", ", names) : "")}");
            }
        }

        // Stains on walls and floors, whatever their material is called.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<Material> DecalMaterials()
        {
            var l = new List<Material>();
            foreach (var d in Resources.FindObjectsOfTypeAll<Il2CppSLZ.VFX.DecalProjector>())
            {
                if (d == null || d.gameObject.name.IndexOf("Splatter", StringComparison.OrdinalIgnoreCase) < 0) continue;
                var m = d.decalMaterial; if (m != null && !l.Any(x => x.Pointer == m.Pointer)) l.Add(m);
            }
            return l;
        }

        private static void Keep(Material m, Action undo, RenderTexture rt = null, bool ours = false) => _mats[m.GetInstanceID()] = new Entry { M = m, Undo = undo, Rt = rt, Ours = ours };

        private static void Wound(Material m, Texture ramp, Config cfg)
        {
            var was = m.GetVector(HitColorId);
            // A character copied from one we already changed: remember the game's look, not ours.
            if (_rampOf.TryGetValue(ramp.GetInstanceID(), out var o)) { ramp = o.ramp; was = o.color; }
            m.SetVector(HitColorId, Bright(cfg, 7f));
            if (cfg.BloodGlow > 0.01f) m.SetTexture(HitRampId, Ramp(ramp, was)); // the game's ramp has metal in it, which would swallow the glow
            Keep(m, () => { m.SetVector(HitColorId, was); m.SetTexture(HitRampId, ramp); });
        }

        private static RenderTexture Ramp(Texture ramp, Vector4 was)
        {
            int id = ramp.GetInstanceID();
            if (_ramps.TryGetValue(id, out var rt) && rt != null) return rt;
            rt = _ramps[id] = Draw(ramp, 2f, 1f, RenderTextureReadWrite.Linear, ramp.wrapMode);
            _rampOf[rt.GetInstanceID()] = (ramp, was);
            return rt;
        }

        private static void Splash(Material m, Texture tex, Config cfg)
        {
            var custom = Custom(cfg); var sh = m.shader; int q = m.renderQueue;
            // The game's splash picture holds four splashes: put yours in each quarter.
            var rt = custom != null ? Draw(custom, 1f, Named(tex.name) && tex.width == tex.height && tex.width >= 512 ? 2f : 1f, RenderTextureReadWrite.sRGB, tex.wrapMode) : null;
            bool hadBase = m.HasProperty(BaseMapId); var oldBase = hadBase ? m.GetTexture(BaseMapId) : null;
            m.shader = ShaderPack.Blood;
            m.SetTexture(BaseMapId, rt != null ? rt : tex);
            var c = cfg.BloodColor.linear; m.SetVector(TintId, new Vector4(c.r, c.g, c.b, 1f));
            m.SetFloat(GlowId, cfg.BloodGlow); m.SetFloat(OwnId, custom != null ? 1f : 0f);
            m.renderQueue = q;
            Keep(m, () => { m.shader = sh; if (hadBase) m.SetTexture(BaseMapId, oldBase); m.renderQueue = q; }, rt, true);
            ShaderPack.SetStereo(m, _stereo);
        }

        private static void Blob(Material m, Config cfg)
        {
            var col = m.GetVector(ColorId); bool em = m.HasProperty(EmissionColorId); var ec = em ? m.GetVector(EmissionColorId) : Vector4.zero;
            m.SetVector(ColorId, Bright(cfg, 0.5f));
            if (em && cfg.BloodGlow > 0.01f) m.SetVector(EmissionColorId, Bright(cfg, 1f) * Mathf.Min(1f, cfg.BloodGlow));
            Keep(m, () => { m.SetVector(ColorId, col); if (em) m.SetVector(EmissionColorId, ec); });
        }

        private static RenderTexture Draw(Texture src, float mode, float tile, RenderTextureReadWrite rw, TextureWrapMode wrap)
        {
            _paint ??= new Material(ShaderPack.BloodPaint) { name = "QuestShade_BloodPaint", hideFlags = HideFlags.HideAndDontSave };
            int w = Mathf.Clamp((int)(src.width * tile), 16, 1024), h = Mathf.Clamp((int)(src.height * tile), 16, 1024);
            var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, rw)
            { name = "QuestShade_Blood", useMipMap = mode < 1.5f, autoGenerateMips = mode < 1.5f, wrapMode = wrap, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };
            rt.Create();
            _paint.SetFloat(ModeId, mode); _paint.SetFloat(TileId, tile);
            var was = RenderTexture.active;
            Graphics.Blit(src, rt, _paint);
            RenderTexture.active = was;
            return rt;
        }

        private static Texture2D Custom(Config cfg)
        {
            if (string.IsNullOrEmpty(cfg.BloodTexture)) return null;
            if (_customName == cfg.BloodTexture) return _custom;
            if (_custom != null) UnityEngine.Object.Destroy(_custom);
            _custom = null; _customName = cfg.BloodTexture;
            try
            {
                // Just a file name: never a path out of the Blood folder.
                var f = Path.Combine(Folder, Path.GetFileName(cfg.BloodTexture) + ".png");
                if (!File.Exists(f)) { Mod.Log.Warning("Blood: no picture called " + cfg.BloodTexture); return null; }
                var t = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "QuestShade_BloodCustom", hideFlags = HideFlags.HideAndDontSave };
                if (ImageConversion.LoadImage(t, File.ReadAllBytes(f), false)) _custom = t;
                else { UnityEngine.Object.Destroy(t); Mod.Log.Warning("Blood: couldn't read " + cfg.BloodTexture); }
            }
            catch (Exception e) { Mod.Log.Warning("Blood picture: " + e.Message); }
            return _custom;
        }

        private static void Free(RenderTexture rt) { if (rt != null) { rt.Release(); UnityEngine.Object.Destroy(rt); } }

        private static void Restore()
        {
            foreach (var e in _mats.Values)
            {
                try { if (e.M != null) e.Undo(); } catch { }
                Free(e.Rt);
            }
            foreach (var r in _ramps.Values) Free(r);
            _mats.Clear(); _ramps.Clear(); _rampOf.Clear(); _seen.Clear(); _run = null;
        }
    }
}
