using System;
using UnityEngine;

namespace QuestShade
{
    // Stops the physics from dragging a slow game down even further.
    // BONELAB does its physics a fixed number of times a second (as often as the screen refreshes, 90 or 120). When pictures take longer than that, it has
    // to do two, three or four rounds of it for every single picture, which makes the next picture later still: with other players around that is most
    // of the lag. So while the game can't keep up, it gets fewer rounds: 72 a second, which is what it does by itself on a 72 Hz screen, and in a
    // Fusion lobby 60 when that isn't enough. The moment the game keeps up again, so does the physics. Nothing about the picture or the
    // screen's refresh rate changes.
    internal static class PhysicsPace
    {
        private static readonly float[] Rates = { 72f, 60f, 50f }; // the last one only in lobbies
        private static float _normal, _ema = -1f, _slow, _fast, _quiet; private static int _at = -1; private static bool _dead, _boost; private static float _boostAt; private static int _said;
        public static bool FilmToo = false; // while recording, one step down as soon as the game can't keep up: every extra round costs the video pictures
        public static int Test = -2; // tests: -1 = never, 0.. = always this one

        public static void OnLevel() { _quiet = Time.unscaledTime + 6f; _ema = -1f; _slow = _fast = 0f; }

        // playing: in a level, not loading. lobby: with others in Fusion.
        public static void Tick(bool playing, bool lobby)
        {
            if (_dead) return;
            if (Plat.PC && !(lobby && LobbyMode.On)) { if (_at >= 0) Set(-1, "not in a lobby"); return; } // PC: only what the Fusion page is for
            try
            {
                bool film = LensDetail.Filming; float dt = Time.unscaledDeltaTime, now = Time.unscaledTime;
                if (Time.timeScale != 1f || dt <= 0f || dt > 0.4f) return; // paused, slow motion or a loading hitch: hands off
                float step = Time.fixedDeltaTime;
                int is_ = -1; for (int i = 0; i < Rates.Length; i++) if (Mathf.Abs(step * Rates[i] - 1f) < 0.004f) is_ = i;
                if (_at >= 0 && is_ != _at) { _at = -1; _slow = _fast = 0f; }                       // the game set its own again
                if (_at < 0) { float hz = 1f / step; if (hz < 60f || hz > 170f) return; if (is_ < 0 || _normal <= 0f || (is_ == 0 && Refresh.Hz() is > 30f and < 75f)) _normal = step; else if (_normal < step * 0.99f) _at = is_; }
                if (lobby && Boosted(now)) { if (_at >= 0) Set(-1, "Fusion Boost does it"); return; } // that mod has its own way of doing this
                if (Test > -2) { if (Test != _at) Set(Test, "test"); return; }
                if (!playing || now < _quiet) return;
                _ema = _ema < 0f ? dt : Mathf.Lerp(_ema, dt, 0.04f);
                float rate = _at < 0 ? 1f / _normal : Rates[_at]; int low = _at + 1, last = lobby ? 2 : (film && FilmToo) || _ema > (_at == 1 ? 1f / 52f : 1f / 44f) ? 1 : 0; // alone only when it is really far behind (a big map while recording)
                while (low <= last && Rates[low] >= rate * 0.97f) low++;
                _slow = low <= last && _ema * rate > (_at < 0 ? 1.2f : film && !lobby ? 1.1f : 1.35f) ? _slow + dt : 0f;
                if (_at == 1 && film && FilmToo) _fast = -1f; // stays until the video ends, so the feel doesn't change in the middle of it
                float up = _at <= 0 ? 1f / _normal : Rates[_at - 1];
                _fast = _at >= 0 && (_ema * up < 1.12f || _at > last) ? _fast + dt : 0f;
                if (_slow > 2.5f) Set(low, $"{1f / _ema:0} fps");
                else if (_fast > 6f) { int to = _at - 1; if (to >= 0 && Rates[to] * _normal > 0.97f) to = -1; Set(to, $"{1f / _ema:0} fps"); }
            }
            catch (Exception e) { _dead = true; Mod.Log.Warning("Physics pace: left alone (" + e.Message + ")"); }
        }

        private static bool Boosted(float now)
        {
            if (now > _boostAt) { _boostAt = now + 20f; _boost = false; foreach (var m in MelonLoader.MelonMod.RegisteredMelons) if (m.Info.Name == "Fusion Boost") _boost = true; }
            return _boost;
        }

        private static void Set(int to, string why)
        {
            float was = 1f / Time.fixedDeltaTime, step = to < 0 ? _normal : 1f / Rates[to];
            Time.fixedDeltaTime = step; _at = to; _slow = _fast = 0f;
            if (_said++ < 40) Mod.Log.Msg($"Physics: {was:0} -> {1f / step:0} rounds a second ({why})");
        }
    }
}
