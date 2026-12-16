using System;
using UnityEngine;

namespace QuestShade
{
    // Smoother head turns when the game can't keep up with 90 Hz. At 90 Hz a game running 36-60 fps shows its frames for 2, then 3, then 2
    // refreshes: that uneven rhythm is the judder you feel when you turn your head. At 72 Hz the same game shows every frame for exactly
    // 1 or 2 refreshes, so turning looks even. It goes back to the headset's own rate when a level loads, and tries again if the game
    // keeps up with 72 easily for a while. Nothing happens on a headset that already runs at 72 or lower.
    internal static class Refresh
    {
        private static float _ema = -1f, _slowFor, _fastFor, _ignoreUntil, _retryWait = 60f, _orig;
        private static bool _lowered, _dead;

        public static void OnSceneLoaded() { Restore("a new level"); _ignoreUntil = Time.unscaledTime + 25f; _ema = -1f; _slowFor = _fastFor = 0f; }

        public static void Tick(bool on, float dt)
        {
            if (_dead) return;
            if (!on) { if (_lowered) Restore("switched off"); return; }
            if (dt <= 0f || dt > 0.5f || Time.unscaledTime < _ignoreUntil) return;
            _ema = _ema < 0f ? dt : Mathf.Lerp(_ema, dt, 0.03f);
            float fps = 1f / _ema;
            if (!_lowered)
            {
                // Well under 90 for a while (but not a loading hitch): switch down.
                _slowFor = fps < 75f && fps > 20f ? _slowFor + dt : 0f;
                if (_slowFor < 10f) return;
                _slowFor = 0f;
                float hz = Hz();
                if (hz < 85f) { _ignoreUntil = Time.unscaledTime + 60f; return; } // already 72 (or the rate can't be read)
                if (!Set(72f)) return;
                _orig = hz; _lowered = true; _fastFor = 0f;
                Mod.Log.Msg($"Smooth turning: the game runs {fps:0} fps, so the headset goes from {hz:0} to 72 Hz (even frames, less judder)");
            }
            else
            {
                // Keeping up with 72 the whole time: maybe it can do 90 again.
                _fastFor = fps > 70f ? _fastFor + dt : 0f;
                if (_fastFor > _retryWait) { _retryWait = Mathf.Min(_retryWait * 2f, 600f); Restore("the game keeps up again"); _ignoreUntil = Time.unscaledTime + 15f; }
            }
        }

        private static float Hz()
        {
            try { if (Unity.XR.Oculus.Performance.TryGetDisplayRefreshRate(out float r) && r > 30f) return r; } catch { }
            try { return UnityEngine.XR.XRDevice.refreshRate; } catch { return 0f; }
        }

        private static bool Set(float hz)
        {
            try { return Unity.XR.Oculus.Performance.TrySetDisplayRefreshRate(hz); }
            catch (Exception e) { _dead = true; Mod.Log.Warning("Smooth turning isn't possible here: " + e.Message); return false; }
        }

        private static void Restore(string why)
        {
            if (!_lowered) return;
            _lowered = false;
            if (_orig > 30f && Set(_orig)) Mod.Log.Msg($"Smooth turning: back to {_orig:0} Hz ({why})");
        }
    }
}
