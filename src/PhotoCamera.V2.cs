using System;
using UnityEngine;
using UnityEngine.XR;

namespace QuestShade
{
    // 2.0 camera features: zoom by hand, throwing, gun cam, camera light, steady cam, wrist preview.
    internal sealed partial class PhotoCamera
    {
        public bool TrigL, TrigR;             // set by Mod each frame
        public Func<Transform> GunMuzzle;     // the muzzle of the gun you hold (or held last)
        public Func<Transform> OwnRoot;       // your rig, so a thrown camera doesn't bounce off you
        public Action<float> ZoomChanged;     // zoom gesture finished: save it

        private int _v2Fails;
        private void V2Failed(Exception e) { _v2Fails++; _flying = false; Mod.Log.Error($"New camera features failed{(_v2Fails >= 3 ? ", off until you restart" : "")}: {e}"); }

        // ---- Zoom by hand: hold the camera, squeeze the other (empty) hand's trigger, and move the hands apart / together.
        private bool _zooming, _zoomLabel; private float _zoomD0, _zoomF0, _zoomBuzz, _zoomTextUntil, _zoomTimes = 1f;
        public bool Zooming => _zooming;

        private bool UsesChestFov => BodyMode;

        private void ZoomTick(Config cfg, Camera head)
        {
            int hand = HoldingHand;
            bool want = cfg.PinchZoom && Mod.BetaOn && hand != 0 && (hand == 1 ? TrigR : TrigL) && Mode != CamMode.PoliceCam;
            if (want && !_zooming && HandBusySafe(3 - hand)) want = false;
            if (!want || !TryHandPose(head, hand == 1 ? XRNode.RightHand : XRNode.LeftHand, out var op, out _))
            {
                if (_zooming) { _zooming = false; ZoomChanged?.Invoke(UsesChestFov ? cfg.ChestFov : cfg.Fov); }
                return;
            }
            float d = Mathf.Max(0.06f, Vector3.Distance(op, _devPos));
            if (!_zooming)
            {
                if (d > 0.9f) return;
                _zooming = true; _zoomD0 = d; _zoomF0 = UsesChestFov ? cfg.ChestFov : cfg.Fov; _zoomBuzz = _zoomF0;
                return;
            }
            // Doubling the distance between your hands doubles the zoom.
            float half = Mathf.Tan(_zoomF0 * 0.5f * Mathf.Deg2Rad) * _zoomD0 / d;
            float fov = Mathf.Clamp(Mathf.Atan(half) * 2f * Mathf.Rad2Deg, 10f, 130f);
            if (UsesChestFov) cfg.ChestFov = fov; else cfg.Fov = fov;
            _zoomTimes = 0.57735f / Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad); _zoomTextUntil = Time.unscaledTime + 1.2f; // the text above the camera, see UpdateLabel. 60 degrees = 1x
            if (Mathf.Abs(fov - _zoomBuzz) > 5f) { _zoomBuzz = fov; Feedback?.Invoke(null, hand != 1); }
        }

        // ---- Put in a hand from the menu: it stays there without holding grip. Squeeze that hand's grip and let go to place it.
        internal bool Sticky => _sticky >= 0;
        private int _sticky = -1; private bool _stickyArmed;
        public bool BringToHand(Config cfg, Camera head, int hand)
        {
            if (PropActive) return BringToHand(hand);
            if (!Open || Hidden || head == null || HandBusySafe(hand)) return false;
            if (!_hasDevicePose) { SpawnPose(head, out _devPos, out _devRot); _hasDevicePose = true; }
            _flying = false;
            StartHold(cfg, head, hand - 1, hand == 1 ? 1 : 0);
            if (_held != hand - 1) return false;
            _sticky = _held; _stickyArmed = false;
            return true;
        }
        private bool StickyTick(Config cfg, Camera head, bool downL, bool downR, bool gripL, bool gripR)
        {
            if (_held < 0 || _sticky != _held) { _sticky = -1; return false; }
            if (Hidden) { _sticky = -1; return false; }
            int other = 1 - _held;
            if ((other == 0 ? downL : downR) && !HandBusySafe(other + 1) && Reach(head, other, out int handle) < float.MaxValue) { _sticky = -1; StartHold(cfg, head, other, handle); return true; }
            if (_held == 0 ? downL : downR) _stickyArmed = true;
            if (_stickyArmed && !(_held == 0 ? gripL : gripR)) { _sticky = -1; DropHold(cfg, false); }
            return true;
        }

        // ---- Throwing / dropping. Our own small simulation instead of a Rigidbody: nothing in the game can grab, break or
        // get stuck on it, and it works the same on every map.
        private bool _flying; private Vector3 _vel, _spin, _holdVel, _holdSpin, _lastDev; private Quaternion _lastDevRot = Quaternion.identity; private bool _haveLast;
        private float _restFor, _flyFor;
        private const float CamRadius = 0.07f;

        private void Release(Config cfg)
        {
            if (!cfg.ThrowCamera || !Mod.BetaOn) return;
            _flying = true; _restFor = 0f; _flyFor = 0f;
            _vel = Vector3.ClampMagnitude(_holdVel * 1.2f, 14f);
            _spin = Vector3.ClampMagnitude(_holdSpin, 18f);
        }

