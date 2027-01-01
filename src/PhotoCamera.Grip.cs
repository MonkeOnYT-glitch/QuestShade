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
        private const float BodyReach = 0.09f, SnapTime = 0.07f;
        private Vector3 _grabPosC; private Quaternion _grabRotC = Quaternion.identity;

        private void UpdateGrab(Config cfg, Camera head, bool gripL, bool gripR)
        {
            bool downL = gripL && !_prevGripL, downR = gripR && !_prevGripR;
            _prevGripL = gripL; _prevGripR = gripR;
            float now = Time.unscaledTime;
            if (StickyTick(cfg, head, downL, downR, gripL, gripR)) return;

            if (_held >= 0)
            {
                if (now < _grabCheckUntil && HandBusySafe(_held + 1)) { DropHold(cfg, true); return; }
                if (Hidden || !(_held == 0 ? gripL : gripR)) { DropHold(cfg, false); return; }
                int other = 1 - _held;
                if ((other == 0 ? downL : downR) && Reach(head, other) < float.MaxValue) StartHold(cfg, head, other, false);
                return;
            }
            if (Hidden || !_hasDevicePose || (!downL && !downR)) return;

            int bestHand = -1; float best = float.MaxValue;
            for (int h = 0; h < 2; h++)
            {
                if (h == 0 ? !downL : !downR) continue;
                if (HandBusySafe(h + 1)) continue;
                float d = Reach(head, h);
                if (d < best) { best = d; bestHand = h; }
            }
            if (bestHand >= 0) StartHold(cfg, head, bestHand, false);
        }

        // How far this hand is from the camera, whichever part of it is the closest.
        private float Reach(Camera head, int h)
        {
            if (!TryHandPose(head, h == 0 ? XRNode.LeftHand : XRNode.RightHand, out var hp, out _)) return float.MaxValue;
            var local = Quaternion.Inverse(_devRot) * (hp - _devPos);
            var body = _model != null ? _modelBounds : new Bounds(Vector3.zero, new Vector3(0.3f, 0.2f, 0.05f));
            float dd = (body.ClosestPoint(local) - local).magnitude;
            return dd <= BodyReach ? dd : float.MaxValue;
        }

        // It stays exactly how you grabbed it. Only from the menu ("put it in my hand") it goes to a handle, since it can be anywhere then.
        private void StartHold(Config cfg, Camera head, int h, bool toHandle)
        {
            if (!TryHandPose(head, h == 0 ? XRNode.LeftHand : XRNode.RightHand, out var hp, out var hr)) return;
            Quaternion rigRot; Vector3 rigPos;
            if (toHandle && _model != null)
            {
                rigRot = hr * Quaternion.Euler(cfg.GripAngle, 0f, 0f);
                rigPos = hp - rigRot * (h == 0 ? _modelHandleL : Vector3.zero);
            }
            else { rigRot = _devRot; rigPos = _devPos; }

            var inv = Quaternion.Inverse(hr);
            _grabRotC = inv * rigRot; _grabPosC = inv * (rigPos - hp);
            _grabOnHand = false;
            Transform ht = null;
            try { ht = HandTransform?.Invoke(h + 1); } catch { }
            if (ht != null)
            {
                var hinv = Quaternion.Inverse(ht.rotation);
                _grabRot = hinv * rigRot; _grabPos = hinv * (rigPos - ht.position);
                _grabOnHand = true;
            }
            bool handOver = _held >= 0;
            if (!handOver) { _blendPos = _devPos; _blendRot = _devRot; }
            _held = h;
            _pinned = false;
            _grabAt = Time.unscaledTime;
            _grabCheckUntil = _grabAt + 0.3f;
            ControlsDebug.Event($"camera grabbed by {(h == 0 ? "left" : "right")} hand");
            Mod.Log.Msg($"Camera grabbed ({(h == 0 ? "left" : "right")} hand{(toHandle ? ", on the handle" : "")}{(_grabOnHand ? "" : ", controller pose")})");
            Feedback?.Invoke(null, h == 0);
        }

        private void DropHold(Config cfg, bool cancel)
        {
            bool left = _held == 0;
            if (_shown && !cancel) _devPos = _shownAt; // it stays where you saw it
            _shown = false; _held = -1;
            _pinned = true;
            if (cancel) { _devPos = _blendPos; _devRot = _blendRot; Mod.Log.Msg("Camera grab skipped (your hand took an item)"); return; }
            Release(cfg);
            Mod.Log.Msg(_flying ? $"Camera let go ({_vel.magnitude:0.0} m/s)" : "Camera placed");
            ControlsDebug.Event("camera placed");
            Feedback?.Invoke(null, left);
        }

        private bool HandBusySafe(int hand) { try { return HandBusy != null && HandBusy(hand); } catch { return false; } }

        private bool HeldPose(Camera head, out Vector3 pos, out Quaternion rot)
        {
            pos = default; rot = default;
            Transform ht = null;
            if (_grabOnHand) { try { ht = HandTransform?.Invoke(_held + 1); } catch { } }
            if (ht != null) { rot = ht.rotation * _grabRot; pos = ht.position + ht.rotation * _grabPos; }
            else if (TryHandPose(head, _held == 0 ? XRNode.LeftHand : XRNode.RightHand, out var hp, out var hr)) { rot = hr * _grabRotC; pos = hp + hr * _grabPosC; }
            else return false;
            float t = (Time.unscaledTime - _grabAt) / SnapTime;
            if (t < 1f)
            {
                t = t * t * (3f - 2f * t);
                pos = Vector3.Lerp(_devPos, pos, t);
                rot = Quaternion.Slerp(_devRot, rot, t);
            }
            return true;
        }

        private void LayoutScreen()
        {
            if (_layoutMode == (int)Mode) return;
            _layoutMode = (int)Mode;

            bool hide = Detached && _screenLayer >= 0;
            _cam.cullingMask = ((_screenLayer >= 0 ? _fullMask & ~(1 << _screenLayer) : _fullMask) & (_seesMenu && !HideMenus ? ~0 : ~UiLayers)) | OverlayMask;

            bool selfie = Mode == CamMode.Selfie;
            if (_model != null)
            {
                _screenMat.mainTextureScale = new Vector2(selfie ? 1f : -1f, -1f);
                _screenMat.mainTextureOffset = new Vector2(selfie ? 0f : 1f, 1f);
                return;
            }
            bool flip = selfie && !PropActive;
            var face = flip ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity;
            _screen.transform.localRotation = face;
            _bezel.transform.localRotation = face;
            _screen.transform.localPosition = Vector3.zero;
            _bezel.transform.localPosition = new Vector3(0f, 0f, flip ? -0.002f : 0.002f);
            var s = _screen.transform.localScale;
            _screen.transform.localScale = new Vector3(selfie ? -Mathf.Abs(s.x) : Mathf.Abs(s.x), s.y, 1f);
        }

        // A Quest says where a controller points. OpenXR (every headset on PC) says how it's held instead, and that direction goes up along the handle, about
        // 60 degrees off. It has where it points as well, under another name, and the difference between the two never changes for a controller.
        private readonly Quaternion[] _tilt = new Quaternion[2]; private readonly float[] _tiltAt = new float[2]; private readonly int[] _tiltState = new int[2];
        private static readonly string[] PointNames = { "PointerRotation", "pointerRotation" };
        private Quaternion Tilt(InputDevice dev, Quaternion held, int h)
        {
            float now = Time.unscaledTime;
            if (_tiltState[h] != 0 && now < _tiltAt[h]) return _tilt[h];
            _tiltAt[h] = now + 5f; string name = dev.name ?? ""; bool found = false; var t = Quaternion.identity;
            foreach (var n in PointNames)
            {
                Quaternion p;
                try { if (!dev.TryGetFeatureValue(new InputFeatureUsage<Quaternion>(n), out p)) continue; } catch { continue; }
                float size = p.x * p.x + p.y * p.y + p.z * p.z + p.w * p.w, was = held.x * held.x + held.y * held.y + held.z * held.z + held.w * held.w;
                if (size < 0.9f || size > 1.1f || was < 0.9f) continue; // (not tracked yet)
                t = Quaternion.Inverse(held) * p; found = Quaternion.Angle(Quaternion.identity, t) < 100f; if (found) break;
            }
            if (!found) { if (_tiltState[h] == 2) return _tilt[h]; t = name.Contains("OpenXR") ? Quaternion.Euler(60f, 0f, 0f) : Quaternion.identity; }
            _tilt[h] = t; int state = found ? 2 : 1;
            if (_tiltState[h] != state) { _tiltState[h] = state; var e = t.eulerAngles; Mod.Log.Msg($"Camera: {(h == 1 ? "right" : "left")} controller '{name}' points {e.x:0}, {e.y:0}, {e.z:0} degrees from how it's held ({(found ? "from the headset" : "usual value")})"); }
            return t;
        }

        private bool TryHandPose(Camera head, XRNode node, out Vector3 pos, out Quaternion rot)
        {
            pos = default; rot = default;
            float now = Time.unscaledTime;
            if (now >= _nextDev || !_headDev.isValid || !_leftDev.isValid || !_rightDev.isValid)
            {
                _nextDev = now + 2f;
                _headDev = InputDevices.GetDeviceAtXRNode(XRNode.CenterEye);
                if (!_headDev.isValid) _headDev = InputDevices.GetDeviceAtXRNode(XRNode.Head);
                _leftDev = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
                _rightDev = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            }
            var dev = node == XRNode.RightHand ? _rightDev : _leftDev;
            var ht = head.transform;
            Vector3 hp = default; Quaternion hr = default;
            bool xr = _headDev.isValid && dev.isValid &&
                      (_headDev.TryGetFeatureValue(CommonUsages.centerEyePosition, out hp) || _headDev.TryGetFeatureValue(CommonUsages.devicePosition, out hp)) &&
                      (_headDev.TryGetFeatureValue(CommonUsages.centerEyeRotation, out hr) || _headDev.TryGetFeatureValue(CommonUsages.deviceRotation, out hr));
            if (!xr || !dev.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 lp) ||
                !dev.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion lr))
            {
                if (node == XRNode.RightHand) return false;
                pos = ht.position + ht.forward * 0.45f - ht.up * 0.15f;
                rot = ht.rotation * Quaternion.Euler(-25f, 0f, 0f);
                return true;
            }
            var R = ht.rotation * Quaternion.Inverse(hr);
            pos = ht.position + R * (lp - hp);
            rot = R * lr;
            if (Plat.PC) rot *= Tilt(dev, lr, node == XRNode.RightHand ? 1 : 0);
            return true;
        }
    }
}
