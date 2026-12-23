using UnityEngine;

namespace QuestShade
{
    // Keeps a camera that's worn on the body on that body while it's limp. In normal play it learns where the camera sits on the bone (head or chest);
    // the moment the body goes limp that place is kept, so the camera falls, rolls and lands with the avatar instead of staying with the headset.
    internal sealed class BodyLock
    {
        public bool Locked { get; private set; }
        public string Why = "";
        private bool _have, _fromRig; private Vector3 _pos; private Quaternion _rot = Quaternion.identity, _smooth = Quaternion.identity;
        private float _usual, _back, _mix;

        // Limp before anything could be learned (camera opened or mode changed while you lie there): this place is used.
        public void Guess(Vector3 pos, Quaternion rot) { if (_have) return; _have = true; _pos = pos; _rot = rot; }

        public void Reset() { Locked = false; _have = false; _mix = 0f; }

        // off: the game or a ragdoll mod switched the body off, or you're dying. sep: how far the body's head is from yours.
        // Returns 1 when it just locked, -1 when it just let go, 0 otherwise.
        public int Tick(bool off, float sep, Vector3 bonePos, Quaternion boneRot, float dt, ref Vector3 pos, ref Quaternion rot)
        {
            int said = 0; var inv = Quaternion.Inverse(boneRot);
            if (!Locked)
            {
                if ((off || sep > 0.35f) && _have) { Locked = true; _fromRig = off; _back = 0f; _smooth = _mix > 0f ? _smooth : boneRot * _rot; said = 1; }
                else if (!off)
                {
                    // Averaged a little, so a fast turn at the wrong moment doesn't stay in. A body that is already drifting away teaches nothing.
                    var p = inv * (pos - bonePos); var r = inv * rot;
                    if (!_have) { _have = true; _pos = p; _rot = r; _usual = sep; }
                    else if (sep < _usual + 0.08f) { float k = 1f - Mathf.Exp(-dt * 5f); _pos = Vector3.Lerp(_pos, p, k); _rot = Quaternion.Slerp(_rot, r, k); }
                    _usual = Mathf.Lerp(_usual, sep, 1f - Mathf.Exp(-dt * 0.7f));
                }
            }
            else
            {
                if (off) { _fromRig = true; _back = 0f; }
                else if (sep > 0.35f || (sep > 0.22f && !_fromRig)) _back = 0f;
                else { _back += dt; if (_back > (sep < 0.22f ? 0.3f : 1.2f)) { Locked = false; said = -1; } }      // your body is back with you
            }
            _mix = Mathf.MoveTowards(_mix, Locked ? 1f : 0f, dt / (Locked ? 0.12f : 0.35f));     // no jump, neither when it starts nor when it ends
            if (_mix <= 0f) return said;
            // A limp head shakes on every hit. That's evened out, but the aim never falls far behind the head, or it would look across its own body.
            var want = boneRot * _rot;
            _smooth = Quaternion.RotateTowards(want, Quaternion.Slerp(_smooth, want, 1f - Mathf.Exp(-dt * 16f)), 12f);
            float m = _mix * _mix * (3f - 2f * _mix);
            pos = Vector3.Lerp(pos, bonePos + boneRot * _pos, m); rot = Quaternion.Slerp(rot, _smooth, m);
            return said;
        }
    }
}
