using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace QuestShade
{
    internal static class Shadows
    {
        public static Func<Transform> Avatar;
        public static Func<Transform> PlayerRoot; // BoneLib RigManager
        public static Func<int, GameObject> Held;
        public static Func<GameObject, Transform> ItemRoot;
        public static Func<int> PlayerLayers;
        public static bool CameraOpen;
        public static Camera Lens;
        public static Transform CameraProp; // the QuestShade camera prop: never a shadow caster (it shadowed its own handle/screen)
        private static bool _mapMode, _mapDecided, _mapLogged;
        private static int _skinApplied = -1, _mapState = int.MinValue;

        private static int MaxParts => _mapMode ? 40 : 12;
        private const float Reach = 40f, Lift = 0.012f;
        private const string PartName = "QuestShade_ShadowPart";
        private static readonly int KId = Shader.PropertyToID("_QS_ShadowK"), MaskId = Shader.PropertyToID("_QS_Mask"),
            CompId = Shader.PropertyToID("_QS_Comp"), PassId = Shader.PropertyToID("_QS_Pass"), ZTestId = Shader.PropertyToID("_QS_ZTest"),
            PointId = Shader.PropertyToID("_QS_ShPoint"), NormalId = Shader.PropertyToID("_QS_ShNormal"), DirId = Shader.PropertyToID("_QS_ShDir");

        private static GameObject _root, _sheet, _sheetLens, _sheetWall, _sheetWallLens;
        private static Material _shade, _none, _clear, _shadeLens, _noneLens, _clearLens;
        private static readonly List<GameObject> _skins = new List<GameObject>(), _skinsLens = new List<GameObject>();
        private static readonly List<GameObject> _skinsWall = new List<GameObject>(), _skinsWallLens = new List<GameObject>();
        private static readonly List<GameObject> _parts = new List<GameObject>(), _partsLens = new List<GameObject>();
        private static readonly List<GameObject> _partsWall = new List<GameObject>(), _partsWallLens = new List<GameObject>();
        private static readonly Vector3 Slant = new Vector3(0.42f, -1f, 0.3f).normalized;
        private static Mesh _quad;
        private static int _avatarId, _itemsKey, _mask, _maskAll, _layer = -1, _lensLayer = -2, _seenAvatar;
        private static float _nextItems, _sunAt, _sunSeenAt, _fade, _k = 0.6f, _wait;
        private static Light _sun;
        private static Vector3 _dir = new Vector3(0.42f, -1f, 0.3f).normalized, _planeP, _planeN = Vector3.up, _wallP, _wallN = Vector3.up;
        private static bool _plane, _wall, _failed, _logged, _checked, _sunSeen, _partsOn, _stepsOk;

        private static string StepFile => System.IO.Path.Combine(Config.Root, "shadow5-step.txt");

        public static void OnLevel()
        {
            WallShadows.OnLevel(); Lamps.OnLevel(); SunGuess.Reset(); _guessAt = Time.unscaledTime + 4f; _guessScenes = -1;
            _skipRoots.Clear(); _bodyRoot.Clear(); _colBody.Clear(); _mineBodies.Clear(); _bodyPlayer.Clear(); _scan = null;
            _sun = null; _sunAt = Time.unscaledTime + 2f; _fade = 0f; _logged = false; _plane = false; _wall = false; _sunSeen = false;
            _wait = Time.unscaledTime + 4f;
        }

        private static bool _stepWritten;
        private static void S(string s)
        {
            if (_logged || _stepsOk) return;
            Mod.Log.Msg("Shadows step: " + s);
            if (!_stepWritten) { _stepWritten = true; try { System.IO.File.WriteAllText(StepFile, s); } catch { } }
        }

        private static bool DiedLastTime()
        {
            if (_checked) return _failed;
            _checked = true;
            try
            {
                if (!System.IO.File.Exists(StepFile)) return false;
                var last = System.IO.File.ReadAllText(StepFile).Trim();
                System.IO.File.Delete(StepFile);
                if (last == "ok" || last.Length == 0) return false;
                // No crash guard: shadows stay on. Just note where the last session stopped, to help find crashes.
                Mod.Log.Msg($"Shadows: the last session ended during shadow step \"{last}\" (shadows stay on)");
            }
            catch { }
            return _failed;
        }

        public static void Retry()
        {
            _checked = true; _failed = false; _logged = false; _wait = 0f;
            try { if (System.IO.File.Exists(StepFile)) System.IO.File.Delete(StepFile); } catch { }
            Mod.Log.Msg("Shadows: trying the body shadow again");
        }

        public static void Tick(Config cfg, Camera head)
        {
            bool want = cfg.Shadows && cfg.Enabled && !_failed && ShaderPack.Shadow != null && head != null && Avatar != null;
            if (want && DiedLastTime()) want = false;
            if (!want) { Show(false); LetAll(); return; }
            try { Run(cfg, head); }
            catch (Exception e)
            {
                _failed = true; Show(false);
                Mod.Log.Warning("Shadows: turned off after an error (not a crash): " + e);
                try { System.IO.File.WriteAllText(StepFile, "ok"); } catch { }
            }
        }

        private static void Show(bool on)
        {
            if (!on) WallShadows.Off();
            if (!on && _mapMode) ShadowMap.Off();
            if (_root != null && _root.activeSelf != on) _root.SetActive(on);
            if (_othersOn != on) { _othersOn = on; foreach (var g in _others) if (g != null && g.activeSelf != on) g.SetActive(on); }
            if (_partsOn == on) return;
            _partsOn = on;
            foreach (var g in _parts) if (g != null && g.activeSelf != on) g.SetActive(on);
        }

        private static Material Mat(string name, int queue, float mask, float comp, float pass, float ztest, bool stereo = true)
        {
            var m = new Material(ShaderPack.Shadow) { name = "QuestShade_" + name, hideFlags = HideFlags.HideAndDontSave, renderQueue = queue };
            m.SetFloat(MaskId, mask); m.SetFloat(CompId, comp); m.SetFloat(PassId, pass); m.SetFloat(ZTestId, ztest);
            ShaderPack.SetStereo(m, stereo);
            return m;
        }

        private static void Ensure()
        {
            if (_shade == null) _shade = _mapMode ? CasterMat() : Mat("Shadow", 2510, 15f, 6f, 2f, 4f);
            if (_none == null) _none = Mat("ShadowNone", 2510, 0f, 1f, 0f, 4f);
            if (_clear == null) _clear = Mat("ShadowClear", 2511, 0f, 8f, 1f, 8f);
            if (_shadeLens == null) _shadeLens = Mat("ShadowLens", 2510, 15f, 6f, 2f, 4f, false);
            if (_clearLens == null) _clearLens = Mat("ShadowClearLens", 2511, 0f, 8f, 1f, 8f, false);
            if (_noneLens == null) _noneLens = Mat("ShadowNoneLens", 2510, 0f, 1f, 0f, 4f, false);
            if (_quad == null)
            {
                _quad = new Mesh { name = "QuestShade_ShadowSheet", hideFlags = HideFlags.HideAndDontSave };
                _quad.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 0f) };
                _quad.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            }
            if (_root != null) return;
            _skins.Clear(); _skinsLens.Clear(); _lensLayer = -2;
            _avatarId = 0; _layer = -1;
            _root = new GameObject("QuestShade_Shadow");
            _root.SetActive(false);
            _sheet = new GameObject("Sheet");
            _sheet.transform.SetParent(_root.transform, false);
            _sheet.AddComponent<MeshFilter>().sharedMesh = _quad;
            Plain(_sheet.AddComponent<MeshRenderer>()).sharedMaterial = _clear;
            _sheetLens = new GameObject("SheetLens");
            _sheetLens.transform.SetParent(_sheet.transform, false);
            _sheetLens.AddComponent<MeshFilter>().sharedMesh = _quad;
            Plain(_sheetLens.AddComponent<MeshRenderer>()).sharedMaterial = _clearLens;
            _sheetLens.SetActive(false);
            _sheetWall = new GameObject("SheetWall");
            _sheetWall.transform.SetParent(_root.transform, false);
            _sheetWall.AddComponent<MeshFilter>().sharedMesh = _quad;
            Plain(_sheetWall.AddComponent<MeshRenderer>()).sharedMaterial = _clear;
            _sheetWall.SetActive(false);
            _sheetWallLens = new GameObject("SheetWallLens");
            _sheetWallLens.transform.SetParent(_sheetWall.transform, false);
            _sheetWallLens.AddComponent<MeshFilter>().sharedMesh = _quad;
            Plain(_sheetWallLens.AddComponent<MeshRenderer>()).sharedMaterial = _clearLens;
            _sheetWallLens.SetActive(false);
        }

        private static Renderer Plain(Renderer r)
        {
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return r;
        }

        private static readonly bool[] _solid = new bool[16];
        private static readonly Texture[] _cutTex = new Texture[16];
        private static readonly float[] _cutAt = new float[16];
        private static readonly Dictionary<long, Material> _cutMats = new Dictionary<long, Material>();
        private static readonly int MainTexId = Shader.PropertyToID("_MainTex"), ClipId = Shader.PropertyToID("_QS_Clip");

        // Made like something see-through, but with no picture that says where the holes are: it is simply solid.
        internal static bool Dense(Material m)
        {
            if (m.renderQueue >= 2900) return false;
            try { return !m.HasProperty("_ZWrite") || m.GetFloat("_ZWrite") > 0.5f; } catch { return false; }
        }
        private static bool ReadSolid(Renderer src, int subs, bool cutouts = false, int cutBelow = 3500)
        {
            subs = Math.Clamp(subs, 1, 16);
            for (int i = 0; i < 16; i++) { _solid[i] = true; _cutTex[i] = null; }
            int k = 0;
            foreach (var m in src.sharedMaterials)
            {
                if (k >= 16) break;
                int i = k++;
                if (m == null || m.renderQueue < 2450) continue;
                _solid[i] = false;
                if (!cutouts || m.renderQueue >= cutBelow) continue;
                var tex = AlphaTexture(m);
                if (tex == null) { if (Dense(m)) _solid[i] = true; continue; }
                _cutTex[i] = tex;
                _cutAt[i] = m.HasProperty("_Cutoff") ? Mathf.Clamp(m.GetFloat("_Cutoff"), 0.1f, 0.9f) : 0.5f;
                _solid[i] = true;
            }
            for (int i = 0; i < subs; i++) if (_solid[i]) return true;
            return false;
        }

        private static Texture AlphaTexture(Material m)
        {
            try
            {
                foreach (var name in new[] { "_MainTex", "_BaseMap", "_AlbedoMap", "_Albedo" })
                    if (m.HasProperty(name)) { var t = m.GetTexture(name); if (t != null) return t; }
            }
            catch { }
            return null;
        }

        // For the walls: fences, grates and leaves cast the shape of their picture.
        internal static Material CutFor(Material m)
        {
            if (ShaderPack.ShadowCaster == null || m.renderQueue >= 2900) return null;
            var tex = AlphaTexture(m); if (tex == null) return null;
            if (_wallCut == null) _wallCut = CasterMat();
            return Cut(_wallCut, tex, m.HasProperty("_Cutoff") ? Mathf.Clamp(m.GetFloat("_Cutoff"), 0.1f, 0.9f) : 0.5f, false);
        }
        private static Material _wallCut;

        private static Material Cut(Material baseMat, Texture tex, float at, bool lens)
        {
            long key = ((long)tex.GetInstanceID() << 2) ^ (lens ? 1 : 0) ^ ((long)Mathf.RoundToInt(at * 100f) << 40);
            if (_cutMats.TryGetValue(key, out var m) && m != null) return m;
            m = new Material(baseMat) { name = baseMat.name + "_Cut", hideFlags = HideFlags.HideAndDontSave };
            m.SetTexture(MainTexId, tex);
            m.SetFloat(ClipId, at);
            m.EnableKeyword("QS_CLIP");
            _cutMats[key] = m;
            return m;
        }

        private static void Shade(Renderer r, int subs, Material mat, Material none)
        {
            subs = Math.Clamp(subs, 1, 16);
            bool lens = mat == _shadeLens;
            Material Pick(int i) => !_solid[i] ? none : _cutTex[i] != null ? Cut(mat, _cutTex[i], _cutAt[i], lens) : mat;
            if (subs == 1) { r.sharedMaterial = Pick(0); return; }
            var a = new Material[subs];
            for (int i = 0; i < subs; i++) a[i] = Pick(i);
            r.sharedMaterials = a;
        }

        private static SkinnedMeshRenderer Skin(string name, SkinnedMeshRenderer src, Mesh mesh, int subs, Material mat, Material none)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root.transform, false);
            var copy = go.AddComponent<SkinnedMeshRenderer>();
            copy.sharedMesh = mesh;
            S("copy body: share bones");
            copy.bones = src.bones;
            S("copy body: set root bone");
            var rb = src.rootBone;
            copy.rootBone = rb != null ? rb : src.transform;
            copy.quality = src.quality; // same skinning as the original: cheaper skinning put the copy slightly off the real body, which shadowed itself in stripes
            copy.updateWhenOffscreen = false;
            S("copy body: set bounds");
            var lb = src.localBounds;
            copy.localBounds = new Bounds(lb.center, lb.size + Vector3.one * 8f);
            Shade(copy, subs, mat, none);
            Plain(copy);
            return copy;
        }

        private static float _bodyAt; private static int _bodyKey, _bodyLogs;
        private static int BodyKey(Transform av)
        {
            int key = 17;
            foreach (var s in av.GetComponentsInChildren<SkinnedMeshRenderer>(false))
            {
                if (s == null || LowDetail(s.transform)) continue;
                var m = s.sharedMesh; if (m == null) continue;
                key += (s.GetInstanceID() * 31 ^ m.GetInstanceID()) + (s.enabled ? 7 : 0);
            }
            return key;
        }

        private static void Build(Transform av)
        {
            foreach (var g in _skins) if (g != null) UnityEngine.Object.Destroy(g);
            foreach (var g in _skinsLens) if (g != null) UnityEngine.Object.Destroy(g);
            foreach (var g in _skinsWall) if (g != null) UnityEngine.Object.Destroy(g);
            foreach (var g in _skinsWallLens) if (g != null) UnityEngine.Object.Destroy(g);
            _skins.Clear(); _skinsLens.Clear(); _skinsWall.Clear(); _skinsWallLens.Clear(); _lensLayer = -2; _layer = -1; Let(_bodyCasts);
            _avatarId = av.GetInstanceID();

            S("copy body: player layers");
            int pl = 0; try { pl = PlayerLayers != null ? PlayerLayers() : 0; } catch { }
            pl &= ~1;
            int st = LayerMask.NameToLayer("Static");
            _mask = (1 | (st >= 0 ? 1 << st : 0)) & ~pl;
            _maskAll = ~(1 << 2) & ~pl;

            S("copy body: find meshes");
            foreach (var smr in av.GetComponentsInChildren<SkinnedMeshRenderer>(false))
            {
                if (smr == null) continue;
                if (LowDetail(smr.transform)) continue; // hair/body LOD1..3 would stack extra shadows
                S("copy body: read mesh");
                var mesh = smr.sharedMesh;
                if (mesh == null) continue;
                int subs = mesh.subMeshCount;
                S("copy body: check see-through parts");
                if (!ReadSolid(smr, subs, true)) continue;
                int cut = 0; for (int i = 0; i < Math.Min(subs, 16); i++) if (_cutTex[i] != null) cut++;
                if (cut > 0) Mod.Log.Msg($"Shadows: {smr.name} has {cut} see-through part(s) (hair, lashes...): shadow cut to their shape");
                S("copy body: make copy");
                if (_mapMode) { AddBody(_bodyCasts, "Skin", smr, mesh, subs, _skins); continue; } // the copies below are only for the old flat shadows
                _skins.Add(Skin("Skin", smr, mesh, subs, _shade, _none).gameObject);
                var lens = Skin("SkinLens", smr, mesh, subs, _shadeLens, _noneLens).gameObject;
                lens.SetActive(false);
                _skinsLens.Add(lens);
                var wall = Skin("SkinWall", smr, mesh, subs, _shade, _none).gameObject;
                wall.SetActive(false);
                _skinsWall.Add(wall);
                var wallLens = Skin("SkinWallLens", smr, mesh, subs, _shadeLens, _noneLens).gameObject;
                wallLens.SetActive(false);
                _skinsWallLens.Add(wallLens);
            }
            Mod.Log.Msg($"Shadows: your body casts ({_skins.Count + _bodyCasts.Count} meshes, {_skins.Count} copied)");
        }

        private static readonly List<Transform> _roots = new List<Transform>();
        private static readonly List<(MeshRenderer r, Mesh m, float size)> _found = new List<(MeshRenderer, Mesh, float)>();

        // Copies never go inside the game's own objects (adding children to held guns / NPCs confused BONELAB's grab and
        // physics code: the rig froze or the joystick stopped until you regrabbed). They live under QuestShade's own root and
        // follow their source every frame instead.
        private static readonly List<(Transform copy, Transform src)> _follow = new List<(Transform, Transform)>();

        // ---- What the shadow map draws. Rigid things (guns, crates, cones) are drawn straight from the game's own object: no copy to make,
        // and none to move along every frame. Bodies too: they are told to keep moving while nobody looks at them (the game stops animating
        // those), which costs far less than a second copy of every body. Only parts the game hides get a copy.
        private static readonly List<Caster> _bodyCasts = new List<Caster>(), _heldCasts = new List<Caster>();
        public static int CastVersion { get; private set; }

        private static Caster MakeCast(Renderer r, int subs)
        {
            subs = Math.Clamp(subs, 1, 16);
            var m = new Material[subs];
            for (int i = 0; i < subs; i++) m[i] = !_solid[i] ? null : _cutTex[i] != null ? Cut(_shade, _cutTex[i], _cutAt[i], false) : _shade;
            return new Caster { R = r, P = Fast.Of(r), M = m, MP = Array.ConvertAll(m, x => Fast.Of(x)) };
        }

        private static void AddBody(List<Caster> to, string name, SkinnedMeshRenderer src, Mesh mesh, int subs, List<GameObject> copies)
        {
            if (src.enabled)
            {
                var c = MakeCast(src, subs); c.Room = 0.15f; // its bounds can be from a moment ago
                if (!src.updateWhenOffscreen) { src.updateWhenOffscreen = true; c.Woken = src; }
                to.Add(c);
                return;
            }
            var copy = Skin(name, src, mesh, subs, _shade, _none);
            copies.Add(copy.gameObject);
            if (to == _bodyCasts && HeadFix.On) copy.forceMatrixRecalculationPerRender = true; // drawn once, with the head on the neck
            copy.updateWhenOffscreen = true; // keeps its real size known (it starts with a huge one): the shadow map only has room for what is there
            var cc = MakeCast(copy, subs); cc.Room = 0.35f; to.Add(cc); // the head can be moved onto the neck after that size was worked out
        }
        // An NPC a few metres away is drawn as its simple version, and the game only moves that one along. Its shadow used to be made from the detailed
        // one, which then had to be moved along as well, for nobody to see: 46,000 points a frame for a single Ford, 1 to 1.5 ms of the chip. Now the
        // shadow is made from the version you see, so it also fits it exactly. When nobody sees any: a simple one, or the detailed one right next to you.
        private static void AddLevels(Caster c, SkinnedMeshRenderer best, List<SkinnedMeshRenderer> all)
        {
            string name = best.name; if (c.R == null || c.R.Pointer != best.Pointer) return; // (a copy of a hidden one)
            var by = new SortedDictionary<int, SkinnedMeshRenderer>();
            foreach (var s in all)
            {
                if (s == null || s.Pointer == best.Pointer || !s.enabled || s.sharedMesh == null) continue;
                string n = s.name; if (!LodOf(n, out int at, out int from, out int to, out int level) || level < 1 || level > 9 || by.ContainsKey(level)) continue;
                string head = n.Substring(0, at), rest = n.Substring(to), mid = n.Substring(at, from - at);
                if (name != head.TrimEnd('_', ' ', '-', '.') + rest && name != head + mid + new string('0', to - from) + rest) continue;
                by[level] = s;
            }
            if (by.Count == 0) return;
            var l = new List<Caster> { new Caster { R = c.R, P = c.P, M = c.M, MP = c.MP } };
            foreach (var s in by.Values)
            {
                int subs = s.sharedMesh.subMeshCount; if (!ReadSolid(s, subs, true)) continue;
                l.Add(MakeCast(s, subs));
            }
            if (l.Count < 2) return;
            c.Levels = l.ToArray(); c.Level = 0;
            if (_levelLogs++ < 3) Mod.Log.Msg($"Shadows: {name} has {l.Count} levels of detail, its shadow follows the one you see");
        }
        private static int _levelLogs;
        private static void Follow(Caster c, Vector3 head)
        {
            int to = -1; var l = c.Levels;
            for (int i = 0; i < l.Length; i++) if (Fast.Seen(l[i].R, l[i].P)) { to = i; break; }
            if (to < 0)
            {
                if (!Fast.Exists(c.R, c.P)) return;
                var b = Fast.Bounds(c.R, c.P); float x = b.X - head.x, y = b.Y - head.y, z = b.Z - head.z;
                to = x * x + y * y + z * z < 4f ? 0 : Math.Min(l.Length - 1, 2);
            }
            if (to == c.Level || !Fast.Shown(l[to].R, l[to].P)) return;
            try
            {
                if (c.Woken != null) c.Woken.updateWhenOffscreen = false; c.Woken = null;
                var n = l[to]; c.R = n.R; c.P = n.P; c.M = n.M; c.MP = n.MP; c.Level = to;
                var s = n.R.TryCast<SkinnedMeshRenderer>(); if (s != null && !s.updateWhenOffscreen) { s.updateWhenOffscreen = true; c.Woken = s; }
                CastVersion++; // the flashlight's list has to be written again
            }
            catch { c.Levels = null; }
        }
        private static void Let(List<Caster> list)
        {
            foreach (var c in list) { try { if (c.Woken != null) c.Woken.updateWhenOffscreen = false; } catch { } }
            list.Clear(); CastVersion++;
        }
        // Shadows switched off: nothing of ours stays behind.
        private static void LetAll()
        {
            if (!_mapMode || (_bodyCasts.Count == 0 && _groups.Count == 0)) return;
            Let(_bodyCasts); _avatarId = 0; ClearOthers(); _nextOthers = 0f;
        }

        // Studio: you are kept out of the picture, so your shadow is too.
        private static bool _hideBody;
        public static bool HideBody { get => _hideBody; set { if (_hideBody == value) return; _hideBody = value; CastVersion++; } }

        // Conservative shadow-volume frustum check for offscreen NPCs/props: if neither the caster nor its 14m sun shadow
        // can enter any active camera's padded frustum (and no lamp/flashlight is active), skip drawing it into the sun map
        // and let offscreen skinned NPC meshes sleep (cutting Adreno compute skinning + shadow binning with zero visual change).
        private static readonly Vector4[] _frustum = new Vector4[12];
        private static int _frustumCams;
        private static Vector3 _sunExt;
        private static bool _frustumReady, _lampNow;

        public static void SetFrustum(Camera head, Camera lens, Vector3 sunDir, bool lampOn)
        {
            _lampNow = lampOn;
            _frustumCams = 0;
            _frustumReady = false;
            if (head == null || lampOn) return;
            _sunExt = sunDir * 14f;
            try
            {
                AddFrustum(head, 0);
                _frustumCams = 1;
                if (CameraOpen && lens != null && lens.enabled) { AddFrustum(lens, 6); _frustumCams = 2; }
                _frustumReady = true;
            }
            catch { _frustumReady = false; }
        }
        private static void AddFrustum(Camera cam, int dst)
        {
            var m = cam.projectionMatrix * cam.worldToCameraMatrix;
            // 6 Gribb-Hartmann planes (normal pointing inward), normalized so .w is signed distance in metres.
            SetPlane(dst + 0, m.m30 + m.m00, m.m31 + m.m01, m.m32 + m.m02, m.m33 + m.m03); // Left
            SetPlane(dst + 1, m.m30 - m.m00, m.m31 - m.m01, m.m32 - m.m02, m.m33 - m.m03); // Right
            SetPlane(dst + 2, m.m30 + m.m10, m.m31 + m.m11, m.m32 + m.m12, m.m33 + m.m13); // Bottom
            SetPlane(dst + 3, m.m30 - m.m10, m.m31 - m.m11, m.m32 - m.m12, m.m33 - m.m13); // Top
            SetPlane(dst + 4, m.m30 + m.m20, m.m31 + m.m21, m.m32 + m.m22, m.m33 + m.m23); // Near
            SetPlane(dst + 5, m.m30 - m.m20, m.m31 - m.m21, m.m32 - m.m22, m.m33 - m.m23); // Far
        }
        private static void SetPlane(int i, float a, float b, float c, float d)
        {
            float len = (float)Math.Sqrt(a * a + b * b + c * c);
            if (len > 1e-6f) { float inv = 1f / len; _frustum[i] = new Vector4(a * inv, b * inv, c * inv, d * inv); }
            else _frustum[i] = new Vector4(0f, 1f, 0f, 1e6f);
        }
        private static bool ShadowVisible(in Fast.Box b, float pad)
        {
            if (!_frustumReady) return true;
            if (!(b.EX < 1e4f && b.EY < 1e4f && b.EZ < 1e4f)) return true; // broken bounds: never cull
            // Swept AABB covering both the caster box and its 14 m sun-extruded shadow, padded generously for stereo IPD + wide VR FOV.
            float sx = _sunExt.x, sy = _sunExt.y, sz = _sunExt.z;
            float cx = b.X + sx * 0.5f, cy = b.Y + sy * 0.5f, cz = b.Z + sz * 0.5f;
            float ex = b.EX + Math.Abs(sx) * 0.5f + pad, ey = b.EY + Math.Abs(sy) * 0.5f + pad, ez = b.EZ + Math.Abs(sz) * 0.5f + pad;
            for (int c = 0; c < _frustumCams; c++)
            {
                int off = c * 6;
                bool inside = true;
                for (int p = 0; p < 6; p++)
                {
                    var pl = _frustum[off + p];
                    float dist = pl.x * cx + pl.y * cy + pl.z * cz + pl.w;
                    float r = Math.Abs(pl.x) * ex + Math.Abs(pl.y) * ey + Math.Abs(pl.z) * ez;
                    if (dist + r < 0f) { inside = false; break; }
                }
                if (inside) return true;
            }
            return false;
        }

        // Everything that is there right now, for the map that is drawn every frame.
        public static void PickCasts(Vector3 head)
        {
            float now = Time.unscaledTime;
            foreach (var g in _groups) foreach (var c in g.Casts) if (c.Levels != null) Follow(c, head);
            if (!_hideBody) { Pick(_bodyCasts, true, false, now); Pick(_heldCasts, false, false, now); }
            foreach (var g in _groups) Pick(g.Casts, false, true, now);
        }
        private static void Pick(List<Caster> list, bool hiddenToo, bool canSleep, float now)
        {
            foreach (var c in list)
            {
                if (!(hiddenToo ? Fast.Here(c.R, c.P) : Fast.Shown(c.R, c.P))) continue;
                if (canSleep && _frustumReady && !Fast.Seen(c.R, c.P))
                {
                    var b = Fast.Bounds(c.R, c.P);
                    bool vis = ShadowVisible(b, c.Room + 2.0f);
                    if (vis)
                    {
                        c.SleepAt = now + 0.3f;
                        if (c.Woken != null && c.Asleep) { c.Asleep = false; try { c.Woken.updateWhenOffscreen = true; } catch { } }
                        ShadowAtlas.Add(c, b);
                        continue;
                    }
                    else if (now >= c.SleepAt)
                    {
                        if (c.Woken != null && !c.Asleep) { c.Asleep = true; try { c.Woken.updateWhenOffscreen = false; } catch { } }
                        continue; // shadow cannot enter any active camera frustum
                    }
                    ShadowAtlas.Add(c, b);
                    continue;
                }
                else if (c.Woken != null && c.Asleep)
                {
                    c.Asleep = false; c.SleepAt = now + 0.3f;
                    try { c.Woken.updateWhenOffscreen = true; } catch { }
                }
                ShadowAtlas.Add(c);
            }
        }
        public static bool NpcsCast() => _groups.Exists(g => g.Npc);
        public static void DrawCasts(CommandBuffer cb, Transform skip, bool npcs)
        {
            // Your body counts even while a camera has your head or body hidden: that is only for that camera's picture.
            if (!npcs && !_hideBody) { Draw(cb, _bodyCasts, true); Draw(cb, _heldCasts); }
            foreach (var g in _groups) if (g.Npc == npcs) if (skip == null || g.Root == null || (g.Root != skip && !skip.IsChildOf(g.Root))) Draw(cb, g.Casts);
        }
        private static void Draw(CommandBuffer cb, List<Caster> list, bool hiddenToo = false)
        {
            IntPtr to = Fast.Of(cb);
            foreach (var c in list)
            {
                if (hiddenToo ? Fast.Here(c.R, c.P) : Fast.Shown(c.R, c.P)) ShadowAtlas.Draw(cb, to, c);
            }
        }
        private static GameObject Part(string name, Transform parent, Mesh mesh, int subs, Material mat, Material none)
        {
            var go = new GameObject(name);
            bool ours = parent != null && _root != null && parent.IsChildOf(_root.transform);
            if (ours) go.transform.SetParent(parent, false);
            else
            {
                go.transform.SetParent(_root != null ? _root.transform : null, false);
                _follow.Add((go.transform, parent));
                Follow(go.transform, parent);
            }
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var copy = go.AddComponent<MeshRenderer>();
            Shade(copy, subs, mat, none);
            Plain(copy);
            return go;
        }

        private static void Follow(Transform copy, Transform src)
        {
            if (copy == null || src == null) return;
            copy.SetPositionAndRotation(src.position, src.rotation);
            copy.localScale = src.lossyScale;
        }

        private static void SyncFollowers()
        {
            for (int i = _follow.Count - 1; i >= 0; i--)
            {
                var (c, s) = _follow[i];
                if (c == null) { _follow.RemoveAt(i); continue; }
                if (s == null) { _follow.RemoveAt(i); if (c.gameObject.activeSelf) c.gameObject.SetActive(false); continue; }
                if (!c.gameObject.activeSelf) continue;
                Follow(c, s);
            }
        }

        private static void Items()
        {
            _roots.Clear();
            for (int h = 1; h <= 2; h++)
            {
                GameObject go = null;
                try { go = Held != null ? Held(h) : null; } catch { }
                if (go == null) continue;
                Transform root = null;
                try { root = ItemRoot != null ? ItemRoot(go) : null; } catch { }
                root ??= go.transform;
                if (CameraProp != null && (root == CameraProp || root.IsChildOf(CameraProp) || CameraProp.IsChildOf(root))) continue; // held camera: no shadow on its own handle/screen
                if (!_roots.Contains(root)) _roots.Add(root);
            }
            int key = 17;
            foreach (var r in _roots) key = key * 31 + r.GetInstanceID();
            if (key == _itemsKey) return;
            _itemsKey = key;
            foreach (var g in _parts) if (g != null) UnityEngine.Object.Destroy(g);
            foreach (var g in _partsWall) if (g != null) UnityEngine.Object.Destroy(g);
            _parts.Clear(); _partsLens.Clear(); _partsWall.Clear(); _partsWallLens.Clear(); _found.Clear(); _lensLayer = -2; _layer = -1; _heldGroups.Clear(); _heldCasts.Clear(); CastVersion++;
            foreach (var root in _roots) _heldGroups.Add(new Group { Root = root });
            foreach (var root in _roots)
                foreach (var mr in root.GetComponentsInChildren<MeshRenderer>(false))
                {
                    if (mr == null || !mr.enabled) continue;
                    if (mr.gameObject.name.StartsWith("QuestShade", StringComparison.Ordinal)) continue;
                    var mf = mr.GetComponent<MeshFilter>();
                    var mesh = mf != null ? mf.sharedMesh : null;
                    if (mesh == null) continue;
                    var e = mr.bounds.extents;
                    if (Math.Min(e.x, Math.Min(e.y, e.z)) < 0.0015f) continue;
                    _found.Add((mr, mesh, e.x * e.y * e.z));
                }
            // Guns and gadgets that bend are made differently, and never had a shadow in your hand.
            if (_mapMode) foreach (var root in _roots)
                foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                {
                    if (smr == null || !smr.enabled || smr.sharedMesh == null || _heldCasts.Count >= 12) continue;
                    if (smr.gameObject.name.StartsWith("QuestShade", StringComparison.Ordinal) || LowDetail(smr.transform)) continue;
                    int subs = smr.sharedMesh.subMeshCount;
                    if (ReadSolid(smr, subs, true, 2900)) { var hc = MakeCast(smr, subs); hc.Room = 0.25f; _heldCasts.Add(hc); }
                }
            _found.Sort((x, y) => y.size.CompareTo(x.size));
            for (int i = 0; i < _found.Count && _parts.Count + _heldCasts.Count < MaxParts; i++)
            {
                var (mr, mesh, _) = _found[i];
                int subs = mesh.subMeshCount;
                if (!ReadSolid(mr, subs, _mapMode, 2900)) continue;
                if (_mapMode) { _heldCasts.Add(MakeCast(mr, subs)); continue; }
                var go = Part(PartName, mr.transform, mesh, subs, _shade, _none);
                go.SetActive(_partsOn);
                _parts.Add(go);
                var lens = Part(PartName + "Lens", go.transform, mesh, subs, _shadeLens, _noneLens);
                lens.SetActive(false);
                _partsLens.Add(lens);
                var wallGo = Part(PartName + "Wall", mr.transform, mesh, subs, _shade, _none);
                var wallLens = Part(PartName + "WallLens", wallGo.transform, mesh, subs, _shadeLens, _noneLens);
                wallLens.SetActive(false);
                wallGo.SetActive(false);
                _partsWall.Add(wallGo); _partsWallLens.Add(wallLens);
                Group grp = null;
                foreach (var hg in _heldGroups) if (mr.transform.IsChildOf(hg.Root)) { grp = hg; break; }
                if (grp != null)
                {
                    grp.Src ??= mr;
                    grp.Copies.Add(go.GetComponent<Renderer>()); grp.Copies.Add(lens.GetComponent<Renderer>());
                    grp.WallCopies.Add(wallGo.GetComponent<Renderer>()); grp.WallCopies.Add(wallLens.GetComponent<Renderer>());
                }
            }
            _found.Clear();
        }


        // ---- NPCs, spawned props and loose physics props near the player ----
        // Kept cheap on purpose: a local overlap check instead of scanning every object in the level, one shadow copy
        // (plus its camera copy) per mesh, and only a couple of objects re-cast onto their floor each frame.
        private const int MaxPlayerMeshes = 48, PlacePerFrame = 2;
        // Drawn straight from the game's own objects these are cheap; when the game can't keep up there are fewer of them.
        private static int MaxOthers => !_mapMode ? 10 : Perf.Level >= 1 ? 12 : 30;
        private static int MaxOtherMeshes => !_mapMode ? 24 : Perf.Level >= 1 ? 40 : 110;
        private static int MaxOtherSkins => _mapMode ? 24 : 6;
        private static int MaxNpcs => Perf.Level >= 1 ? 3 : 6;
        private static int MaxPlayers => Perf.Level >= 1 ? 3 : 6;
        private const float OthersReach = 13f;
        private static readonly Dictionary<int, bool> _isNpc = new Dictionary<int, bool>();
        private static bool IsNpc(Transform root, int id)
        {
            if (_isNpc.TryGetValue(id, out var v)) return v;
            if (_isNpc.Count > 2000) _isNpc.Clear();
            try { v = root.GetComponentInChildren<Il2CppSLZ.Marrow.AI.AIBrain>() != null; } catch { v = false; }
            if (v) { Npcs.RemoveAll(t => t == null); if (!Npcs.Exists(t => t.GetInstanceID() == id)) Npcs.Add(root); }
            return _isNpc[id] = v;
        }
        // For the 3D data that goes with DLSS 5 clips: what was found near you last time, closest first. avatar is only there for other players.
        public static void Around(List<(Transform root, Transform avatar)> to, int most)
        {
            if (Time.unscaledTime > _nextOthers + 3f) return; // shadows are off: this list is old
            foreach (var e in _near) if (to.Count < most && e.t != null) to.Add((e.t, e.body));
        }
        // Every NPC that came near you; the nullbody glow looks here first instead of searching the whole game.
        internal static readonly List<Transform> Npcs = new List<Transform>();
        private static readonly List<GameObject> _others = new List<GameObject>(), _othersLens = new List<GameObject>();
        private static readonly List<(Transform t, float d, int id, Transform body)> _near = new List<(Transform, float, int, Transform)>();
        private static readonly HashSet<int> _seenRoots = new HashSet<int>();
        private static int _othersKey, _placeNext;
        private static float _othersRebuildAt;
        private static float _nextOthers;
        private static bool _othersOn;
        private static Vector3 _placedDir;
        private sealed class Group
        {
            public Transform Root; public Renderer Src; public int RootId, Meshes, Skins; public bool Player, Npc;
            public readonly List<GameObject> Objs = new List<GameObject>(); public readonly List<Caster> Casts = new List<Caster>();
            public readonly List<Renderer> Copies = new List<Renderer>(), WallCopies = new List<Renderer>();
            public bool Placed, WallPlaced; public Vector3 P, N, WP, WN;
        }
        private static readonly List<Group> _groups = new List<Group>();
        private static readonly List<Group> _heldGroups = new List<Group>();
        // Physics results come from the allocating calls (OverlapSphere / RaycastAll): the NonAlloc versions either
        // return an empty copy (plain C# arrays) or crash the game (Il2Cpp arrays made at load time) in BONELAB.
        private static MaterialPropertyBlock _mpb;

        public delegate bool OtherPlayerFn(Rigidbody rb, out Transform chest, out Transform avatar);
        public static OtherPlayerFn OtherPlayer;
        public static bool PlayersOn;
        public static Action<List<(Transform chest, Transform avatar)>> Recorded; // the Timeline mod's recorded characters
        private static readonly List<(Transform chest, Transform avatar)> _recorded = new List<(Transform, Transform)>();
        private static int _playerLogs, _npcLogs;

        private static void ClearOthers()
        {
            foreach (var g in _groups) { foreach (var o in g.Objs) if (o != null) UnityEngine.Object.Destroy(o); Let(g.Casts); }
            foreach (var g in _others) if (g != null) UnityEngine.Object.Destroy(g);
            foreach (var g in _othersLens) if (g != null) UnityEngine.Object.Destroy(g);
            _others.Clear(); _othersLens.Clear(); _othersKey = 0; _groups.Clear(); _placeNext = 0; _skipRoots.Clear(); _scan = null; CastVersion++;
        }

        private static readonly HashSet<int> _seenBodies = new HashSet<int>(), _keepRoots = new HashSet<int>(), _skipRoots = new HashSet<int>();
        private static readonly Dictionary<int, Transform> _bodyRoot = new Dictionary<int, Transform>(); private static int _scanMask;
        private static bool _othersTraced;
        private static int _scanLogs;
        private static int MaxRootRenderers => _mapMode ? 60 : 24;

        // Breadcrumbs for the first scans only, so a crash in here points at the exact step next launch.
        private static void T(string s) { if (_othersTraced) return; Mod.Log.Msg("Shadows step: " + s); try { System.IO.File.WriteAllText(StepFile, s); } catch { } }

        // Looking at every collider around you took 15-25 ms in one go, every second and a half: a stutter you could feel. Now it is a little
        // per frame, and what a collider belongs to is remembered (most are walls, which never matter).
        private static System.Collections.IEnumerator _scan;
        private const int CollidersPerFrame = 60;
        private static readonly Dictionary<int, int> _colBody = new Dictionary<int, int>(); // collider -> its body (0 = none)
        private static readonly HashSet<int> _mineBodies = new HashSet<int>();
        private static readonly Dictionary<int, (Transform chest, Transform avatar)> _bodyPlayer = new Dictionary<int, (Transform, Transform)>();
        private static float _forgetAt, _forgetWallsAt; private static readonly List<int> _loose = new List<int>(); // colliders that do have a body

        private static System.Collections.IEnumerator Others(Transform av, Vector3 at)
        {
            // Walls stay walls: asking every one of them again each half minute was most of the work in here, and in a big map it never ended.
            if (Time.unscaledTime >= _forgetWallsAt || _colBody.Count > 60000) { _forgetWallsAt = Time.unscaledTime + 180f; _colBody.Clear(); }
            if (Time.unscaledTime >= _forgetAt) { _forgetAt = Time.unscaledTime + 30f; if (_loose.Count > 0) { foreach (int k in _loose) _colBody.Remove(k); _loose.Clear(); } _mineBodies.Clear(); _bodyPlayer.Clear(); _skipRoots.Clear(); _isNpc.Clear(); }
            _near.Clear(); _seenRoots.Clear(); _seenBodies.Clear();
            Transform rig = RigRoot(av);
            T("npcs: overlap");
            // Every layer: the "player layers" mask also held the prop layers, so props were never found. You are skipped by the rig check.
            // Never a level layer ("Static"): walls and floors are thousands of colliders and none of them moves.
            if (_scanMask == 0) { int sl = LayerMask.NameToLayer("Static"); _scanMask = ~(1 << 2) & (sl > 0 ? ~(1 << sl) : ~0); }
            var _cols = Physics.OverlapSphere(at, OthersReach, _scanMask, QueryTriggerInteraction.Ignore); int n = _cols != null ? _cols.Length : 0;
            T("npcs: sort " + n);
            int noBody = 0, dup = 0, mine = 0, held = 0, per = Perf.Level >= 1 ? 30 : CollidersPerFrame;
            yield return null;
            for (int i = 0; i < n; i++)
            {
                if (i % per == per - 1) { yield return null; if (av == null || rig == null) yield break; }
                IntPtr cp = Fast.On ? Fast.At(_cols, i) : IntPtr.Zero;
                Collider col = null;
                if (Fast.On ? !Fast.Alive(cp) : (col = _cols[i]) == null) continue;
                int colId = Fast.Id(col, cp);
                Rigidbody rb = null;
                if (!_colBody.TryGetValue(colId, out int rbId))
                {
                    col ??= _cols[i]; rb = col.attachedRigidbody;
                    Transform asleep = null;
                    // The game takes the body off things that lie still or are put away: they looked like a piece of wall and lost their shadow.
                    if (rb == null && _mapMode) { var me = col.GetComponentInParent<Il2CppSLZ.Marrow.Interaction.MarrowEntity>(); if (me != null) asleep = me.transform; }
                    _colBody[colId] = rbId = rb != null ? rb.GetInstanceID() : asleep != null ? asleep.GetInstanceID() : 0; if (rbId != 0) _loose.Add(colId);
                    if (asleep != null && (WallShadows.InRig == null || !WallShadows.InRig(asleep))) { if (_bodyRoot.Count > 4000) _bodyRoot.Clear(); _bodyRoot[rbId] = asleep; }
                }
                if (rbId == 0) { noBody++; continue; } // static level geometry has no body: skip it
                if (_mineBodies.Contains(rbId)) { mine++; continue; }
                if (!_seenBodies.Add(rbId)) { dup++; continue; }
                // What a body belongs to doesn't change, and finding it out is the slow part: remember it.
                if (_bodyRoot.TryGetValue(rbId, out var known) && known != null)
                {
                    int kid = known.GetInstanceID();
                    if (!_seenRoots.Add(kid)) { dup++; continue; }
                    if (known.IsChildOf(rig) || rig.IsChildOf(known)) { mine++; continue; }
                    bool inHand = CameraProp != null && (known == CameraProp || known.IsChildOf(CameraProp));
                    foreach (var r in _roots) if (known == r || known.IsChildOf(r) || r.IsChildOf(known)) { inHand = true; break; }
                    if (inHand) { held++; continue; }
                    _near.Add((known, (known.position - at).sqrMagnitude, kid, null));
                    continue;
                }
                if (_bodyPlayer.TryGetValue(rbId, out var pl) && pl.chest != null && pl.avatar != null && PlayersOn)
                {
                    if (pl.avatar.IsChildOf(rig)) { mine++; continue; }
                    int kid = pl.avatar.GetInstanceID();
                    if (!_seenRoots.Add(kid)) { dup++; continue; }
                    _near.Add((pl.chest, (pl.chest.position - at).sqrMagnitude, kid, pl.avatar));
                    continue;
                }
                col ??= _cols[i]; if (rb == null) rb = col.attachedRigidbody;
                if (rb == null) { _colBody.Remove(colId); continue; }
                // Another player (Fusion): their body is an avatar beside the physics rig, so it was never found and only
                // their holsters threw a shadow. Group everything under the avatar and measure from their chest.
                if (PlayersOn && OtherPlayer != null)
                {
                    Transform pc = null, pa = null; int pid = 0;
                    try { if (OtherPlayer(rb, out pc, out pa)) pid = pa.GetInstanceID(); } catch { pid = 0; }
                    if (pid != 0)
                    {
                        if (pc == null || pa.IsChildOf(rig)) { mine++; continue; }
                        _bodyPlayer[rbId] = (pc, pa);
                        if (!_seenRoots.Add(pid)) { dup++; continue; }
                        _near.Add((pc, (pc.position - at).sqrMagnitude, pid, pa));
                        continue;
                    }
                }
                // Group by the spawned/BONELAB object it belongs to. Kinematic bodies count too: NPCs are kinematic while
                // animated and sleeping props can be, and skipping them left nearly everything without a shadow.
                Transform root = null;
                var pool = rb.GetComponentInParent<Il2CppSLZ.Marrow.Pool.Poolee>();
                if (pool != null) root = pool.transform;
                else { var ent = rb.GetComponentInParent<Il2CppSLZ.Marrow.Interaction.MarrowEntity>(); root = ent != null ? ent.transform : rb.transform; }
                if (root != null && (WallShadows.InRig == null || !WallShadows.InRig(rb.transform))) { if (_bodyRoot.Count > 4000) _bodyRoot.Clear(); _bodyRoot[rbId] = root; }
                if (root == null || !_seenRoots.Add(root.GetInstanceID())) { dup++; continue; }
                if (root.name.StartsWith("QuestShade", StringComparison.Ordinal) || root.IsChildOf(rig) || rig.IsChildOf(root)) { mine++; if (root.IsChildOf(rig)) _mineBodies.Add(rbId); continue; }
                if (CameraProp != null && (root == CameraProp || root.IsChildOf(CameraProp))) { mine++; continue; }
                bool isHeld = false;
                foreach (var r in _roots) if (root == r || root.IsChildOf(r) || r.IsChildOf(root)) { isHeld = true; break; }
                if (isHeld) { held++; continue; }
                _near.Add((root, (root.position - at).sqrMagnitude, root.GetInstanceID(), null));
            }
            // Timeline's recorded characters have no body of their own to find: add them like other players.
            if (PlayersOn && Recorded != null)
            {
                try { Recorded(_recorded); } catch { _recorded.Clear(); }
                foreach (var (chest, avatar) in _recorded)
                {
                    if (avatar == null || chest == null || avatar.IsChildOf(rig)) continue;
                    int id = avatar.GetInstanceID();
                    if (_seenRoots.Add(id) && (chest.position - at).sqrMagnitude < (OthersReach + 3f) * (OthersReach + 3f)) _near.Add((chest, (chest.position - at).sqrMagnitude, id, avatar));
                }
            }
            if (_scanLogs < 4 && n > 0) { _scanLogs++; Mod.Log.Msg($"Shadows: scan {n} colliders -> {_near.Count} objects (no body {noBody}, same object {dup}, you {mine}, held {held})"); }
            _near.Sort((x, y) => x.d.CompareTo(y.d));
            // The nearest few props; NPCs and players always, however many crates are closer to you.
            { int kept = 0; for (int i = 0; i < _near.Count; i++) { var e = _near[i]; if (e.body != null || IsNpc(e.t, e.id) || kept++ < MaxOthers) continue; _near.RemoveAt(i--); } }
            // Incremental: keep copies for things still nearby, drop the ones that left, build only newcomers.
            _keepRoots.Clear();
            foreach (var e in _near) _keepRoots.Add(e.id);
            // Hysteresis: a prop that already has a shadow keeps it until it is 3 m past the search edge, so things near the edge
            // don't lose and regain their shadow every second as your head moves.
            float keepR = (OthersReach + 3f) * (OthersReach + 3f);
            if (Perf.Level == 0 || !_mapMode) foreach (var g in _groups) if (g.Root != null && g.Root.gameObject.activeInHierarchy && (g.Root.position - at).sqrMagnitude < keepR) _keepRoots.Add(g.RootId);
            bool changed = false;
            for (int i = _groups.Count - 1; i >= 0; i--)
            {
                var g = _groups[i];
                if (g.Root != null && g.Src != null && (!g.Player || PlayersOn) && _keepRoots.Contains(g.RootId)) continue;
                foreach (var o in g.Objs) { if (o == null) continue; _others.Remove(o); _othersLens.Remove(o); UnityEngine.Object.Destroy(o); }
                Let(g.Casts);
                _groups.RemoveAt(i); changed = true;
            }
            if (changed) { changed = false; _othersKey++; CastVersion++; _lensLayer = -2; _layer = -1; }
            // Players don't eat into the budget for NPCs and props: an avatar can easily be 40 meshes on its own.
            int meshes = 0, skins = 0, players = 0, npcs = 0;
            foreach (var g in _groups) { if (g.Player) { players++; continue; } if (g.Npc) { npcs++; continue; } meshes += g.Meshes; skins += g.Skins; }
            foreach (var (root, near, id, body) in _near)
            {
                bool npc = body == null && _mapMode && IsNpc(root, id);
                if (_mapMode && body == null && !npc && root != null && meshes >= MaxOtherMeshes && !_skipRoots.Contains(id) && !_groups.Exists(g => g.RootId == id))
                {
                    // Full: what is close to you goes before what is far away.
                    int far = -1; float fd = (float)Math.Sqrt(near) + 1.5f; fd *= fd;
                    for (int i = 0; i < _groups.Count; i++) { var g = _groups[i]; if (g.Player || g.Npc || g.Root == null) continue; float gd = (g.Root.position - at).sqrMagnitude; if (gd > fd) { fd = gd; far = i; } }
                    if (far >= 0)
                    {
                        var g = _groups[far]; meshes -= g.Meshes; skins -= g.Skins;
                        foreach (var o in g.Objs) if (o != null) { _others.Remove(o); UnityEngine.Object.Destroy(o); }
                        Let(g.Casts); _groups.RemoveAt(far); _othersKey++;
                    }
                }
                if (body != null ? players >= MaxPlayers : npc ? npcs >= MaxNpcs : meshes >= MaxOtherMeshes) continue;
                if (_skipRoots.Contains(id)) continue;
                bool have = false;
                foreach (var g in _groups) if (g.RootId == id) { have = true; break; }
                if (have) continue;
                // One new thing per frame.
                yield return null;
                if (root == null || (body != null && !PlayersOn)) continue;
                T("npcs: build " + root.name);
                var grp = new Group { Root = root, RootId = id, Player = body != null, Npc = npc };
                var from = body != null ? body : root;
                if (_mapMode && body == null && !npc) Lamps.AddProp(root);
                int meshes0 = meshes, skins0 = skins;
                var smrs = from.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                var mrs = from.GetComponentsInChildren<MeshRenderer>(false);
                bool big = body == null && !npc && smrs.Length + mrs.Length > MaxRootRenderers;
                if (big && (!_mapMode || smrs.Length + mrs.Length > 600)) { _skipRoots.Add(id); continue; } // a whole building or level chunk, not a prop
                List<SkinnedMeshRenderer> all = null;
                foreach (var smr in smrs)
                {
                    if (body != null || npc ? grp.Meshes >= MaxPlayerMeshes : meshes >= MaxOtherMeshes || skins >= MaxOtherSkins) break;
                    if (smr == null || !smr.enabled || smr.sharedMesh == null || LowDetail(smr.transform)) continue;
                    var mesh = smr.sharedMesh; int subs = mesh.subMeshCount;
                    if (!ReadSolid(smr, subs, true)) continue;
                    if (_mapMode) { grp.Src ??= smr; AddBody(grp.Casts, "NpcSkin", smr, mesh, subs, grp.Objs); if (npc) AddLevels(grp.Casts[grp.Casts.Count - 1], smr, all ??= new List<SkinnedMeshRenderer>(smrs)); grp.Meshes++; grp.Skins++; meshes++; skins++; continue; }
                    var go = Skin("NpcSkin", smr, mesh, subs, _shade, _none).gameObject;
                    grp.Src ??= smr; grp.Copies.Add(go.GetComponent<Renderer>());
                    grp.Objs.Add(go); grp.Meshes++; grp.Skins++;
                    _others.Add(go); meshes++; skins++;
                    var lens = Skin("NpcSkinLens", smr, mesh, subs, _shadeLens, _noneLens).gameObject;
                    lens.SetActive(false);
                    grp.Copies.Add(lens.GetComponent<Renderer>()); grp.Objs.Add(lens); _othersLens.Add(lens);
                }
                foreach (var mr in mrs)
                {
                    if (body != null || npc ? grp.Meshes >= MaxPlayerMeshes : meshes >= MaxOtherMeshes) break;
                    if (mr == null || !mr.enabled || LowDetail(mr.transform) || mr.gameObject.name.StartsWith("QuestShade", StringComparison.Ordinal)) continue;
                    var mf = mr.GetComponent<MeshFilter>();
                    var mesh = mf != null ? mf.sharedMesh : null;
                    if (mesh == null) continue;
                    var ext = mr.bounds.extents;
                    float most = Math.Max(ext.x, Math.Max(ext.y, ext.z));
                    if (Math.Min(ext.x, Math.Min(ext.y, ext.z)) < 0.0015f || most > (_mapMode ? 8f : 6f)) continue;
                    if (big && (most < 0.25f || grp.Meshes >= 40)) continue; // a car or machine made of hundreds of bits: its large parts
                    int subs = mesh.subMeshCount;
                    if (!ReadSolid(mr, subs, _mapMode, 2900)) continue;
                    if (_mapMode) { grp.Src ??= mr; grp.Casts.Add(MakeCast(mr, subs)); grp.Meshes++; meshes++; continue; }
                    var go = Part(PartName, mr.transform, mesh, subs, _shade, _none);
                    go.SetActive(_othersOn);
                    grp.Src ??= mr; grp.Copies.Add(go.GetComponent<Renderer>());
                    grp.Objs.Add(go); grp.Meshes++;
                    _others.Add(go); meshes++;
                    if (_mapMode) continue;
                    var lens = Part(PartName + "Lens", go.transform, mesh, subs, _shadeLens, _noneLens);
                    lens.SetActive(false);
                    grp.Copies.Add(lens.GetComponent<Renderer>()); grp.Objs.Add(lens); _othersLens.Add(lens);
                }
                foreach (var c in grp.Casts) c.Npc = npc;
                if (npc) { meshes = meshes0; skins = skins0; npcs++; if (_npcLogs < 3 && grp.Casts.Count > 0) { _npcLogs++; Mod.Log.Msg($"Shadows: NPC '{root.name}' casts a shadow ({grp.Meshes} meshes)"); } }
                if (body != null)
                {
                    meshes = meshes0; skins = skins0;
                    if (grp.Copies.Count + grp.Casts.Count > 0) { players++; if (_playerLogs < 3) { _playerLogs++; Mod.Log.Msg($"Shadows: another player casts a shadow ({grp.Meshes} meshes)"); } }
                }
                if (grp.Copies.Count + grp.Casts.Count > 0) { foreach (var r in grp.Copies) if (r != null) r.enabled = false; _groups.Add(grp); _othersKey++; CastVersion++; _lensLayer = -2; _layer = -1; }
                else _skipRoots.Add(id);
            }
            if (!_othersTraced) { _othersTraced = true; Mod.Log.Msg($"Shadows: {_groups.Count} nearby NPC/prop(s) cast shadows ({meshes} meshes)"); }
        }

        // The player's rig root (the RigManager object). Climbing a fixed number of levels could overshoot into a parent
        // shared by the whole level, which made every prop count as "part of the player" and get skipped.
        private static Transform RigRoot(Transform av)
        {
            try { var pr = PlayerRoot != null ? PlayerRoot() : null; if (pr != null) return pr; } catch { }
            var t = av;
            for (int i = 0; i < 10 && t != null; i++)
            {
                if (t.name.IndexOf("RigManager", StringComparison.OrdinalIgnoreCase) >= 0) return t;
                t = t.parent;
            }
            return av.parent != null ? av.parent : av;
        }
        // A lower-detail version of something that is also there in better detail. Quest levels and NPCs often only have the LOD1 or LOD2
        // one: going by the name alone left all of those without a shadow. The best one is often just called "body", next to "body_LOD1" or
        // "body_LOD01": those were not recognized, so an NPC was drawn twice, a gun four times and a car seven times into every shadow map.
        internal static bool LowDetail(Transform t)
        {
            string n = t.name;
            if (!LodOf(n, out int at, out int from, out int to, out int level) || level == 0) return false;
            var p = t.parent; if (p == null) return false;
            string head = n.Substring(0, at), rest = n.Substring(to), plain = head.TrimEnd('_', ' ', '-', '.') + rest;
            if (plain.Length > 0 && plain != rest && Drawn(p, plain)) return true;
            string mid = n.Substring(at, from - at), digits = new string('0', to - from);
            for (int d = 0; d < level; d++) if (Drawn(p, head + mid + d.ToString(digits) + rest)) return true;
            return false;
        }
        private static bool Drawn(Transform parent, string name)
        {
            if (name.IndexOf('/') >= 0) return false; // (that would be a path)
            if (Seen(parent.Find(name)) || (parent.name == name && Seen(parent))) return true; // next to it, or it hangs below the good one
            // NPCs and cars often keep each level of detail in a folder of its own: "LOD0/body" and "LOD1/body_LOD1".
            var up = parent.parent; if (up == null) return false;
            if (Seen(up.Find(name))) return true;
            int n = up.childCount; if (n > 24) return false;
            for (int i = 0; i < n; i++) { var c = up.GetChild(i); if (c != null && c.Pointer != parent.Pointer && Seen(c.Find(name))) return true; }
            return false;
        }
        private static bool Seen(Transform t)
        {
            if (t == null || !t.gameObject.activeInHierarchy) return false;
            var r = t.GetComponent<Renderer>(); return r != null && r.enabled;
        }
        // "axle_LOD03 (1)": at = where LOD starts, from and to = its number. Going by the name, because reading LODGroup data is fragile here.
        internal static bool LodOf(string name, out int at, out int from, out int to, out int level)
        {
            from = to = level = 0; at = name.LastIndexOf("LOD", StringComparison.OrdinalIgnoreCase);
            if (at < 0) return false;
            from = at + 3; if (from < name.Length && (name[from] == '_' || name[from] == ' ' || name[from] == '-')) from++;
            to = from; while (to < name.Length && to - from < 3 && name[to] >= '0' && name[to] <= '9') level = level * 10 + name[to++] - '0';
            return to > from;
        }

        private static bool BadFloorHit(RaycastHit hit)
        {
            var col = hit.collider;
            if (col == null) return true;
            var go = col.gameObject;
            if (go == null) return true;
            // Only skip obvious non-floors. The old "see-through material" test (which also looked at parent objects)
            // threw out floors like Void G114's grid, so shadows never found the ground.
            if (col.GetComponent<SpriteRenderer>() != null) return true;
            if (go.name.IndexOf("decal", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        // Finds the floor (and a wall, if wanted) under an object along the light, ignoring the object itself.
        private static void Cast(Group g, Vector3 d, Transform skip, bool wantWall, out bool floor, out RaycastHit fh, out bool wall, out RaycastHit wh)
        {
            floor = wall = false; fh = wh = default;
            var _hits = Physics.RaycastAll(g.Src.bounds.center, d, 20f, _maskAll, QueryTriggerInteraction.Ignore); int n = _hits != null ? _hits.Length : 0;
            for (int i = 0; i < n; i++)
            {
                var h = _hits[i]; var col = h.collider;
                if (col == null) continue;
                var t = col.transform;
                if (t.IsChildOf(g.Root) || (skip != null && t.IsChildOf(skip)) || BadFloorHit(h)) continue;
                if (h.normal.y > 0.5f) { if (Vector3.Dot(d, h.normal) < -0.1f && (!floor || h.distance < fh.distance)) { fh = h; floor = true; } }
                else if (wantWall && Mathf.Abs(h.normal.y) < 0.5f && Vector3.Dot(d, h.normal) < -0.35f && h.distance <= 12f && (!wall || h.distance < wh.distance)) { wh = h; wall = true; }
            }
        }

        private static void Apply(List<Renderer> copies, bool on, Vector3 p, Vector3 nrm, Vector3 d)
        {
            if (on)
            {
                _mpb.Clear();
                _mpb.SetVector(PointId, new Vector4(p.x, p.y, p.z, 0f));
                _mpb.SetVector(NormalId, new Vector4(nrm.x, nrm.y, nrm.z, Lift));
                _mpb.SetVector(DirId, new Vector4(d.x, d.y, d.z, 0f));
            }
            foreach (var r in copies)
            {
                if (r == null) continue;
                if (r.enabled != on) r.enabled = on;
                if (on) r.SetPropertyBlock(_mpb);
            }
        }

        private static bool Moved(Vector3 a, Vector3 b) => (a - b).sqrMagnitude > 0.0004f;

        private static void PlaceOthers(Vector3 d)
        {
            if (_groups.Count == 0) return;
            _mpb ??= new MaterialPropertyBlock();
            bool dirChanged = Vector3.Dot(d, _placedDir) < 0.9999f;
            if (dirChanged) { _placedDir = d; foreach (var g in _groups) g.Placed = false; }
            // Groups that were never placed go first, then a couple per frame in rotation.
            int budget = PlacePerFrame;
            foreach (var g in _groups) if (!g.Placed && budget > 0 && g.Root != null && g.Src != null) { PlaceOne(g, d); budget--; }
            for (int k = 0; k < _groups.Count && budget > 0; k++)
            {
                _placeNext = (_placeNext + 1) % _groups.Count;
                var g = _groups[_placeNext];
                if (g.Root == null || g.Src == null) continue;
                PlaceOne(g, d); budget--;
            }
        }

        private static void PlaceOne(Group g, Vector3 d)
        {
            Cast(g, d, null, false, out bool floor, out var fh, out _, out _);
            if (!g.Placed || floor != g.Copies[0].enabled || (floor && (Moved(fh.point, g.P) || Moved(fh.normal, g.N))))
            {
                Apply(g.Copies, floor, fh.point, fh.normal, d);
                if (floor) { g.P = fh.point; g.N = fh.normal; }
            }
            g.Placed = true;
        }

        // Held items move fast, so they re-cast every frame (there are at most two).
        private static void PlaceHeld(Vector3 d, Transform av)
        {
            if (_heldGroups.Count == 0) return;
            _mpb ??= new MaterialPropertyBlock();
            foreach (var g in _heldGroups)
            {
                if (g.Root == null || g.Src == null || g.Copies.Count == 0) continue;
                Cast(g, d, av, true, out bool floor, out var fh, out bool wall, out var wh);
                Apply(g.Copies, floor, fh.point, fh.normal, d);
                Apply(g.WallCopies, wall, wh.point, wh.normal, d);
            }
        }

        private static void SetList(List<GameObject> list, bool on)
        {
            foreach (var g in list) if (g != null && g.activeSelf != on) g.SetActive(on);
        }

        private static void SetBlock(List<GameObject> list)
        {
            foreach (var g in list)
            {
                if (g == null) continue;
                var r = g.GetComponent<Renderer>();
                if (r != null) r.SetPropertyBlock(_mpb);
            }
        }

        private static void SetWallBlocks(Vector3 d)
        {
            if (!_wall) return;
            _mpb ??= new MaterialPropertyBlock();
            _mpb.Clear();
            _mpb.SetVector(PointId, new Vector4(_wallP.x, _wallP.y, _wallP.z, 0f));
            _mpb.SetVector(NormalId, new Vector4(_wallN.x, _wallN.y, _wallN.z, Lift));
            _mpb.SetVector(DirId, new Vector4(d.x, d.y, d.z, 0f));
            SetBlock(_skinsWall); SetBlock(_skinsWallLens);
        }


        // Says (at most every 5 s) why the shadow is hidden, so a missing shadow is never a mystery in the log.
        private static float _whyAt;
        private static void Why(string reason)
        {
            float now = Time.unscaledTime;
            if (now < _whyAt) return;
            _whyAt = now + 5f;
            Mod.Log.Msg("Shadows: hidden - " + reason);
        }

        private static string HitList(Vector3 origin, Vector3 d)
        {
            var _hits = Physics.RaycastAll(origin, d, Reach, _maskAll, QueryTriggerInteraction.Ignore); int n = _hits != null ? _hits.Length : 0;
            if (n == 0) return $"The ray hit nothing (mask {_maskAll:X}, dir {d.x:0.##},{d.y:0.##},{d.z:0.##}).";
            var sb = new System.Text.StringBuilder($"Ray hits ({n}): ");
            for (int i = 0; i < n && i < 6; i++)
            {
                var h = _hits[i];
                var c = h.collider;
                sb.Append(c != null ? c.name : "?").Append(" [layer ").Append(c != null ? c.gameObject.layer : -1)
                  .Append($", up {h.normal.y:0.##}, {h.distance:0.#} m{(BadFloorHit(h) ? ", skipped" : "")}]  ");
            }
            return sb.ToString();
        }


        // ---- Shadow-map mode: copies are drawn by the sun camera into QuestShade's shadow map instead of being flattened ----
        private static Material CasterMat()
        {
            var m = new Material(ShaderPack.ShadowCaster) { name = "QuestShade_ShadowCaster", hideFlags = HideFlags.HideAndDontSave };
            return m;
        }

        private static void SetLayer(List<GameObject> list, int layer)
        {
            foreach (var g in list) if (g != null && g.layer != layer) g.layer = layer;
        }

        private static void AlwaysSkin(List<GameObject> list)
        {
            foreach (var g in list)
            {
                if (g == null) continue;
                var s = g.GetComponent<SkinnedMeshRenderer>();
                if (s != null && !s.updateWhenOffscreen) s.updateWhenOffscreen = true;
            }
        }

        private static void RunMap(Config cfg, Camera head)
        {
            float now = Time.unscaledTime;
            if (now >= _sunAt) { if (_sun == null || !_sun.isActiveAndEnabled) FindSun(); _sunAt = now + (_sun == null ? 20f : 6f); }
            Vector3 dir = Slant;
            bool real = _sun != null && _sun.isActiveAndEnabled && _sun.intensity > 0.05f, guessed = false;
            if (real && _sun.transform.forward.y < -0.2f) dir = _sun.transform.forward;
            else if (cfg.GuessSun) { GuessSun(now); if (SunGuess.Found) { dir = SunGuess.Dir; guessed = true; } }
            _dir = Vector3.Slerp(_dir, dir, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 2f));

            int L = ShadowMap.Layer;
            // Setting layers / active / enabled on every copy every frame is hundreds of calls into the game that change
            // nothing. Only redo it when the set of copies changed (new avatar, held items, nearby props).
            int state = (((_skins.Count * 397 ^ _parts.Count) * 397 ^ _others.Count) * 397 ^ _othersKey) * 397 ^ _itemsKey ^ (_avatarId * 31);
            if (state != _mapState || !_othersOn)
            {
                _mapState = state;
                if (_sheet != null && _sheet.activeSelf) _sheet.SetActive(false);
                if (_sheetWall != null && _sheetWall.activeSelf) _sheetWall.SetActive(false);
                if (_sheetLens != null && _sheetLens.activeSelf) _sheetLens.SetActive(false);
                if (_sheetWallLens != null && _sheetWallLens.activeSelf) _sheetWallLens.SetActive(false);
                SetList(_skinsLens, false); SetList(_skinsWall, false); SetList(_skinsWallLens, false);
                SetList(_partsLens, false); SetList(_partsWall, false); SetList(_partsWallLens, false);
                SetList(_othersLens, false);
                SetLayer(_skins, L); SetLayer(_parts, L); SetLayer(_others, L);
                foreach (var g in _groups) { SetLayer(g.Objs, L); AlwaysSkin(g.Objs); }
                // Unity skips animating skinned meshes it thinks no camera sees, so shadows
                // only appeared after you looked down at your body. Always update the caster copies.
                AlwaysSkin(_skins); AlwaysSkin(_others);
                Show(true);
                SetList(_skins, true);
                foreach (var g in _groups) foreach (var r in g.Copies) if (r != null && !r.enabled) r.enabled = true;
                foreach (var g in _heldGroups) foreach (var r in g.Copies) if (r != null && !r.enabled) r.enabled = true;
            }

            Lamps.Tick(cfg, head.transform.position, _sun != null && _sun.isActiveAndEnabled ? _sun.intensity : 0f, Flashlights.AnyOn);
            if (cfg.WallShadows || cfg.LampLight || (cfg.FlashlightShadows && cfg.FlashlightWorldShadows)) WallShadows.Tick(head.transform.position, _dir, cfg.WallShadows && Lamps.K < 0.99f && (real || guessed), guessed); else WallShadows.Off();
            ShadowMap.Update(cfg, head, Lens, _dir, Mathf.Clamp01(cfg.ShadowDarkness) * 0.8f * (1f - Lamps.K));
            if (!_mapLogged) { _mapLogged = true; Mod.Log.Msg($"Shadows: shadow map casters: {_bodyCasts.Count} body, {_heldCasts.Count} held parts, {_groups.Count} NPCs/props"); }
        }

        // No sun in this map: work out where its light comes from. Again when a part of the level streams in.
        private static float _guessAt; private static int _guessScenes = -1; private static bool _guessFailed;
        private static void GuessSun(float now)
        {
            if (_guessFailed || now < _guessAt) return;
            int scenes = UnityEngine.SceneManagement.SceneManager.sceneCount;
            if (scenes == _guessScenes) { _guessAt = now + 2f; return; }
            bool first = _guessScenes < 0; _guessScenes = scenes; _guessAt = now + 5f;
            string was = SunGuess.From;
            try { SunGuess.Look(); } catch (Exception e) { _guessFailed = true; Mod.Log.Warning("Sun guess: turned off after an error (not a crash): " + e.Message); return; }
            if (first || SunGuess.From != was) Mod.Log.Msg(SunGuess.Found ? $"Sun: none in this map, guessed from {SunGuess.From} ({SunGuess.Dir.x:0.00}, {SunGuess.Dir.y:0.00}, {SunGuess.Dir.z:0.00})" : "Sun: none in this map and its lights don't agree on a direction, using the default position");
        }

        private static void FindSun()
        {
            Light best = null;
            try { best = RenderSettings.sun; } catch { }
            if (best == null || !best.isActiveAndEnabled)
            {
                best = null; float top = 0.05f;
                foreach (var l in UnityEngine.Object.FindObjectsOfType<Light>())
                    if (l != null && l.type == LightType.Directional && l.isActiveAndEnabled && l.intensity > top) { top = l.intensity; best = l; }
            }
            _sun = best;
        }

        private static void Run(Config cfg, Camera head)
        {
            float now = Time.unscaledTime, dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            Transform av = null;
            try { av = Avatar(); } catch { }
            if (av == null) { Show(false); return; }
            int avId = av.GetInstanceID();
            if (avId != _seenAvatar) { _seenAvatar = avId; _wait = Mathf.Max(_wait, now + 3f); }
            if (now < _wait) { Show(false); return; }
            if (!_mapDecided) { _mapDecided = true; _mapMode = cfg.ShadowMap && ShadowMap.Available; Mod.Log.Msg(_mapMode ? "Shadows: using the shadow map (floors, walls and objects)" : "Shadows: using flat shadows"); }
            S("setup"); Ensure();
            // An avatar keeps switching its meshes on and off for a while after it loads (and later too, with clothes or a detail level):
            // the first copy then misses most of the body. Look again every second and copy it anew when it changed.
            if (avId == _avatarId && now >= _bodyAt) { _bodyAt = now + (_bodyLogs > 4 ? 10f : 1f); int key = BodyKey(av); if (key != _bodyKey) { if (_bodyLogs++ < 5) Mod.Log.Msg("Shadows: your body's meshes changed, copying it again"); _avatarId = 0; } }
            if (avId != _avatarId) { S("copy body"); _bodyKey = BodyKey(av); _bodyAt = now + 1f; Build(av); }
            if (now >= _nextItems) { _nextItems = now + 0.25f; S("held items"); Items(); }
            if (_scan == null && now >= _nextOthers) { _nextOthers = now + (Perf.Level >= 2 ? 3f : Perf.Level == 1 ? 2.2f : 1.5f); S("npcs and props"); _scan = Others(av, head.transform.position); }
            if (_scan != null) { long t0 = Prof.Now; if (!_scan.MoveNext()) _scan = null; Prof.Add("(finding props)", t0); }
            // The risky part (copying meshes) is done. Mark it so a later crash elsewhere (e.g. a recording) is never blamed on shadows,
            // and stop rewriting the step file every frame while there's no floor to cast onto.
            if (!_stepsOk) { _stepsOk = true; try { System.IO.File.WriteAllText(StepFile, "ok"); } catch { } }
            SyncFollowers();
            if (_skins.Count + _bodyCasts.Count == 0) { Why("no body meshes to copy"); Show(false); return; }
            if (_mapMode) { RunMap(cfg, head); return; }

            S("sun");
            if (now >= _sunAt) { if (_sun == null || !_sun.isActiveAndEnabled) FindSun(); _sunAt = now + (_sun == null ? 20f : 6f); }
            Vector3 headAt = head.transform.position;
            Vector3 want = Slant; float wantK = 0.7f;
            if (_sun != null && _sun.isActiveAndEnabled && _sun.intensity > 0.05f)
            {
                var sd = _sun.transform.forward;
                if (sd.y < -0.2f)
                {
                    if (now >= _sunSeenAt) { _sunSeenAt = now + 0.2f; _sunSeen = !Physics.Raycast(headAt, -sd, 80f, _mask, QueryTriggerInteraction.Ignore); }
                    if (_sunSeen) { want = sd; wantK = 1f; }
                }
            }
            float target = 1f;
            if (Vector3.Angle(want, _dir) < 5f) { _dir = want; _k = wantK; }
            else { target = 0f; if (_fade <= 0.02f) { _dir = want; _k = wantK; _plane = false; } }
            _fade = Mathf.MoveTowards(_fade, target, dt * 5f);

            S("ground");
            Vector3 origin = headAt - Vector3.up * 0.75f;
            Vector3 d = _dir;
            bool hitAny = false, wallAny = false;
            RaycastHit hit = default, wallHit = default;
            var _hits = Physics.RaycastAll(origin, d, Reach, _mask, QueryTriggerInteraction.Ignore); int count = _hits != null ? _hits.Length : 0;
            for (int i = 0; i < count; i++)
            {
                if (BadFloorHit(_hits[i])) continue;
                if (_hits[i].normal.y > 0.5f)
                {
                    if (!hitAny || _hits[i].distance < hit.distance) { hit = _hits[i]; hitAny = true; }
                }
                else if (Mathf.Abs(_hits[i].normal.y) < 0.5f && Vector3.Dot(d, _hits[i].normal) < -0.35f && _hits[i].distance <= 12f)
                {
                    if (!wallAny || _hits[i].distance < wallHit.distance) { wallHit = _hits[i]; wallAny = true; }
                }
            }
            bool hadFloor = hitAny, hadWall = wallAny;
            if (!hitAny || !wallAny)
            {
                _hits = Physics.RaycastAll(origin, d, Reach, _maskAll, QueryTriggerInteraction.Ignore); count = _hits != null ? _hits.Length : 0;
                for (int i = 0; i < count; i++)
                {
                    if (BadFloorHit(_hits[i])) continue;
                    if (!hadFloor && _hits[i].normal.y > 0.5f)
                    {
                        if (!hitAny || _hits[i].distance < hit.distance) { hit = _hits[i]; hitAny = true; }
                    }
                    else if (!hadWall && Mathf.Abs(_hits[i].normal.y) < 0.5f && Vector3.Dot(d, _hits[i].normal) < -0.35f && _hits[i].distance <= 12f)
                    {
                        if (!wallAny || _hits[i].distance < wallHit.distance) { wallHit = _hits[i]; wallAny = true; }
                    }
                }
            }
            if (hitAny)
            {
                Vector3 hp = hit.point, hn = hit.normal;
                if (!_plane || Vector3.Dot(hn, _planeN) < 0.95f) { _planeP = hp; _planeN = hn; }
                else
                {
                    float k = 1f - Mathf.Exp(-dt * 20f);
                    _planeN = Vector3.Slerp(_planeN, hn, k).normalized;
                    _planeP = Vector3.Lerp(_planeP, hp, k);
                }
                _plane = true;
            }
            else _plane = false;
            if (wallAny)
            {
                Vector3 hp = wallHit.point, hn = wallHit.normal;
                if (!_wall || Vector3.Dot(hn, _wallN) < 0.95f) { _wallP = hp; _wallN = hn; }
                else
                {
                    float k = 1f - Mathf.Exp(-dt * 20f);
                    _wallN = Vector3.Slerp(_wallN, hn, k).normalized;
                    _wallP = Vector3.Lerp(_wallP, hp, k);
                }
                _wall = true;
            }
            else _wall = false;
            if (!_plane && !_wall) { if (Time.unscaledTime >= _whyAt) Why("no floor or wall found under you. " + HitList(origin, d)); Show(false); return; }

            Vector3 n = _plane ? _planeN : _wallN;
            float dn = Vector3.Dot(d, n);
            float dark = Mathf.Clamp01(cfg.ShadowDarkness) * _k * _fade * Mathf.Clamp01((-dn - 0.1f) / 0.2f);
            if (dark < 0.01f) { if (Time.unscaledTime >= _whyAt) Why($"too faint (darkness {cfg.ShadowDarkness:0.##}, light {_k:0.##}, fade {_fade:0.##}, angle {dn:0.##})"); Show(false); return; }

            S("place");
            if (_plane)
            {
                Shader.SetGlobalVector(PointId, new Vector4(_planeP.x, _planeP.y, _planeP.z, 0f));
                Shader.SetGlobalVector(NormalId, new Vector4(n.x, n.y, n.z, Lift));
                Shader.SetGlobalVector(DirId, new Vector4(d.x, d.y, d.z, 0f));
                var a = Vector3.Cross(n, Mathf.Abs(n.x) < 0.9f ? Vector3.right : Vector3.forward).normalized;
                var at = origin - d * (Vector3.Dot(origin - _planeP, n) / dn);
                _sheet.transform.SetPositionAndRotation(at, Quaternion.LookRotation(n, a));
                _sheet.transform.localScale = new Vector3(60f, 60f, 1f);
            }
            if (_sheet != null && _sheet.activeSelf != _plane) _sheet.SetActive(_plane);
            if (_wall)
            {
                var wa = Vector3.Cross(_wallN, Mathf.Abs(_wallN.x) < 0.9f ? Vector3.right : Vector3.forward).normalized;
                float wdn = Vector3.Dot(d, _wallN);
                var wat = origin - d * (Vector3.Dot(origin - _wallP, _wallN) / wdn);
                _sheetWall.transform.SetPositionAndRotation(wat, Quaternion.LookRotation(_wallN, wa));
                _sheetWall.transform.localScale = new Vector3(60f, 60f, 1f);
            }
            if (_sheetWall != null && _sheetWall.activeSelf != _wall) _sheetWall.SetActive(_wall);
            _shade.SetFloat(KId, dark); _shadeLens.SetFloat(KId, dark);
            foreach (var cm in _cutMats.Values) if (cm != null) cm.SetFloat(KId, dark);
            S("place npcs and props"); PlaceOthers(d); PlaceHeld(d, av);

            int layer = ExtrasLink.HeadsetLayer != null ? ExtrasLink.HeadsetLayer() : -1;
            if (layer < 0) layer = 0;
            if (layer != _layer)
            {
                _layer = layer;
                _sheet.layer = layer;
                if (_sheetWall != null) _sheetWall.layer = layer;
                foreach (var g in _skins) if (g != null) g.layer = layer;
                foreach (var g in _skinsWall) if (g != null) g.layer = layer;
                foreach (var g in _parts) if (g != null) g.layer = layer;
                foreach (var g in _partsWall) if (g != null) g.layer = layer;
                foreach (var g in _others) if (g != null) g.layer = layer;
            }
            int lensLayer = CameraOpen && ExtrasLink.LensLayer != null ? ExtrasLink.LensLayer() : -1;
            if (lensLayer != _lensLayer)
            {
                _lensLayer = lensLayer;
                bool on = lensLayer >= 0;
                if (_sheetLens != null) { if (on) _sheetLens.layer = lensLayer; _sheetLens.SetActive(on); }
                if (_sheetWallLens != null && on) _sheetWallLens.layer = lensLayer;
                foreach (var g in _skinsLens) if (g != null) { if (on) g.layer = lensLayer; g.SetActive(on); }
                foreach (var g in _skinsWallLens) if (g != null && on) g.layer = lensLayer;
                foreach (var g in _partsLens) if (g != null) { if (on) g.layer = lensLayer; g.SetActive(on); }
                foreach (var g in _partsWallLens) if (g != null && on) g.layer = lensLayer;
                foreach (var g in _othersLens) if (g != null) { if (on) g.layer = lensLayer; g.SetActive(on); }
            }

            Show(true);
            SetWallBlocks(d);
            bool lensOn = _lensLayer >= 0;
            SetList(_skins, _plane);
            SetList(_skinsWall, _wall);
            SetList(_skinsLens, lensOn && _plane);
            SetList(_skinsWallLens, lensOn && _wall);
            SetList(_parts, _partsOn);
            SetList(_partsWall, _partsOn);
            SetList(_partsLens, lensOn && _partsOn);
            SetList(_partsWallLens, lensOn && _partsOn);
            if (_sheetWallLens != null && _sheetWallLens.activeSelf != (lensOn && _wall)) _sheetWallLens.SetActive(lensOn && _wall);
            if (!_logged)
            {
                S("first frame finished");
                try { System.IO.File.WriteAllText(StepFile, "ok"); } catch { }
                _logged = true;
                Mod.Log.Msg($"Shadows: body shadow on ({_skins.Count} meshes, {_parts.Count} held parts, {_others.Count} NPC/prop meshes, {(_sun != null ? "sun '" + _sun.name + "'" : "no sun on this map, shadow falls straight down")}, {SystemInfo.graphicsDeviceType})");
            }
        }
    }
}
