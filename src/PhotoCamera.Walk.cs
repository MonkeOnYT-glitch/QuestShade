using UnityEngine;
using UnityEngine.XR;

namespace QuestShade
{
    // No shaking while you walk with the camera in your hand.
    // BONELAB moves your body a fixed number of times a second (72), and that is hardly ever exactly as often as there are pictures. At 40 fps it's 2, 2, 2, then
    // 1 step per picture, so your body, and the camera in its hand, jerk forward in that rhythm. Nobody sees it in the world far away, but on your own
    // face half a metre from the lens it's a hard shake.
    internal sealed partial class PhotoCamera
    {
        private Vector3 _chestAt, _chestWas, _chestVel, _lensRel; private float _chestTime; private bool _haveChest, _haveRel; private CamMode _relMode;
        private Vector3 _gripOff, _shownAt; private bool _haveGrip, _shown; private Transform _chestBone; private float _nextChest;

        // Your chest right after its last step, and how fast it goes.
        private bool ChestNow()
        {
            float now = Time.unscaledTime;
            if (_chestBone == null || now > _nextChest) { _nextChest = now + 1f; Transform b = null; try { b = BodyBone != null ? BodyBone(false) : null; } catch { } if (b == null) { _haveChest = false; return false; } if (_chestBone == null || b.Pointer != _chestBone.Pointer) { _chestBone = b; _haveChest = false; } }
            var at = _chestBone.position; float t = Time.fixedTime, dt = t - _chestTime;
            if (!_haveChest || dt < 0f || (at - _chestWas).sqrMagnitude > 1f) { _chestVel = Vector3.zero; _chestWas = at; _chestTime = t; _haveChest = true; }
            else if (dt > 1e-5f) { _chestVel = Vector3.Lerp(_chestVel, (at - _chestWas) / dt, 0.6f); _chestWas = at; _chestTime = t; }
            _chestAt = at; return true;
        }

        // The lens is smoothed compared to your body, not to the world. Selfie: it makes the same steps as your body, so you stand still in the picture.
        // Filming the world: it goes on evenly in between two steps.
        private bool LensWithBody(Vector3 lp, float k)
        {
            if (_held < 0 || !(Mode == CamMode.Hand || Mode == CamMode.Selfie) || !ChestNow()) { _haveRel = false; return false; }
            var rel = lp - _chestAt;
            _lensRel = _haveRel && _relMode == Mode && (rel - _lensRel).sqrMagnitude < 1f ? Vector3.Lerp(_lensRel, rel, k) : rel; _haveRel = true; _relMode = Mode;
            _lensPos = _chestAt + _lensRel;
            // (how much the lens looks at you: turned around by hand counts as a selfie too)
            float atYou = Vector3.Dot(_lensRot * Vector3.forward, (_chestAt - _lensPos).normalized);
            _lensPos += _chestVel * (Mathf.Clamp01((0.45f - atYou) / 0.3f) * Mathf.Clamp(Time.time - Time.fixedTime, 0f, Time.fixedDeltaTime));
            return true;
        }

        // What you see in your hand: your real hand moves with every picture, only the distance from it to the game's hand is smoothed (that one makes steps).
        private void ShowInHand(Camera head, float dt)
        {
            _shown = false;
            if (_held < 0 || !_grabOnHand || !TryHandPose(head, _held == 0 ? XRNode.LeftHand : XRNode.RightHand, out var hp, out _)) { _haveGrip = false; return; }
            var off = _devPos - hp;
            if (!_haveGrip || Time.unscaledTime - _grabAt < SnapTime * 2f) _gripOff = off;
            else { _gripOff = Vector3.Lerp(_gripOff, off, 1f - Mathf.Exp(-dt * 10f)); _gripOff = off + Vector3.ClampMagnitude(_gripOff - off, 0.05f); } // (never looks let go)
            _haveGrip = true; _shown = true; _shownAt = hp + _gripOff;
        }

        // Right before the headset's picture is drawn: the game may have moved your head once more since then.
        public void BeforeHead(Camera head)
        {
            if (!_shown || _held < 0 || _device == null || head == null) return;
            if (TryHandPose(head, _held == 0 ? XRNode.LeftHand : XRNode.RightHand, out var hp, out _)) _shownAt = hp + _gripOff;
            _device.transform.position = _shownAt;
        }
    }
}
