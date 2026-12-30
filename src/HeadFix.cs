using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Il2CppSLZ.Marrow;
using UnityEngine;
using UnityEngine.Rendering;

namespace QuestShade
{
    // BONELAB moves your avatar's head every frame so its eyes sit exactly at the headset, and hides your hair. Your own eyes never notice, but the
    // in-game camera and your shadow showed a head floating beside its neck, and no hair. Here the head goes back onto the neck
    // only while the camera or the shadows are drawn; your eyes, the game and other players get the game's own version.
    internal static class HeadFix
    {
        private static bool _patched, _failed, _away, _other, _ready, _moved, _want, _lens, _logged;
        private static IntPtr _mine, _avatar;
        private static readonly HashSet<IntPtr> _notMine = new HashSet<IntPtr>();
        private static Transform _head;
        private static Vector3 _neckPos, _gamePos; private static Quaternion _neckRot, _gameRot;
        private static int _seen = -10;
        private static readonly List<SkinnedMeshRenderer> _skins = new List<SkinnedMeshRenderer>();
        private static readonly List<Renderer> _hidden = new List<Renderer>(), _shown = new List<Renderer>();
        private static bool _perDraw, _perAll, _far;
        private static readonly HashSet<IntPtr> _seenBody = new HashSet<IntPtr>();
        public static bool On => _patched && !_failed;