        // After the pose is known: remember how fast the hand is moving it.
        private void TrackHoldSpeed(float dt)
        {
            if (_held < 0 || dt <= 0f) { _haveLast = false; return; }
            if (_haveLast)
            {
                float k = 1f - Mathf.Exp(-dt * 18f);
                _holdVel = Vector3.Lerp(_holdVel, (_devPos - _lastDev) / dt, k);
                (_devRot * Quaternion.Inverse(_lastDevRot)).ToAngleAxis(out float deg, out var axis);
                if (deg > 180f) deg -= 360f;
                if (!float.IsNaN(axis.x) && !float.IsInfinity(axis.x)) _holdSpin = Vector3.Lerp(_holdSpin, axis * (deg * Mathf.Deg2Rad / dt), k);
            }
            else { _holdVel = Vector3.zero; _holdSpin = Vector3.zero; }
            _haveLast = true; _lastDev = _devPos; _lastDevRot = _devRot;
        }

        private bool HitWorld(Vector3 from, Vector3 dir, float len, out RaycastHit best)
        {
            best = default; bool any = false;
            Transform own = null; try { own = OwnRoot?.Invoke(); } catch { }
            var hits = Physics.SphereCastAll(from, CamRadius, dir, len, ~(1 << 2), QueryTriggerInteraction.Ignore);
            for (int i = 0; hits != null && i < hits.Length; i++)
            {
                var h = hits[i]; var c = h.collider;
                if (c == null || h.distance <= 0f) continue; // distance 0 = already overlapping: can't tell which way is out
                if (own != null && c.transform.IsChildOf(own)) continue;
                if (!any || h.distance < best.distance) { best = h; any = true; }
            }
            return any;
        }

        private void FlyTick(Camera head, float dt)
        {
            if (!_flying) return;
            if (_held >= 0 || PropActive || !_pinned) { _flying = false; return; }
            dt = Mathf.Min(dt, 0.05f);
            _flyFor += dt;
            _vel += Physics.gravity * dt;
            float left = dt;
            for (int step = 0; step < 3 && left > 1e-4f; step++)
            {
                float speed = _vel.magnitude;
                if (speed < 1e-4f) break;
                var dir = _vel / speed; float len = speed * left;
                if (!HitWorld(_devPos, dir, len + 0.005f, out var hit)) { _devPos += dir * len; break; }
                float go = Mathf.Max(0f, hit.distance - 0.005f);
                _devPos += dir * go;
                left -= go / speed;
                float into = Vector3.Dot(_vel, hit.normal);
                if (into < 0f)
                {
                    var along = _vel - hit.normal * into;
                    bool floor = hit.normal.y > 0.5f;
                    _vel = along * (floor ? 0.75f : 0.85f) - hit.normal * into * (-into > 0.8f ? 0.35f : 0f);
                    _spin *= 0.6f;
                    if (-into > 1.2f) Feedback?.Invoke(null, false);
                    if (floor && _vel.magnitude < 0.35f) { _restFor += dt; if (_restFor > 0.12f) { _flying = false; break; } }
                }
                else break;
            }
            float sp = _spin.magnitude;
            if (sp > 0.01f) _devRot = Quaternion.AngleAxis(sp * dt * Mathf.Rad2Deg, _spin / sp) * _devRot;
            _spin *= Mathf.Exp(-dt * 0.4f);
            // Fell out of the map (or somehow never lands): bring it back in front of you.
            if (_devPos.y < head.transform.position.y - 60f || _flyFor > 20f)
            {
                _flying = false;
                if (_devPos.y < head.transform.position.y - 60f) { SpawnPose(head, out _devPos, out _devRot); Mod.Log.Msg("Camera fell out of the map: brought back"); }
            }
        }

        // ---- Gun cam.
        private Transform _gunT; private float _gunAt; private bool _gunMissing;
        private bool GunPose(Config cfg, Transform ht, out Vector3 lp, out Quaternion lr)
        {
            if (Time.unscaledTime >= _gunAt)
            {
                _gunAt = Time.unscaledTime + 0.25f;
                Transform t = null; try { t = GunMuzzle?.Invoke(); } catch { }
                if (t != null) _gunT = t; // keeps riding the last gun when you let go of it
            }
            bool ok = false; try { ok = _gunT != null && _gunT.gameObject.activeInHierarchy; } catch { _gunT = null; }
            if (!ok)
            {
                if (!_gunMissing) { _gunMissing = true; Mod.Log.Msg("Gun cam: no gun in your hands, showing first person until you pick one up"); }
                lp = ht.position + ht.forward * 0.06f; lr = ht.rotation; return false;
            }
            _gunMissing = false;
            lr = _gunT.rotation;
            lp = _gunT.position + lr * new Vector3(cfg.GunCamSide, cfg.GunCamUp, -cfg.GunCamBack);
            return true;
        }

