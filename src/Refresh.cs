using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace QuestShade
{
    // Less lag and smoother head turns when the game can't keep up with 90 Hz.
    // BONELAB runs its physics once per screen refresh (its own rule, never under 70 a second). A game that only reaches 45 fps on a 90 Hz
    // screen has to do all of its physics twice for every picture, which makes those pictures even later. At 72 Hz that is a fifth less
    // work, and every picture is shown for exactly 1 or 2 refreshes instead of 2, then 3, then 2: that uneven rhythm is the judder you feel
    // when you turn your head. Videos and streams always need the time, so it goes down as soon as one starts.
    // It stays down in the next level too, and goes back up when the game easily keeps up for a while.
    internal static class Refresh
    {
        private static float _ema = -1f, _slowFor, _fastFor, _ignoreUntil, _retryWait = 60f, _orig, _checkAt;
        private static bool _lowered, _dead, _forVideo;

        public static void OnSceneLoaded()
        {
            _ignoreUntil = Time.unscaledTime + (_lowered ? 8f : 25f); _ema = -1f; _slowFor = _fastFor = 0f;
        }

        public static void Tick(bool on, bool video, float dt)
        {
            if (_dead || Plat.PC) return; // on PC the headset's own software decides
            if (!on) { if (_lowered) Restore("switched off"); return; }
            if (video && !_lowered) { if (!_forVideo) { _forVideo = true; if (Lower("a video or stream is on")) return; } }
            else if (!video) _forVideo = false;
            if (dt <= 0f || dt > 0.5f || Time.unscaledTime < _ignoreUntil) return;
            _ema = _ema < 0f ? dt : Mathf.Lerp(_ema, dt, 0.03f);
            float fps = 1f / _ema;
            if (!_lowered)
            {
                // Well under 90 for a while (but not a loading hitch): switch down.
                _slowFor = fps < 75f && fps > 12f ? _slowFor + dt : 0f;
                if (_slowFor < 6f) return;
                _slowFor = 0f;
                if (!Lower($"the game runs {fps:0} fps")) _ignoreUntil = Time.unscaledTime + 60f; // already 72 (or the rate can't be read)
            }
            else
            {
                // The game may set its own rate again in a new level.
                if (Time.unscaledTime > _checkAt) { _checkAt = Time.unscaledTime + 5f; if (Hz() > 85f) Set(72f); }
                // Keeping up with 72 the whole time: maybe it can do 90 again.
                _fastFor = fps > 70f && !video ? _fastFor + dt : 0f;
                if (_fastFor > _retryWait) { _retryWait = Mathf.Min(_retryWait * 2f, 600f); Restore("the game keeps up again"); _ignoreUntil = Time.unscaledTime + 15f; }
            }
        }

        private static bool Lower(string why)
        {
            float hz = Hz();
            if (hz < 85f || !Set(72f)) return false;
            _orig = hz; _lowered = true; _fastFor = 0f; _checkAt = Time.unscaledTime + 5f;
            Mod.Log.Msg($"Smooth turning: {why}, so the headset goes from {hz:0} to 72 Hz (a fifth less physics to do, even frames)");
            return true;
        }

        internal static float Hz()
        {
            if (Plat.Quest) try { float r = QuestHz(); if (r > 30f) return r; } catch { }
            try { return UnityEngine.XR.XRDevice.refreshRate; } catch { return 0f; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)] private static float QuestHz() => Unity.XR.Oculus.Performance.TryGetDisplayRefreshRate(out float r) ? r : 0f;
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool QuestSet(float hz) => Unity.XR.Oculus.Performance.TrySetDisplayRefreshRate(hz);

        private static bool Set(float hz)
        {
            try { return QuestSet(hz); }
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