        public static void Install(HarmonyLib.Harmony harmony, bool on)
        {
            if (!on || _patched || _failed) return;
            try { Patch(harmony); _patched = true; }
            catch (Exception e) { _failed = true; Mod.Log.Warning("Head on neck isn't possible here: " + e.Message); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Patch(HarmonyLib.Harmony harmony)
        {
            var m = typeof(PlayerAvatarArt).GetMethod("UpdateAvatarHead", HarmonyLib.AccessTools.all);
            if (m == null) throw new Exception("this game version has no UpdateAvatarHead");
            harmony.Patch(m, prefix: new HarmonyLib.HarmonyMethod(typeof(HeadFix).GetMethod(nameof(Before), HarmonyLib.AccessTools.all)));
        }

        public static void OnLevel() { Back(); _mine = _avatar = IntPtr.Zero; _notMine.Clear(); _head = null; _ready = false; _skins.Clear(); _hidden.Clear(); _seenBody.Clear(); _seen = -10; _perDraw = false; }

        // The body is in its real pose here; right after this the game moves the head.
        private static void Before(PlayerAvatarArt __instance)
        {
            if (!_want || __instance == null) return;
            try
            {
                var p = __instance.Pointer;
                if (p != _mine)
                {
                    if (_notMine.Contains(p)) return;
                    var my = BoneLib.Player.RigManager; var rig = __instance._openCtrlRig;
                    if (my == null || rig == null || rig.manager == null) return;
                    if (rig.manager.Pointer != my.Pointer) { _notMine.Add(p); return; }
                    _mine = p; _avatar = IntPtr.Zero;
                }
                if (_head == null) return;
                _neckPos = _head.localPosition; _neckRot = _head.localRotation; _seen = Time.frameCount;
            }
            catch (Exception e) { _want = false; _failed = true; Mod.Log.Warning("Head on neck stopped: " + e.Message); }
        }

        // Once per frame, before anything is drawn. lens: the in-game camera is on and shows your head. shadows: your shadow is drawn.
        public static void Tick(bool lens, bool shadows)
        {
            if (!_patched || _failed) return;
            Back();
            if (!_logged) { _logged = true; _other = OtherMod(); Mod.Log.Msg("Head on neck: on for " + (_other ? "shadows (the HeadOffsetFixer mod does the camera)" : "the camera and shadows")); }
            _lens = lens && !_other;
            _want = _lens || shadows;
            if (!_want) { PerDraw(false); return; }
            try { Follow(); } catch (Exception e) { _failed = true; _want = false; PerDraw(false); Mod.Log.Warning("Head on neck stopped: " + e.Message); return; }
            PerDraw(_ready && _away);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool OtherMod()
        {
            foreach (var m in MelonLoader.MelonBase.RegisteredMelons) if (m != null && m.Info != null && m.Info.Name == "HeadOffsetFixer") return true;
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Follow()
        {
            var rm = BoneLib.Player.RigManager; var av = rm != null ? rm.avatar : null;
            if (av == null) { _ready = false; return; }
            if (av.Pointer == _avatar && _head != null) return;
            PerDraw(false);
            _avatar = av.Pointer; _skins.Clear(); _hidden.Clear(); _seenBody.Clear(); _seen = -10; _ready = _away = false;
            var an = av.animator; _head = an != null ? an.GetBoneTransform(HumanBodyBones.Head) : null;
            if (_head == null) return;
            foreach (var s in av.GetComponentsInChildren<SkinnedMeshRenderer>(false))
            {
                if (s == null || !s.enabled || Shadows.LowDetail(s.transform)) continue;
                foreach (var b in s.bones) if (b != null && b.IsChildOf(_head)) { _skins.Add(s); break; }
            }
            foreach (var list in new[] { av.headMeshes, av.hairMeshes }) if (list != null) foreach (var r in list) if (r != null) _hidden.Add(r);
            foreach (var s in _skins) if (_hidden.Count > 0 && !_hidden.Exists(h => h.Pointer == s.Pointer)) _seenBody.Add(s.Pointer);
            _ready = true;
            Mod.Log.Msg($"Head on neck: {_skins.Count} meshes on the head, {_hidden.Count} head and hair parts");
        }

        // Less than a centimetre and a few degrees isn't worth drawing the body twice for.
        private static bool Away()
        {
            var parent = _head.parent; float scale = parent != null ? Mathf.Abs(parent.lossyScale.y) : 1f;
            float off = (_head.localPosition - _neckPos).magnitude * scale;
            // Normal VR posture puts headset eyes 5-12 cm off the neck; only re-skin the full body mesh when leaning well away (>18 cm) or when an external camera sees you.
            _far = off > (_far ? 0.14f : 0.18f);
            return off > 0.01f || Quaternion.Angle(_head.localRotation, _neckRot) > 4f;
        }

        // Unity poses a body once per frame, for all cameras. This makes it do that for each one.
        // The part of the body you see yourself only has the neck in common with the head. In a shadow nobody can tell that it is a few centimetres
        // off, so then only the head and hair (which the headset doesn't show) are done again. The in-game camera and a head far away get it all.
        private static void PerDraw(bool on)
        {
            bool all = _lens || _far;
            if (on == _perDraw && (!on || all == _perAll)) return;
            _perDraw = on; _perAll = all;
            foreach (var s in _skins)
            {
                try { if (s != null) s.forceMatrixRecalculationPerRender = on && (_perAll || !_seenBody.Contains(s.Pointer)); }
                catch (Exception e) { _failed = true; _want = _perDraw = false; Mod.Log.Warning("Head on neck isn't possible here: " + e.Message); return; }
            }
        }

        // True = moved, so the caller has to call Back.
        public static bool ToNeck()
        {
            if (!_want || !_ready || _moved || _head == null || Time.frameCount - _seen > 1) return false;
            try
            {
                _away = Away(); // measured now, when the game is done with the head; the body is ready for it from the next frame on
                if (!_perDraw) return false;
                _gamePos = _head.localPosition; _gameRot = _head.localRotation;
                _head.localPosition = _neckPos; _head.localRotation = _neckRot; _moved = true;
            }
            catch { _moved = false; }
            return _moved;
        }

        public static void HeadBack() { if (!_moved) return; _moved = false; try { if (_head != null) { _head.localPosition = _gamePos; _head.localRotation = _gameRot; } } catch { } }

        public static void Back()
        {
            HeadBack();
            if (_shown.Count == 0) return;
            foreach (var r in _shown) { try { if (r != null) r.shadowCastingMode = ShadowCastingMode.ShadowsOnly; } catch { } }
            _shown.Clear();
        }

        public static void LensBegin()
        {
            if (!_lens || !_ready) return;
            ToNeck();
            foreach (var r in _hidden)
            {
                try { if (r != null && r.shadowCastingMode == ShadowCastingMode.ShadowsOnly) { r.shadowCastingMode = ShadowCastingMode.On; _shown.Add(r); } } catch { }
            }
        }
    }
}
