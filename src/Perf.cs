using UnityEngine;
using UnityEngine.XR;

namespace QuestShade
{
    internal static class Perf
    {
        public static int Level { get; private set; }
        // The game runs below about 60% of the headset's speed: cheaper versions of things that look nearly the same.
        public static bool Light { get; private set; }
        // "Dynamic performance": off = everything stays at the chosen quality, however slow the game gets.
        public static bool Dynamic = true;
        private static float _lightFor, _wait = 12f; // waits longer before every new try at full quality, so it doesn't keep switching
        private static float _ema = -1f, _overFor, _underFor, _target = 1f / 72f;
        private static float _nextRefresh, _ignoreUntil;
        private static float _back = 5f, _backAt = -999f; // a step back up that didn't last: wait twice as long before the next try, or things keep switching on and off
        public static void OnSceneLoaded() { _ignoreUntil = Time.unscaledTime + 20f; _ema = -1f; _overFor = _underFor = 0f; _wait = 12f; _back = 5f; }
        // How many times too slow before the next step (on 90 Hz: under 56, 43, 30 and 22 fps). It used to wait until 41 fps to do anything.
        // 1: crisp, smaller shadow maps, slower camera screen. 2: no wet floors, 60 fps videos go on at 30. 3: no real lights. 4: no bloom in videos.
        private static readonly float[] Trip = { 1.6f, 2.1f, 3f, 4f };
        private static readonly float[] Hold = { 3f, 3f, 4f, 6f };

        public static void Tick(float dt)
        {
            if (!Dynamic) { if (Level != 0 || Light) { Level = 0; Light = false; Mod.Log.Msg("Perf: dynamic performance is off, full quality"); } _lightFor = _overFor = _underFor = 0f; return; }
            if (dt <= 0f || dt > 0.5f) return;
            if (Time.unscaledTime < _ignoreUntil) return;
            float now = Time.unscaledTime;
            if (now > _nextRefresh)
            {
                _nextRefresh = now + 5f;
                float hz = 72f;
                try { if (XRDevice.refreshRate > 30f) hz = XRDevice.refreshRate; } catch { }
                _target = 1f / hz;
            }
            _ema = _ema < 0f ? dt : Mathf.Lerp(_ema, dt, 0.03f);
            float ratio = _ema / _target;
            _lightFor = (Light ? ratio < 1.15f && Level == 0 : ratio > 1.3f) ? _lightFor + dt : 0f;
            if (_lightFor > (Light ? _wait : 4f)) { Light = !Light; _lightFor = 0f; if (!Light) _wait = Mathf.Min(_wait * 2f, 120f); Mod.Log.Msg($"Perf: {1f / _ema:0} fps - {(Light ? "lighter" : "full")} shadows"); }
            if (Level < 4 && ratio > Trip[Level]) { _overFor += dt; _underFor = 0f; }
            else if (Level > 0 && ratio < Trip[Level - 1] * 0.75f) { _underFor += dt; _overFor = 0f; }
            else { _overFor = 0f; _underFor = 0f; }
            if (Level < 4 && _overFor > Hold[Level]) { Level++; _overFor = 0f; if (now - _backAt < 60f) _back = Mathf.Min(_back * 2f, 160f); Mod.Log.Msg($"Perf: game far behind ({_ema * 1000f:0.0} ms vs {_target * 1000f:0.0}) - QuestShade load level {Level}"); }
            else if (_underFor > _back && Level > 0) { Level--; _underFor = 0f; _backAt = now; Mod.Log.Msg($"Perf: recovered - QuestShade load level {Level}"); }
        }

        public static int PreviewFps(int wanted, bool inUse)
        {
            int fps = Mathf.Max(1, wanted);
            if (!inUse) fps = Mathf.Min(fps, 18);
            if (Level >= 1) fps = Mathf.Min(fps, 15);
            if (Level >= 2) fps = Mathf.Min(fps, 10);
            return fps;
        }
        // 1 = as fast as the headset wants, 2 = half of that.
        public static float Behind => Dynamic && _ema > 0f ? _ema / _target : 1f;
        // This frame took much longer than usual: a bad moment to draw the level a second time for the camera's screen.
        public static bool Hitch(float dt) => Dynamic && dt > Mathf.Max(_target, _ema) * 1.5f;
        public static bool PreviewExtras => Level < 4;
        public static bool RecordingExtras => Level < 4;
        // The game can't keep up with a 60 fps video: nearly every frame would draw the level twice, which slows it down even more.
    }
}
