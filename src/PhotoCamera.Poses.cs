using System;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;
using InputDevice = UnityEngine.XR.InputDevice;

namespace QuestShade
{
    internal sealed partial class PhotoCamera
    {

        private float _handBack;
        private bool _handNear;
        private bool _vertical, _photoVertical;
        private int _orientOverride; // 0 = follow the Vertical setting, 1 = landscape, 2 = vertical (set while livestreaming)
        private Vector4 _portraitSet = new Vector4(-1f, 0f, 0f, 0f);
        private static readonly int PortraitId = Shader.PropertyToID("_QS_Portrait");

        private float BackOffForHands(Vector3 pivot, Vector3 fwd, float want, float minDist, float dt)
        {
            float limit = float.MaxValue;
            if (!_following && HandTransform != null)
            {
                for (int h = 1; h <= 2; h++)
                {
                    Transform t = null;
                    try { t = HandTransform(h); } catch { }
                    if (t == null) continue;
                    for (int k = 0; k < 2; k++) // the hand, and a bit in front of it
                    {
                        var rel = t.position + t.forward * (k * 0.1f) - pivot;
                        float depth = Vector3.Dot(rel, fwd);
                        if (depth < -0.05f || depth > want + 0.2f) continue;
                        float side = (rel - fwd * depth).magnitude;
                        if (side > 0.25f + Mathf.Max(0f, depth) * 0.9f) continue;
                        limit = Mathf.Min(limit, depth - 0.08f);
                    }
                }
            }
            float back = limit == float.MaxValue ? 0f : Mathf.Clamp(want - Mathf.Max(minDist, limit), 0f, want - minDist);
            _handNear = limit != float.MaxValue && limit < want + 0.05f;
            _handBack = back > _handBack ? back : Mathf.MoveTowards(_handBack, back, dt * 0.4f);
            return Mathf.Max(minDist, want - _handBack);
        }
        // How far this camera sees. The sky is often a huge dome or ring of clouds, and a near view limit cuts a round hole into it (most visible when
        // zoomed out). So the lens itself always reaches as far as your eyes do, and a shorter distance only skips whole things that are further
        // away. Something you are inside of, like a sky dome, is never skipped.
        private float _fullFar, _skipFar = -1f;
        private const float PreviewFar = 200f;
        private static Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<float> _skip;
        private void ResetFar(Config cfg, Camera head)
        {
            _cam.farClipPlane = Mathf.Max(head.farClipPlane, cfg.FarClip);
            _fullFar = Plat.Quest && cfg.FarClip > 0f ? cfg.FarClip : 0f; // 0 = everything
            _skipFar = -1f; SetFar(_fullFar);
        }
        private void SetFar(float f)
        {
            if (!Plat.Quest) f = 0f; // a PC has no trouble drawing all of it
            if (_cam == null || Mathf.Abs(_skipFar - f) < 0.5f) return;
            _skipFar = f;
            try
            {
                _skip ??= new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<float>(32);
                for (int i = 0; i < 32; i++) _skip[i] = f;
                _cam.layerCullDistances = _skip; _cam.layerCullSpherical = true;
            }
            catch (Exception e) { Mod.Log.Warning("View distance: " + e.Message); }
        }

        // Can you see any of the camera's screens (on the camera, floating above it, on your wrist)? If not, nothing is drawn for them.
        private bool ScreenInView(Camera head)
        {
            if (head == null) return true;
            var ht = head.transform; Vector3 eye = ht.position, fwd = ht.forward;
            if (InView(eye, fwd, _modelScreen != null ? _modelScreen.position : _devPos, 0.15f)) return true;
            if (_hoverWanted && _hover != null && InView(eye, fwd, _hover.transform.position, 0.19f)) return true;
            return _wristShown && _wrist != null && InView(eye, fwd, _wrist.transform.position, 0.1f);
        }
        // Everything closer than 70 cm used to count as seen, so the camera kept drawing while it hung at your side or behind you.
        // 72 degrees is just past the corner of the widest view; the size of the screen itself comes on top. From d3adlight's CameraLite.
        private static bool InView(Vector3 eye, Vector3 fwd, Vector3 at, float half)
        {
            var to = at - eye; float d = to.magnitude;
            if (d < 0.25f) return true;
            return d < 12f && Vector3.Angle(fwd, to) < 72f + Mathf.Atan(half / d) * Mathf.Rad2Deg;
        }
        private float SmoothK(Config cfg, float dt) => _hasLensPose && cfg.Smoothing > 0f ? 1f - Mathf.Pow(cfg.Smoothing, dt * 10f) : 1f;

