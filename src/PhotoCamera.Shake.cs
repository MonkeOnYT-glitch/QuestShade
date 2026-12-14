using UnityEngine;

namespace QuestShade
{
    // Gunshots shake the in-game camera (photos, videos, streams). The headset's own view is never touched.
    internal sealed partial class PhotoCamera
    {
        private float _kick, _kickT, _kickRoll; private static bool _shakeLogged;
        public float ShakeStrength; // 0 = off

        public void Gunshot(Vector3 from)
        {
            if (ShakeStrength <= 0.01f || !Open || _lensGo == null) return;
            float d = Vector3.Distance(from, _lensPos);
            if (d > 25f) return;
            float near = 1f / (1f + d * d / 36f); // your own gun shakes it fully, one 6 m away half as much
            _kick = Mathf.Min(_kick + near * 0.8f, 1.6f); // full auto builds up, but only so far
            _kickT = 0f; _kickRoll = Random.value < 0.5f ? -1f : 1f;
            if (!_shakeLogged) { _shakeLogged = true; Mod.Log.Msg($"Camera shake: first gunshot, {d:0.0} m away"); }
        }

        // A quick jolt upwards that rattles out in about a third of a second. Only the picture moves: the camera itself stays where it is.
        private Quaternion Shake()
        {
            if (_kick < 0.005f) { _kick = 0f; return Quaternion.identity; }
            float dt = Mathf.Min(Time.deltaTime, 0.05f); // slow-mo slows the shake down too
            _kickT += dt; _kick *= Mathf.Exp(-9f * dt);
            float a = _kick * ShakeStrength, t = _kickT;
            return Quaternion.Euler(-2.4f * a * Mathf.Cos(t * 48f), 1.3f * a * Mathf.Sin(t * 61f) * _kickRoll, 1.8f * a * Mathf.Sin(t * 39f) * _kickRoll);
        }
    }
}
