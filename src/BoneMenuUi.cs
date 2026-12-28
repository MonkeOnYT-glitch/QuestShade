using System;
using System.Runtime.CompilerServices;
using BoneLib.BoneMenu;
using BoneLib.Notifications;
using UnityEngine;

namespace QuestShade
{
    internal static partial class BoneMenuUi
    {
        private static Page _presetPage, _builtinPage;
        private static Mod _mod;
        private static readonly Color Accent = new Color(0.55f, 0.85f, 1f);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void SpawnCrate(string barcode, Vector3 pos, Quaternion rot, Action<GameObject> done)
            => BoneLib.HelperMethods.SpawnCrate(barcode, pos, rot, Vector3.one, false, done);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<Collider> PlayerColliders()
        {
            var rm = BoneLib.Player.RigManager;
            return rm != null ? rm.GetComponentsInChildren<Collider>(true) : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Transform AvatarRoot() { var av = BoneLib.Player.Avatar; return av != null ? av.transform : null; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int PlayerLayerMask()
        {
            int m = 0;
            var cols = PlayerColliders();
            if (cols != null) foreach (var c in cols) if (c != null) m |= 1 << c.gameObject.layer;
            return m;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Transform PlayerRoot() { var rm = BoneLib.Player.RigManager; return rm != null ? rm.transform : null; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int IsHeld(GameObject root)
        {
            if (root == null) return 0;
            var hands = new[] { BoneLib.Player.LeftHand, BoneLib.Player.RightHand };
            for (int i = 0; i < 2; i++)
            {
                try
                {
                    var go = hands[i] != null ? hands[i].m_CurrentAttachedGO : null;
                    if (go != null && (go == root || go.transform.IsChildOf(root.transform))) return i + 1;
                }
                catch { }
            }
            return 0;
        }

        // Controls debug: the stick as BONELAB itself sees it (vs. the raw controller), to tell "input ignored" from "body stuck".
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Vector2 GameStick(int hand)
        {
            var c = hand == 1 ? BoneLib.Player.LeftController : BoneLib.Player.RightController;
            return c != null ? c.GetThumbStickAxis() : new Vector2(float.NaN, float.NaN);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool GameStickTouch(int hand)
        {
            var c = hand == 1 ? BoneLib.Player.LeftController : BoneLib.Player.RightController;
            return c != null && c.GetThumbStickTouch();
        }

        // Controls debug: what a hand holds and how it's attached.
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static string HandState(int hand)
        {
            var h = hand == 1 ? BoneLib.Player.LeftHand : BoneLib.Player.RightHand;
            if (h == null) return "no hand";
            var go = h.m_CurrentAttachedGO;
            string held = go != null ? go.name : "nothing";
            GameObject obj = null; try { obj = HeldObject(hand); } catch { }
            return $"{held}{(obj != null && obj.name != held ? " (object " + obj.name + ")" : "")}";
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool Attach(int hand, GameObject root)
        {
            var h = hand == 1 ? BoneLib.Player.LeftHand : BoneLib.Player.RightHand;
            if (h == null || root == null || h.m_CurrentAttachedGO != null) { ControlsDebug.Event($"attach to {(hand == 1 ? "left" : "right")} hand skipped (hand busy: {(h != null && h.m_CurrentAttachedGO != null ? h.m_CurrentAttachedGO.name : "-")})"); return false; }
            var grip = root.GetComponentInChildren<Il2CppSLZ.Marrow.Grip>();
            ControlsDebug.Event($"QuestShade attached {root.name} to the {(hand == 1 ? "left" : "right")} hand (grip {(grip != null ? grip.name : "none")})");
            h.AttachObject(grip != null ? grip.gameObject : root);
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Transform HandTransform(int hand)
        {
            var h = hand == 1 ? BoneLib.Player.LeftHand : BoneLib.Player.RightHand;
            return h != null ? h.transform : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool HandBusy(int hand)
        {
            var h = hand == 1 ? BoneLib.Player.LeftHand : BoneLib.Player.RightHand;
            return h != null && h.m_CurrentAttachedGO != null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool PlayerHurt(out float health01, out bool dying, out GameObject overlay)
        {
            health01 = 1f; dying = false; overlay = null;
            var rm = BoneLib.Player.RigManager;
            var h = rm != null ? rm.health : null;
            if (h == null) return false;
            health01 = h.max_Health > 0f ? Mathf.Clamp01(h.curr_Health / h.max_Health) : 1f;
            dying = h.deathIsImminent || !h.alive;
            var ph = h.TryCast<Il2CppSLZ.Marrow.Player_Health>();
            if (ph != null) { if (ph.Vignetter != null) overlay = ph.Vignetter; else if (ph.vigRend != null) overlay = ph.vigRend.gameObject; }
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static GameObject HeldObject(int hand)
        {
            var h = hand == 1 ? BoneLib.Player.LeftHand : BoneLib.Player.RightHand;
            return h != null ? h.m_CurrentAttachedGO : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Transform ItemRoot(GameObject go)
        {
            var e = go != null ? go.GetComponentInParent<Il2CppSLZ.Marrow.Interaction.MarrowEntity>() : null;
            return e != null ? e.transform : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Transform Chest()
        {
            var rig = BoneLib.Player.PhysicsRig;
            return rig != null ? rig.m_chest : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool InRig(Transform t) => t.GetComponentInParent<Il2CppSLZ.Marrow.RigManager>() != null;

        // The rig a body part belongs to, yours or another player's: its chest and its avatar.
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool RigOf(Rigidbody rb, out Transform chest, out Transform avatar)
        {
            chest = avatar = null;
            var rm = rb.GetComponentInParent<Il2CppSLZ.Marrow.RigManager>();
            if (rm == null || rm.avatar == null) return false;
            avatar = rm.avatar.transform;
            chest = rm.physicsRig != null ? rm.physicsRig.m_chest : null;
            return true;
        }

        // Tells where every gun that fires is: yours, another player's or an NPC's.
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void OnGunshot(Action<Vector3> shot)
        {
            BoneLib.Hooking.OnPostFireGun += gun =>
            {
                try { if (gun != null) { var m = gun.firePointTransform; shot(m != null ? m.position : gun.transform.position); } } catch { }
            };
        }

        // Muzzle of the gun you're holding (right hand first).
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Transform GunMuzzle()
        {
            for (int h = 2; h >= 1; h--)
            {
                var go = HeldObject(h);
                if (go == null) continue;
                var gun = go.GetComponentInParent<Il2CppSLZ.Marrow.Gun>();
                if (gun == null) { var root = ItemRoot(go); if (root != null) gun = root.GetComponentInChildren<Il2CppSLZ.Marrow.Gun>(); }
                if (gun != null && gun.firePointTransform != null) return gun.firePointTransform;
            }
            return null;
        }

        // Your live avatar's humanoid head bone (used to learn which way that avatar's head bone faces).
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Transform LiveAvatarHead()
        {
            var av = BoneLib.Player.Avatar;
            var an = av != null ? av.animator : null;
            return an != null ? an.GetBoneTransform(HumanBodyBones.Head) : null;
        }

        // The physics body's head / chest: these go limp with the body when you ragdoll (Ragdoll mod or dying),
        // unlike the headset, which stays where your real head is.
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Transform BodyBone(bool head)
        {
            var rig = BoneLib.Player.PhysicsRig;
            if (rig == null) return null;
            return head ? rig.m_head : rig.m_chest;
        }

        // The body is switched off: what every ragdoll mod does (ShutdownRig = all of it, RagdollRig = the legs give way). Sitting in a seat isn't that.
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool BodyLimp()
        {
            var rig = BoneLib.Player.PhysicsRig;
            if (rig == null) return false;
            var torso = rig.torso;
            if (rig.shutdown || (torso != null && torso.shutdown)) return true;
            if (rig.ballLocoEnabled || rig._legsKinematic) return false;
            var rm = BoneLib.Player.RigManager;
            return rm != null && rm.activeSeat == null;
        }

        private static readonly System.Collections.Generic.List<(Renderer r, bool was)> _hidden = new System.Collections.Generic.List<(Renderer, bool)>();

        private static int _avId;
        private static readonly System.Collections.Generic.List<Renderer> _headAttached = new System.Collections.Generic.List<Renderer>();
        private static readonly System.Collections.Generic.List<Renderer> _smallSkinned = new System.Collections.Generic.List<Renderer>();
        private static float _avScanAt;
        private static int _headLogFor;
        private static readonly System.Collections.Generic.List<Renderer> _allRenderers = new System.Collections.Generic.List<Renderer>();

        private static void ScanAvatar(Il2CppSLZ.VRMK.Avatar av)
        {
            _avId = av.GetInstanceID(); _avScanAt = Time.unscaledTime + 30f;
            _headAttached.Clear(); _smallSkinned.Clear(); _allRenderers.Clear();
            foreach (var r in av.GetComponentsInChildren<Renderer>(true)) if (r != null) _allRenderers.Add(r);
            var neck = av.neck2;
            if (neck != null) foreach (var r in neck.GetComponentsInChildren<Renderer>(true)) if (r != null) _headAttached.Add(r);
            foreach (var arr in new[] { av.headMeshes, av.hairMeshes }) if (arr != null) foreach (var m in arr) if (m != null && !_headAttached.Contains(m)) _headAttached.Add(m);
            foreach (var r in av.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (r != null && !_headAttached.Contains(r)) _smallSkinned.Add(r);
        }

        private static readonly System.Collections.Generic.List<Il2CppSLZ.VRMK.Avatar> _actors = new System.Collections.Generic.List<Il2CppSLZ.VRMK.Avatar>();
        private static float _actorsAt;
        private static Il2CppSLZ.VRMK.Avatar _actor;

        public static Transform Hmd;
        private static readonly System.Collections.Generic.Dictionary<int, Transform> _headBones = new System.Collections.Generic.Dictionary<int, Transform>();

        private static Transform HeadBone(Il2CppSLZ.VRMK.Avatar av)
        {
            int id = av.GetInstanceID();
            if (_headBones.TryGetValue(id, out var t) && t != null) return t;
            t = null;
            if (av.neck2 != null)
                foreach (var c in av.neck2.GetComponentsInChildren<Transform>(true))
                    if (c != av.neck2 && c.name.IndexOf("head", StringComparison.OrdinalIgnoreCase) >= 0 && c.name.IndexOf("top", StringComparison.OrdinalIgnoreCase) < 0) { t = c; break; }
            t ??= av.neck2;
            _headBones[id] = t;
            return t;
        }

        private static bool SameAvatar(Il2CppSLZ.VRMK.Avatar a, Il2CppSLZ.VRMK.Avatar b)
        {
            string n(string s) => s.Replace("(Clone)", "").Trim();
            return n(a.name) == n(b.name);
        }

        public static void RefreshActorsSoon() => _actorsAt = 0f;

        public static bool ActorHeadTop(out Vector3 pos)
        {
            pos = default;
            if (_actor == null || _actor.neck2 == null) return false;
            pos = _actor.neck2.position + Vector3.up * 0.38f;
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int ActorCount() { RefreshActors(); return _actors.Count; }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool ActorMarker(int index, out Vector3 top, out int which, out int count)
        {
            top = default; which = 0;
            RefreshActors();
            count = _actors.Count;
            if (count == 0) return false;
            which = ((index % count) + count) % count;
            var av = _actors[which];
            if (av == null || av.neck2 == null) return false;
            _actor = av;
            top = av.neck2.position + Vector3.up * 0.42f;
            return true;
        }

        private static void RefreshActors()
        {
            if (Time.unscaledTime < _actorsAt) return;
            _actorsAt = Time.unscaledTime + (_actors.Count == 0 ? 0.5f : 2f);
            _actors.Clear();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool ActorPose(int index, out Vector3 pos, out Quaternion rot)
        {
            pos = default; rot = Quaternion.identity; _actor = null;
            RefreshActors();
            if (_actors.Count == 0) return false;
            var av = _actors[((index % _actors.Count) + _actors.Count) % _actors.Count];
            if (av == null || av.neck2 == null) return false;
            _actor = av;
            pos = av.neck2.position + Vector3.up * 0.1f;
            Vector3 fwd = av.transform.forward;
            if (av.scapulaLf != null && av.scapulaRt != null)
            {
                var right = av.scapulaRt.position - av.scapulaLf.position;
                var f = Vector3.Cross(right, Vector3.up);
                if (f.sqrMagnitude > 1e-6f) fwd = f;
            }
            fwd = Vector3.ProjectOnPlane(fwd, Vector3.up);
            if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.forward;
            rot = Quaternion.LookRotation(fwd.normalized, Vector3.up);
            try
            {
                var mine = BoneLib.Player.Avatar;
                if (Hmd != null && mine != null && SameAvatar(mine, av))
                {
                    var myHead = HeadBone(mine); var theirHead = HeadBone(av);
                    if (myHead != null && theirHead != null)
                    {
                        var inv = Quaternion.Inverse(myHead.rotation);
                        var offPos = inv * (Hmd.position - myHead.position);
                        var offRot = inv * Hmd.rotation;
                        pos = theirHead.position + theirHead.rotation * offPos;
                        rot = theirHead.rotation * offRot;
                    }
                }
            }
            catch { }
            return true;
        }
        private static readonly System.Collections.Generic.List<(GameObject go, int layer)> _layered = new System.Collections.Generic.List<(GameObject, int)>();
        private static readonly System.Collections.Generic.HashSet<IntPtr> _headKnown = new System.Collections.Generic.HashSet<IntPtr>();
        private static int _headKnownFor;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void HeadToLayer(bool actor, int layer)
        {
            RestoreHeadLayer();
            var av = actor ? _actor : BoneLib.Player.Avatar;
            if (av == null) return;
            if (av.GetInstanceID() != _avId || Time.unscaledTime > _avScanAt) ScanAvatar(av);
            void Move(Renderer r) { if (r == null) return; if (!_lensHidden.Contains(r)) _lensHidden.Add(r); var go = r.gameObject; if (go.layer == layer) return; _layered.Add((go, go.layer)); go.layer = layer; }
            foreach (var r in _headAttached) Move(r);
            var neck = av.neck2;
            if (neck == null) return;
            Vector3 hc = neck.position + neck.up * 0.1f;
            Vector3 wl = av.wristLf != null ? av.wristLf.position : new Vector3(1e6f, 0, 0), wr = av.wristRt != null ? av.wristRt.position : new Vector3(1e6f, 0, 0);
            foreach (var r in _smallSkinned)
            {
                if (r == null) continue;
                var b = r.bounds;
                if (Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)) > 0.5f) continue;
                if ((b.center - hc).sqrMagnitude > 0.22f * 0.22f) continue;
                if ((b.center - wl).sqrMagnitude < 0.18f * 0.18f || (b.center - wr).sqrMagnitude < 0.18f * 0.18f) continue;
                Move(r);
            }
            int avKey = av.GetInstanceID();
            if (_headKnownFor != avKey) { _headKnownFor = avKey; _headKnown.Clear(); }
            Vector3 np = neck.position, up = Vector3.up;
            var headBone = HeadBone(av);
            if (headBone != null) { var toHead = headBone.position - np; if (toHead.sqrMagnitude > 1e-4f) up = toHead.normalized; }
            bool log = !actor && _headLogFor != _avId;
            if (log) _headLogFor = _avId;
            var sb = log ? new System.Text.StringBuilder() : null;
            foreach (var r in _allRenderers)
            {
                if (r == null) continue;
                if (_headKnown.Contains(r.Pointer)) { Move(r); continue; }
                var b = r.bounds;
                float size = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
                float along = Vector3.Dot(b.center - np, up);
                bool near = (b.center - hc).sqrMagnitude < 0.6f * 0.6f;
                bool hands = (b.center - wl).sqrMagnitude < 0.15f * 0.15f || (b.center - wr).sqrMagnitude < 0.15f * 0.15f;
                bool above = along > -0.06f && size < 0.9f;
                bool toNeck = along + size * 0.5f > -0.04f && size < 0.7f;
                above |= toNeck;
                // Never hide a mesh that hangs well below the neck: that's the body. On small or single-mesh avatars the whole body
                // looked "near the head" and vanished from chest / head-cam recordings.
                bool body = along - size * 0.5f < -0.35f;
                above &= !body;
                if (above && near && !hands) { _headKnown.Add(r.Pointer); Move(r); if (sb != null) sb.Append($" +{r.name}"); }
                else if (sb != null && along + size * 0.5f > -0.06f && near)
                    sb.Append($" -{r.name}(centre {along:+0.00;-0.00} m along the neck, size {size:0.00} m)");
            }
            if (sb != null) Mod.Log.Msg($"Chest cam: hiding from the lens on '{av.name}':{sb} (+ hidden, - left visible)");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void RestoreHeadLayer()
        {
            foreach (var (go, layer) in _layered) if (go != null) go.layer = layer;
            _layered.Clear();
            LensHide(false);
            _lensHidden.Clear();
        }

        private static readonly System.Collections.Generic.List<Renderer> _lensHidden = new System.Collections.Generic.List<Renderer>();
        private static bool _lensOff;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void LensHide(bool off)
        {
            if (off == _lensOff) return;
            _lensOff = off;
            foreach (var r in _noteParts) { try { if (r != null) r.forceRenderingOff = off; } catch { } }
            foreach (var r in _lensHidden) { try { if (r != null) r.forceRenderingOff = off; } catch { } }
            foreach (var r in _studioHidden) { try { if (r != null) r.forceRenderingOff = off; } catch { } }
        }

        // Studio camera: you, what you hold and your menus are left out of its picture. The headset still shows all of it.
        private static readonly System.Collections.Generic.List<Renderer> _studioHidden = new System.Collections.Generic.List<Renderer>();
        private static readonly System.Collections.Generic.HashSet<IntPtr> _studioKnown = new System.Collections.Generic.HashSet<IntPtr>();
        private static float _studioAt; private static IntPtr _studioL, _studioR; private static bool _studioBody, _studioLogged;
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void StudioHide(bool body, bool menus)
        {
            if (!body && !menus)
            {
                if (_studioAt == 0f) return;
                LensHide(false); _studioHidden.Clear(); _studioKnown.Clear(); _studioAt = 0f; return;
            }
            var l = HeldObject(1); var r = HeldObject(2);
            IntPtr lp = l != null ? l.Pointer : IntPtr.Zero, rp = r != null ? r.Pointer : IntPtr.Zero;
            if (Time.unscaledTime < _studioAt && lp == _studioL && rp == _studioR && body == _studioBody) return;
            LensHide(false); _studioHidden.Clear(); _studioKnown.Clear();
            _studioAt = Time.unscaledTime + 1f; _studioL = lp; _studioR = rp; _studioBody = body;
            void All(Component root)
            {
                if (root == null) return;
                // Switched off by the game itself: leave it, or it would be switched on afterwards.
                foreach (var x in root.GetComponentsInChildren<Renderer>(true)) if (x != null && !x.forceRenderingOff && _studioKnown.Add(x.Pointer)) _studioHidden.Add(x);
            }
            int me = 0;
            if (body)
            {
                All(BoneLib.Player.RigManager); All(BoneLib.Player.Avatar);
                if (l != null) All(ItemRoot(l)); if (r != null) All(ItemRoot(r));
                me = _studioHidden.Count;
            }
            if (menus)
            {
                Component ui = BoneLib.Player.UIRig; All(ui);
                // Text and buttons have no renderer, only a layer. BoneMenu makes new ones all the time.
                if (ui != null) foreach (var c in ui.GetComponentsInChildren<Canvas>(true)) if (c != null && c.gameObject.layer == 0) c.gameObject.layer = UiLayer;
            }
            if (!_studioLogged) { _studioLogged = true; Mod.Log.Msg($"Studio camera: leaves out {me} parts of you and {_studioHidden.Count - me} of the menus"); }
        }

        private static readonly System.Collections.Generic.List<(GameObject go, int layer)> _bodyLayered = new System.Collections.Generic.List<(GameObject, int)>();

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void OwnBodyToLayer(bool on, int layer)
        {
            foreach (var (go, l) in _bodyLayered) if (go != null) go.layer = l;
            _bodyLayered.Clear();
            if (!on) return;
            var rm = BoneLib.Player.RigManager;
            if (rm == null) return;
            foreach (var r in rm.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                var go = r.gameObject;
                if (go.layer == layer) continue;
                _bodyLayered.Add((go, go.layer));
                go.layer = layer;
            }
        }

        private static Material _outlineMat;
        private static Il2CppSLZ.VRMK.Avatar _outlined;
        private static readonly System.Collections.Generic.List<GameObject> _shells = new System.Collections.Generic.List<GameObject>();
        private static bool _outlineBroken, _outlineStereo;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void OutlineSelected(bool on)
        {
            if (_outlineBroken) return;
            var want = on ? _actor : null;
            if (want != null && want == _outlined && _shells.Count > 0 && _shells[0] != null)
            {
                bool stereo = ShaderPack.HeadsetActive;
                if (stereo != _outlineStereo) { _outlineStereo = stereo; ShaderPack.SetStereo(_outlineMat, stereo); }
                return;
            }
            foreach (var s in _shells) if (s != null) UnityEngine.Object.Destroy(s);
            _shells.Clear();
            _outlined = null;
            if (want == null || ShaderPack.Outline == null) return;
            try
            {
                if (_outlineMat == null)
                {
                    _outlineMat = new Material(ShaderPack.Outline) { name = "QuestShade_Outline", hideFlags = HideFlags.HideAndDontSave };
                    _outlineMat.SetColor("_Color", new Color(1f, 0.06f, 0.04f, 1f));
                    _outlineMat.SetFloat("_Width", 0.007f);
                }
                _outlineStereo = ShaderPack.HeadsetActive;
                ShaderPack.SetStereo(_outlineMat, _outlineStereo);
                foreach (var src in want.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                {
                    if (src == null || src.sharedMesh == null || !src.enabled) continue;
                    var go = new GameObject("QuestShade_Outline") { layer = 5 };
                    go.transform.SetParent(src.transform, false);
                    var r = go.AddComponent<SkinnedMeshRenderer>();
                    r.sharedMesh = src.sharedMesh;
                    r.rootBone = src.rootBone;
                    r.bones = src.bones;
                    int n = Mathf.Max(1, src.sharedMesh.subMeshCount);
                    var mats = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Material>(n);
                    for (int i = 0; i < n; i++) mats[i] = _outlineMat;
                    r.sharedMaterials = mats;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    r.receiveShadows = false;
                    r.updateWhenOffscreen = true;
                    _shells.Add(go);
                }
                _outlined = want;
            }
            catch (Exception e) { _outlineBroken = true; Mod.Log.Warning("Replay outline unavailable: " + e.Message); }
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void HideHead() => HideHeadOf(false);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void HideHeadOf(bool actor)
        {
            _hidden.Clear();
            var av = actor ? _actor : BoneLib.Player.Avatar;
            if (av == null) return;
            if (av.GetInstanceID() != _avId || Time.unscaledTime > _avScanAt) ScanAvatar(av);
            void Hide(Renderer r) { if (r == null || !r.enabled) return; _hidden.Add((r, true)); r.enabled = false; }
            foreach (var r in _headAttached) Hide(r);
            var neck = av.neck2;
            if (neck == null) return;
            Vector3 hc = neck.position + neck.up * 0.1f;
            Vector3 wl = av.wristLf != null ? av.wristLf.position : new Vector3(1e6f, 0, 0), wr = av.wristRt != null ? av.wristRt.position : new Vector3(1e6f, 0, 0);
            foreach (var r in _smallSkinned)
            {
                if (r == null || !r.enabled) continue;
                var b = r.bounds;
                if (Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)) > 0.5f) continue;
                if ((b.center - hc).sqrMagnitude > 0.22f * 0.22f) continue;
                if ((b.center - wl).sqrMagnitude < 0.18f * 0.18f || (b.center - wr).sqrMagnitude < 0.18f * 0.18f) continue;
                Hide(r);
            }
        }
        private static readonly System.Collections.Generic.List<Canvas> _uiCanvases = new System.Collections.Generic.List<Canvas>();
        private static readonly System.Collections.Generic.List<Renderer> _uiRenderers = new System.Collections.Generic.List<Renderer>();
        private static readonly System.Collections.Generic.List<Behaviour> _uiOff = new System.Collections.Generic.List<Behaviour>();
        private static readonly System.Collections.Generic.List<Renderer> _uiROff = new System.Collections.Generic.List<Renderer>();
        private static float _uiScanAt; private static int _uiRigId;

        private static int _uiMask; private static float _uiMaskAt;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static int UiLayerMask()
        {
            if (Time.unscaledTime < _uiMaskAt) return _uiMask;
            _uiMaskAt = Time.unscaledTime + 3f;
            int mask = 0;
            Component rig = BoneLib.Player.UIRig;
            if (rig != null)
                foreach (var t in rig.GetComponentsInChildren<Transform>(true))
                {
                    if (t == null) continue;
                    int l = t.gameObject.layer; if (l == 0) continue;
                    string n = LayerMask.LayerToName(l) ?? "";
                    if (l == 5 || n.IndexOf("UI", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Menu", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("Overlay", StringComparison.OrdinalIgnoreCase) >= 0)
                        mask |= 1 << l;
                }
            mask |= 1 << UiLayer;
            _uiMask = mask;
            return mask;
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void HideUi()
        {
            _uiOff.Clear(); _uiROff.Clear();
            Component rig = BoneLib.Player.UIRig;
            if (rig == null) return;
            if (rig.GetInstanceID() != _uiRigId || Time.unscaledTime > _uiScanAt)
            {
                _uiRigId = rig.GetInstanceID(); _uiScanAt = Time.unscaledTime + 1f;
                _uiCanvases.Clear(); _uiRenderers.Clear();
                foreach (var cv in rig.GetComponentsInChildren<Canvas>(false)) if (cv != null) _uiCanvases.Add(cv);
                foreach (var r in rig.GetComponentsInChildren<Renderer>(false)) if (r != null) _uiRenderers.Add(r);
            }
            foreach (var cv in _uiCanvases) if (cv != null && cv.enabled) { cv.enabled = false; _uiOff.Add(cv); }
            foreach (var r in _uiRenderers) if (r != null && r.enabled) { r.enabled = false; _uiROff.Add(r); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void RestoreUi()
        {
            foreach (var b in _uiOff) if (b != null) b.enabled = true;
            foreach (var r in _uiROff) if (r != null) r.enabled = true;
            _uiOff.Clear(); _uiROff.Clear();
        }

        private static readonly System.Collections.Generic.List<(Canvas c, GameObject go, Transform t, string name)> _menuCanvases = new System.Collections.Generic.List<(Canvas, GameObject, Transform, string)>();
        private static float _menuCheckAt; private static bool _menuOpen;
        private static float _menuScanAt; private static int _menuRigId;
        public static string LastMenu;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool MenuInView(Transform head)
        {
            if (head == null) return false;
            if (Time.unscaledTime < _menuCheckAt) return _menuOpen;
            _menuCheckAt = Time.unscaledTime + 0.1f;
            _menuOpen = MenuInViewNow(head);
            return _menuOpen;
        }

        private static bool MenuInViewNow(Transform head)
        {
            Component rig = BoneLib.Player.UIRig;
            if (rig == null) return false;
            int id = rig.GetInstanceID();
            bool newRig = id != _menuRigId;
            if (newRig || (_menuScanAt > 0f && Time.unscaledTime > _menuScanAt))
            {
                _menuScanAt = newRig ? Time.unscaledTime + 5f : -1f;
                _menuRigId = id;
                _menuCanvases.Clear();
                foreach (var cv in rig.GetComponentsInChildren<Canvas>(true))
                    if (cv != null && cv.isRootCanvas && cv.renderMode == RenderMode.WorldSpace) _menuCanvases.Add((cv, cv.gameObject, cv.transform, cv.name));
            }
            var hp = head.position; var hf = head.forward;
            foreach (var (cv, go, tr, name) in _menuCanvases)
            {
                if (cv == null || go == null || !go.activeInHierarchy || !cv.enabled) continue;
                var to = tr.position - hp;
                float d = to.magnitude;
                if (d > 1.5f || d < 0.05f) continue;
                if (Vector3.Dot(hf, to / d) > 0.55f) { LastMenu = name; return true; }
            }
            return false;
        }

        // The part of the open menu that really has something on it (its canvas can be much bigger).
        private static Transform _panelT; private static Rect _panelR; private static float _panelAt;
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static (Transform, Rect)? MenuPanel()
        {
            if (!_menuOpen) { _panelT = null; _panelAt = 0f; return null; }
            if (Time.unscaledTime >= _panelAt)
            {
                _panelAt = Time.unscaledTime + 0.25f; _panelT = null;
                foreach (var (cv, go, tr, name) in _menuCanvases)
                {
                    if (name != LastMenu || cv == null || go == null || !go.activeInHierarchy || !cv.enabled) continue;
                    float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
                    foreach (var g in tr.GetComponentsInChildren<UnityEngine.UI.Graphic>(false))
                    {
                        if (g == null || !g.enabled || g.color.a < 0.05f) continue;
                        var rt = g.rectTransform; var r = rt.rect; if (r.width <= 0f || r.height <= 0f) continue;
                        for (int i = 0; i < 4; i++)
                        {
                            var p = tr.InverseTransformPoint(rt.TransformPoint(new Vector3((i & 1) == 0 ? r.xMin : r.xMax, (i & 2) == 0 ? r.yMin : r.yMax, 0f)));
                            x0 = Mathf.Min(x0, p.x); x1 = Mathf.Max(x1, p.x); y0 = Mathf.Min(y0, p.y); y1 = Mathf.Max(y1, p.y);
                        }
                    }
                    if (x1 > x0 && y1 > y0) { _panelT = tr; _panelR = new Rect(x0, y0, x1 - x0, y1 - y0); break; }
                }
            }
            return _panelT != null ? (_panelT, _panelR) : ((Transform, Rect)?)null;
        }

        private const int UiLayer = 5;
        private static float _menuLayerAt;
        private static int _menuLayerRig, _menuLayerPasses;
        private static float _menuLayerPoll;
        private static bool _menuLayerLogged;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void KeepMenusOffCamera()
        {
            if (Time.unscaledTime < _menuLayerPoll) return;
            _menuLayerPoll = Time.unscaledTime + 1f;
            var rig = BoneLib.Player.UIRig;
            int id = rig != null ? rig.GetInstanceID() : 0;
            if (id != _menuLayerRig) { _menuLayerRig = id; _menuLayerPasses = 0; _menuLayerAt = 0f; }
            if (_menuLayerPasses >= 3 || Time.unscaledTime < _menuLayerAt) return;
            _menuLayerAt = Time.unscaledTime + (_menuLayerPasses == 0 ? 5f : 15f);
            _menuLayerPasses++;
            int moved = 0;
            if (rig != null && rig.popUpMenu != null && rig.popUpMenu.preferencesPanelView != null)
                moved += ToUiLayer(rig.popUpMenu.preferencesPanelView.transform);
            var tut = Il2CppSLZ.Bonelab.TutorialRig.Instance;
            if (tut != null && tut.headTitles != null) moved += ToUiLayer(tut.headTitles.transform);
            if (moved > 0 && !_menuLayerLogged) { _menuLayerLogged = true; Mod.Log.Msg($"Menus: moved {moved} BoneMenu / notification parts onto the UI layer (the camera never films them now)"); }
        }

        private static int ToUiLayer(Transform root)
        {
            int n = 0;
            foreach (var c in root.GetComponentsInChildren<Canvas>(true))
                if (c != null && c.gameObject.layer == 0) { c.gameObject.layer = UiLayer; n++; }
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                if (r != null && r.gameObject.layer == 0) { r.gameObject.layer = UiLayer; n++; }
            return n;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void DumpUi()
        {
            Notify("QuestShade UI test", 5f);
            foreach (var cv in UnityEngine.Object.FindObjectsOfType<Canvas>(true))
            {
                if (cv == null || !cv.isRootCanvas) continue;
                var t = cv.transform; string path = t.name; var p = t.parent; int d = 0;
                while (p != null && d++ < 6) { path = p.name + "/" + path; p = p.parent; }
                Mod.Log.Msg($"[UI] canvas \"{path}\" layer={cv.gameObject.layer}({LayerMask.LayerToName(cv.gameObject.layer)}) mode={cv.renderMode} active={cv.gameObject.activeInHierarchy} enabled={cv.enabled}");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void DumpAvatar()
        {
            var av = BoneLib.Player.Avatar;
            if (av == null) { Mod.Log.Msg("[Avatar] none"); return; }
            Mod.Log.Msg($"[Avatar] {av.name} type {av.GetIl2CppType().FullName}");
            foreach (var p in av.GetType().GetProperties())
            {
                try
                {
                    var t = p.PropertyType.ToString();
                    if (!t.Contains("Renderer") && !t.Contains("Transform") && !t.Contains("Mesh")) continue;
                    Mod.Log.Msg($"[Avatar]   prop {p.Name} : {t}");
                }
                catch { }
            }
            Transform head = null;
            foreach (var tr in av.GetComponentsInChildren<Transform>(true)) if (tr.name.IndexOf("head", StringComparison.OrdinalIgnoreCase) >= 0 && tr.name.IndexOf("top", StringComparison.OrdinalIgnoreCase) < 0) { head = tr; break; }
            Mod.Log.Msg($"[Avatar] head bone {(head != null ? head.name + " " + head.position : "none")}");
            var inHead = new System.Collections.Generic.HashSet<int>();
            foreach (var arr in new[] { av.headMeshes, av.hairMeshes }) if (arr != null) foreach (var m in arr) if (m != null) inHead.Add(m.GetInstanceID());
            foreach (var r in av.GetComponentsInChildren<Renderer>(true))
            {
                var smr = r.TryCast<SkinnedMeshRenderer>();
                string bs = "";
                if (smr != null && smr.sharedMesh != null) { var mm = smr.sharedMesh; for (int i = 0; i < Math.Min(mm.blendShapeCount, 6); i++) bs += mm.GetBlendShapeName(i) + " "; }
                float dh = head != null ? Vector3.Distance(r.bounds.center, head.position) : -1;
                Mod.Log.Msg($"[Avatar]   {r.GetIl2CppType().Name} \"{r.name}\" on={r.enabled} head/hair={inHead.Contains(r.GetInstanceID())} root={(smr != null && smr.rootBone != null ? smr.rootBone.name : "-")} size={r.bounds.size} distToHead={dh:0.00} bones={(smr != null ? smr.bones.Length : 0)} shapes=[{bs}]");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void RestoreHead()
        {
            foreach (var (r, was) in _hidden) if (r != null) r.enabled = was;
            _hidden.Clear();
        }

        private static Page _importPage;
        private static readonly System.Collections.Generic.HashSet<string> _asked = new System.Collections.Generic.HashSet<string>();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RefreshImports(Config cfg)
        {
            if (_importPage == null) return;
            _importPage.RemoveAll();
            var pending = ReShadeImport.PendingHeavy(cfg);
            foreach (var p in pending)
            {
                var name = p;
                string shown = name.EndsWith(ReShadeImport.Suffix) ? name.Substring(0, name.Length - ReShadeImport.Suffix.Length) : name;
                var q = _importPage.CreatePage($"[{shown}] Was Too Heavy To Run. Would You Like To Compress It?", Color.yellow, 0, true);
                q.CreateFunction("Yes - compress it (colours only, fastest)", Color.green, () => { ReShadeImport.Answer(name, true); _mod.SelectPreset(name); _mod.ReloadAll(); Notify($"{shown}: compressed to colours only"); });
                q.CreateFunction("No - keep everything that runs", Color.white, () => { ReShadeImport.Answer(name, false); _mod.SelectPreset(name); _mod.ReloadAll(); Notify($"{shown}: kept (heavy parts skipped)"); });
            }
            int n = ReShadeImport.LastCopied.Count; foreach (var p in cfg.Presets) if (p.EndsWith(ReShadeImport.Suffix)) n++;
            _importPage.CreateFunction($"{n} imported - pick them in Presets > Choose preset", Color.white, () => Notify("ReShade presets end in (ReShade); shared QuestShade presets keep their own name. Find them in Presets > Choose preset.", 4f));
            if (ReShadeImport.LastSkipped.Count > 0)
            {
                var sk = string.Join("; ", ReShadeImport.LastSkipped);
                _importPage.CreateFunction($"{ReShadeImport.LastSkipped.Count} of {ReShadeImport.LastFound} files skipped (press for why)", Color.yellow,
                    () => Notify($"Skipped: {sk}", 8f));
            }
            if (ReShadeImport.LastFailed.Count > 0)
            {
                var fl = string.Join(", ", ReShadeImport.LastFailed);
                _importPage.CreateFunction($"{ReShadeImport.LastFailed.Count} failed to import (see log)", Color.red, () => Notify($"Failed: {fl}. Post your MelonLoader Latest.log in #help.", 6f));
            }
            _importPage.CreateFunction("How to add: UserData/QuestShade/ReShade", Color.gray, () => Notify("Copy a ReShade or QuestShade preset (.ini or .txt) into UserData/QuestShade/ReShade, then Reload. No .fx files needed.", 6f));
            _importPage.CreateFunction("Reload", Color.yellow, () => _mod.ReloadAll());
            if (pending.Count > 0 && _asked.Add(pending[0])) Notify($"[{pending[0].Replace(ReShadeImport.Suffix, "")}] Was Too Heavy To Run. Would You Like To Compress It? (Presets > ReShade imports)", 6f);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void RefreshPresets(Config cfg)
        {
            try { RefreshImports(cfg); } catch { }
            try { DrawLive(); } catch { } // the stream settings may have changed in the ini
            try { PresetEditorUi.Refresh(); } catch (Exception e) { Mod.Log.Warning("Preset editor: " + e.Message); }
            if (_presetPage == null || _builtinPage == null) return;
            _presetPage.RemoveAll();
            _builtinPage.RemoveAll();
            foreach (var p in cfg.Presets)
            {
                var name = p;
                var page = Config.IsBuiltIn(name) ? _builtinPage : _presetPage;
                page.CreateFunction(name, name.Equals(cfg.PresetName, StringComparison.OrdinalIgnoreCase) ? Color.green : Color.white,
                    () => _mod.SelectPreset(name));
            }
        }

        // Beta page highlights: the active slow-mo level and camera style are shown in green; the record button says what it does.
        private static readonly FunctionElement[] _styleBtns = new FunctionElement[10];
        private static FunctionElement _moveRecBtn;
        private static FloatElement _zoom; private static bool _zoomQuiet; private static float _zoomShown = -1f;
        private static CamMode _markedMode = (CamMode)(-1); private static string _markedRec;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void MarkBeta(CamMode mode, bool recordingMove, float seconds, float fov)
        {
            if (mode != _markedMode) MarkStyles(mode);
            // The slider belongs to the place the camera sits in now: body cameras have a wider view of their own.
            if (_zoom != null && Mathf.Abs(fov - _zoomShown) > 0.05f)
            {
                _zoomShown = fov; _zoomQuiet = true;
                try { _zoom.Value = _zoomShown; } catch { }
                _zoomQuiet = false;
            }
            if (_moveRecBtn != null)
            {
                string label = recordingMove ? $"Stop recording ({(int)seconds / 60}:{(int)seconds % 60:00})" : "Record move";
                if (label != _markedRec) { _markedRec = label; _moveRecBtn.ElementName = label; _moveRecBtn.ElementColor = recordingMove ? Color.yellow : Color.red; }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void MarkStyles(CamMode mode)
        {
            _markedMode = mode;
            for (int i = 0; i < _styleBtns.Length; i++) if (_styleBtns[i] != null) _styleBtns[i].ElementColor = i == (int)mode ? Color.green : Color.white;
        }

        // BoneLib's pop-up hangs in front of your face, so it also hung in the first seconds of every video. The in-game camera doesn't see it.
        private static readonly System.Collections.Generic.List<Renderer> _noteParts = new System.Collections.Generic.List<Renderer>(); private static int _noteOf;
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void FindNote()
        {
            var t = Il2CppSLZ.Bonelab.TutorialRig.Instance; var h = t != null ? t.headTitles : null; if (h == null) return;
            int id = h.GetInstanceID(); if (id == _noteOf && _noteParts.Count > 0 && _noteParts[0] != null) return;
            LensHide(false); _noteOf = id; _noteParts.Clear();
            foreach (var r in h.GetComponentsInChildren<Renderer>(true)) if (r != null) _noteParts.Add(r);
            if (h.headFollower != null) foreach (var r in h.headFollower.GetComponentsInChildren<Renderer>(true)) if (r != null && !_noteParts.Exists(x => x.Pointer == r.Pointer)) _noteParts.Add(r);
        }
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Notify(string msg, float seconds = 2f, string title = "QuestShade")
        {
            try { FindNote(); } catch { }
            Notifier.Send(new Notification
            {
                Title = title,
                Message = msg,
                Type = NotificationType.Information,
                PopupLength = seconds,
                ShowTitleOnPopup = true,
            });
        }
    }
}