        // Cameras worn on the head sit right next to it. Their place follows your head exactly, so if the aim turned any slower the lens
        // would look across your own head in a fast turn. Small shakes are still smoothed, but the aim never falls further behind than this.
        private bool OnHead => Mode == CamMode.FirstPerson || Mode == CamMode.Helmet || Mode == CamMode.HelmetView;
        private static Quaternion KeepUp(Quaternion smooth, Quaternion real, float degrees) => Quaternion.RotateTowards(real, smooth, degrees);

        private void UpdatePoses(Config cfg, Camera head, float dt)
        {
            var ht = head.transform;
            _following = false;
            if (FollowActor && ActorPose != null && (Mode == CamMode.Chest || Mode == CamMode.ThirdPerson)
                && ActorPose(ActorIndex, out var ap, out var ar))
            {
                if (_actorAnchor == null) { _actorAnchor = new GameObject("QuestShade_ActorAnchor"); UnityEngine.Object.DontDestroyOnLoad(_actorAnchor); _actorAnchor.hideFlags = HideFlags.HideAndDontSave; }
                _actorAnchor.transform.SetPositionAndRotation(ap, ar);
                ht = _actorAnchor.transform;
                _following = true;
            }

            if (PropActive) FollowProp(cfg, head);
            else if (_held >= 0 && HeldPose(head, out var gp, out var gr))
            {
                _devRot = gr;
                _devPos = gp;
                _hasDevicePose = true;
            }
            else if (!(_pinned && _hasDevicePose) && TryHandPose(head, XRNode.LeftHand, out var hp, out var hr))
            {
                var rot = hr * Quaternion.Euler(cfg.HandTilt, 0f, 0f);
                var pos = hp + rot * cfg.HandOffset;
                if (Mode == CamMode.Selfie && _model == null)
                {
                    var face = ht.position - Vector3.up * 0.06f;
                    var toFace = face - pos;
                    rot = toFace.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(toFace, Vector3.up) : rot * Quaternion.Euler(0f, 180f, 0f);
                }
                bool lensOnDevice = Mode == CamMode.Hand || Mode == CamMode.Selfie;
                float k = lensOnDevice && _hasDevicePose && cfg.Smoothing > 0f ? 1f - Mathf.Pow(cfg.Smoothing, dt * 10f) : 1f;
                _devPos = _hasDevicePose ? Vector3.Lerp(_devPos, pos, k) : pos;
                _devRot = _hasDevicePose ? Quaternion.Slerp(_devRot, rot, k) : rot;
                _hasDevicePose = true;
            }
            _device.transform.SetPositionAndRotation(_devPos, _devRot);
            LayoutScreen();

            Vector3 lp; Quaternion lr;
            switch (Mode)
            {
                case CamMode.ThirdPerson:
                {
                    var fwd = Vector3.ProjectOnPlane(ht.forward, Vector3.up);
                    if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.ProjectOnPlane(ht.up, Vector3.up);
                    fwd.Normalize();
                    var right = Vector3.Cross(Vector3.up, fwd);
                    lp = ht.position - fwd * cfg.ThirdPersonDistance + Vector3.up * cfg.ThirdPersonHeight + right * cfg.ThirdPersonSide;
                    lp = AvoidWalls(ht.position, lp);
                    var target = ht.position + fwd * 1.5f;
                    lr = Quaternion.LookRotation(target - lp, Vector3.up);
                    break;
                }
                case CamMode.Helmet:
                {
                    lp = ht.position + ht.right * 0.17f + ht.up * 0.07f + ht.forward * 0.10f;
                    lr = ht.rotation * Quaternion.Euler(6f, 4f, 0f);
                    break;
                }
                case CamMode.Gun: GunPose(cfg, ht, out lp, out lr); break;
                case CamMode.FirstPerson:
                {
                    lp = ht.position + ht.forward * 0.06f;
                    lr = ht.rotation;
                    break;
                }
                case CamMode.HelmetView:
                {
                    // Side-mounted helmet cam: high on the right of the head, angled slightly in, so the edge of your
                    // helmet / head sits at the left of the frame (your head stays visible in this mode).
                    lp = ht.position + ht.right * 0.135f + ht.up * 0.115f + ht.forward * 0.035f;
                    lr = ht.rotation * Quaternion.Euler(9f, -6f, 0f);
                    break;
                }
                case CamMode.Shoulder:
                {
                    // Shoulder-mounted bodycam: rides your right shoulder and turns with your body, looking ahead.
                    ChestPose(cfg, head, out var cp, out var cr, out var pivot, _following ? ht : null);
                    lp = cp + cr * new Vector3(0.17f, 0.15f, -0.05f);
                    lr = cr * Quaternion.Euler(5f, 0f, 0f);
                    lp = AvoidWalls(pivot, lp);
                    break;
                }
                case CamMode.Chest:
                case CamMode.PoliceCam:
                    ChestPose(cfg, head, out lp, out lr, out var chestPivot, _following ? ht : null);
                    if (Mode == CamMode.PoliceCam) lp += lr * new Vector3(-cfg.ChestSide, -0.07f, 0f);
                    lp = AvoidWalls(chestPivot, lp);
                    {
                        var off = lp - chestPivot; float d = off.magnitude;
                        if (d > 1e-3f) BackOffForHands(chestPivot, off / d, d, d, dt);
                    }
                    break;
                default:
                    if (Mode == CamMode.Selfie && (PropActive || _model != null))
                    {
                        lp = _model != null && _modelScreen != null
                            ? _modelScreen.position - (_devRot * Vector3.forward) * 0.03f
                            : _devPos + _devRot * new Vector3(0f, 0f, -0.02f);
                        lr = _devRot * Quaternion.Euler(0f, 180f, 0f);
                    }
                    else
                    {
                        lp = _model != null && _modelLens != null
                            ? _modelLens.position + (_devRot * Vector3.forward) * 0.01f
                            : _devPos + _devRot * new Vector3(0f, 0f, 0.02f);
                        lr = _devRot;
                    }
                    break;
            }
            RagdollLock(head.transform, dt, ref lp, ref lr); // ragdolled / dying: stay locked to the body bone
            SteadyTick(cfg, dt, ref lp, ref lr);
            _vertical = _orientOverride == 0 ? cfg.Vertical : _orientOverride == 2; // a livestream picks its own orientation
            if (_vertical) lr *= Quaternion.Euler(0f, 0f, 90f);
            bool onDevice = Mode == CamMode.Hand || Mode == CamMode.Selfie;
            float lk = onDevice && _held < 0 ? 1f : SmoothK(cfg, dt);
            bool bodyLocked = BodyMode || Mode == CamMode.Gun;
            if (!LensWithBody(lp, lk)) _lensPos = _hasLensPose && !bodyLocked ? Vector3.Lerp(_lensPos, lp, lk) : lp;
            _lensRot = _hasLensPose ? Quaternion.Slerp(_lensRot, lr, lk) : lr;
            if (OnHead) _lensRot = KeepUp(_lensRot, lr, 2f);
            _hasLensPose = true;
            ShowInHand(head, dt);
            float pathFov = 0f;
            if (_moveRecording) SampleMove(_lensPos, _lensRot, LensFov);
            if (_pathPlaying) EvalPath(cfg, dt, ref _lensPos, ref _lensRot, ref pathFov);
            else if (_movePlaying) EvalMove(Time.unscaledDeltaTime, ref _lensPos, ref _lensRot, ref pathFov);
            else if (ExternalLens != null && ExternalLens(out var exP, out var exR, out var exF))
            {
                // Timeline studio: the camera keyframes at this moment of the scene, or the flying camera.
                _lensPos = exP; _lensRot = exR * (_vertical ? Quaternion.Euler(0f, 0f, 90f) : Quaternion.identity); if (exF > 0f) pathFov = exF;
            }
            else if (FollowCamera != null)
            {
                // Timeline mod playback: ride along with Timeline's keyframed camera (position, rotation and zoom).
                try { var ft = FollowCamera.transform; _lensPos = ft.position; _lensRot = ft.rotation * (_vertical ? Quaternion.Euler(0f, 0f, 90f) : Quaternion.identity); pathFov = FollowCamera.fieldOfView; }
                catch { FollowCamera = null; }
            }
            SlowAim(cfg, dt, ref _lensRot, _lensPos); // slow-mo: turn gently toward the NPC or object being framed
            ShakeStrength = cfg.GunShake;
            var jolt = Shake() * StudioJolt(out var push);
            if (_vertical) { var up = Quaternion.Euler(0f, 0f, -90f); push = up * push; jolt = up * jolt * Quaternion.Euler(0f, 0f, 90f); }
            _lensGo.transform.SetPositionAndRotation(_lensPos + _lensRot * push, _lensRot * jolt);
            if (_hoverMat != null && _hoverWanted)
            {
                _hoverMat.mainTexture = _screenMat.mainTexture;
                bool sm = Mode == CamMode.Selfie;
                _hoverMat.mainTextureScale = new Vector2(sm ? -1f : 1f, 1f);
                _hoverMat.mainTextureOffset = new Vector2(sm ? 1f : 0f, 0f);
            }
            float ratio = cfg.PreviewWidth > 0 ? cfg.PreviewHeight / (float)cfg.PreviewWidth : 0.5625f;
            var portrait = new Vector4(_vertical ? 1f : 0f, ratio * ratio, 0f, 0f);
            if (portrait != _portraitSet && _screenMat != null)
            {
                _portraitSet = portrait;
                _screenMat.SetVector(PortraitId, portrait);
                if (_hoverMat != null) _hoverMat.SetVector(PortraitId, portrait);
            }
            float fov = Mode == CamMode.PoliceCam ? Mathf.Max(cfg.ChestFov, 115f) : BodyMode ? cfg.ChestFov : cfg.Fov;
            if (pathFov > 0f) fov = pathFov;             // timeline playback carries each keyframe's zoom
            _fovPlain = fov;
            fov *= SlowZoom(cfg, dt, fov, _lensPos);     // slow-mo: zoom in to frame the NPC / object (or a slow push in)
            fov = StudioFov(fov);
            if (Mathf.Abs(fov - _appliedFov) > 0.01f) { _appliedFov = fov; _cam.fieldOfView = fov; }
            float near = BodyMode ? 0.05f : 0.015f;
            if (_handNear && BodyMode) near = 0.01f;
            if (near != _appliedNear) { _appliedNear = near; _cam.nearClipPlane = near; }

            bool stereo = ShaderPack.HeadsetActive;
            if (stereo != _screenStereo && ShaderPack.Screen != null && _screenMat != null && _screenMat.shader == ShaderPack.Screen)
            {
                _screenStereo = stereo;
                ShaderPack.SetStereo(_screenMat, stereo);
                ShaderPack.SetStereo(_bezelMat, stereo);
                foreach (var m in _modelMats) if (m != null) ShaderPack.SetStereo(m, stereo);
                if (_hoverMat != null) ShaderPack.SetStereo(_hoverMat, stereo);
                if (_wristMat != null) ShaderPack.SetStereo(_wristMat, stereo);
            }
        }
    }
}