        // ---- Steady cam for the body and gun cams: evens out head bob and shake, and keeps the horizon level.
        private Quaternion _steadyRot = Quaternion.identity; private float _steadyY; private bool _haveSteady; private CamMode _steadyMode;
        private void SteadyTick(Config cfg, float dt, ref Vector3 lp, ref Quaternion lr)
        {
            float s = Mod.BetaOn ? cfg.Steady : 0f;
            if (OnHead) s = Mathf.Max(s, 0.4f); // head cams always even out small shakes; real turns are still followed quickly
            if (s <= 0.01f || _boneLocked || !(BodyMode || Mode == CamMode.Gun)) { _haveSteady = false; return; }
            var f = lr * Vector3.forward;
            if (Mathf.Abs(f.y) < 0.95f) lr = Quaternion.Slerp(lr, Quaternion.LookRotation(f, Vector3.up), s);
            if (!_haveSteady || _steadyMode != Mode || Mathf.Abs(lp.y - _steadyY) > 0.6f) { _haveSteady = true; _steadyMode = Mode; _steadyRot = lr; _steadyY = lp.y; return; }
            // Small shakes are smoothed hard, real turns are followed quickly.
            float off = Quaternion.Angle(_steadyRot, lr);
            float rate = Mathf.Lerp(30f, 3f, s) + off * 0.35f;
            _steadyRot = Quaternion.Slerp(_steadyRot, lr, 1f - Mathf.Exp(-dt * rate));
            if (OnHead) _steadyRot = KeepUp(_steadyRot, lr, 3f);
            _steadyY = Mathf.Lerp(_steadyY, lp.y, 1f - Mathf.Exp(-dt * Mathf.Lerp(40f, 8f, s)));
            lr = _steadyRot;
            lp.y = Mathf.Clamp(_steadyY, lp.y - 0.06f * s, lp.y + 0.06f * s);
        }

        // ---- Camera light.
        private Light _light;
        public Light LightOn { get { try { return _light != null && _light.isActiveAndEnabled ? _light : null; } catch { return null; } } }
        private void LightTick(Config cfg)
        {
            bool want = cfg.CamLight && Mod.BetaOn && Open && !Hidden;
            if (!want) { if (_light != null && _light.enabled) _light.enabled = false; return; }
            if (_light == null)
            {
                var go = new GameObject("QuestShade_CamLight");
                go.transform.SetParent(_lensGo.transform, false);
                _light = go.AddComponent<Light>();
                _light.type = LightType.Spot; _light.color = new Color(1f, 0.96f, 0.9f);
                _light.spotAngle = 75f; _light.innerSpotAngle = 45f; _light.range = 12f;
                _light.renderMode = LightRenderMode.ForcePixel; _light.shadows = LightShadows.None;
            }
            if (!_light.enabled) _light.enabled = true;
            float p = 2.2f * cfg.CamLightPower;
            if (Mathf.Abs(_light.intensity - p) > 0.01f) _light.intensity = p;
        }

        // ---- Wrist preview: what the camera sees, on your wrist. Only you see it.
        private GameObject _wrist; private Material _wristMat; private MeshRenderer _wristR;
        private bool _wristShown;
        private void WristTick(Config cfg, Camera head)
        {
            Transform hand = null;
            bool want = cfg.WristPreview && Mod.BetaOn && Open && !Hidden && cfg.PreviewEnabled && _screenLayer >= 0;
            // No need for it while the camera itself is in your hand, showing the same picture.
            if (want && HoldingHand != 0 && !Detached) want = false;
            if (want) { try { hand = HandTransform?.Invoke(cfg.WristPreviewRight ? 2 : 1); } catch { } }
            _wristShown = hand != null;
            if (hand == null) { if (_wrist != null && _wrist.activeSelf) _wrist.SetActive(false); return; }
            if (_wrist == null)
            {
                _wristMat = new Material(_screenMat.shader) { name = "QuestShade_Wrist", hideFlags = HideFlags.HideAndDontSave, renderQueue = _screenMat.renderQueue };
                if (_screenMat.shader == ShaderPack.Screen) ShaderPack.SetStereo(_wristMat, ShaderPack.HeadsetActive);
                _wrist = MakeQuad("WristPreview", _wristMat);
                _wristR = _wrist.GetComponent<MeshRenderer>();
            }
            if (!_wrist.activeSelf) _wrist.SetActive(true);
            if (_wrist.layer != _screenLayer) _wrist.layer = _screenLayer;
            var tex = _screenMat.mainTexture;
            if (_wristMat.mainTexture != tex) _wristMat.mainTexture = tex;
            _wristMat.SetVector(PortraitId, _portraitSet);
            var pos = hand.position + Vector3.up * 0.1f;
            var to = pos - head.transform.position;
            _wrist.transform.SetPositionAndRotation(pos, to.sqrMagnitude > 1e-4f ? Quaternion.LookRotation(to, Vector3.up) : hand.rotation);
            _wrist.transform.localScale = new Vector3(0.16f, 0.09f, 1f);
        }

        private void OnSceneLoadedV2() { _flying = false; _haveLast = false; _gunT = null; _haveSteady = false; _zooming = false; }
    }
}
