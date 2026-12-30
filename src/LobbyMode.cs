using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace QuestShade
{
    // "Fusion Optimizations" (on in lobbies) and "Optional Performance Settings" (off, everywhere else): simpler models sooner, and a slightly smaller
    // picture sooner when the headset can't keep up.
    internal static class LobbyMode
    {
        public static bool On { get; private set; }
        public static int Test = -1; // tests: 0 = never, 1 = always

        public static void Tick(bool wanted)
        {
            bool on = Test >= 0 ? Test == 1 : wanted;
            if (on == On) return; On = on;
            FarModels.Near = on ? 0.8f : 1.8f; FarModels.Far = on ? 1.8f : 4f; FarModels.Gear = on ? 4f : 6f;
            Mod.Log.Msg(on ? "Performance settings: on (lighter models sooner)" : "Performance settings: off again");
        }
    }

    // How many dots the headset's picture has. Always all of them, unless the graphics chip really can't keep up: then a few percent less, which is hard
    // to see in the headset, and never less than Floor. Nothing gets blown up again afterwards by an effect; the headset simply shows the picture it gets.
    internal static class EyeSize
    {
        private static UniversalRenderPipelineAsset _rp; private static float _own, _set = -1f, _now = 1f, _slow, _fast, _quiet, _wait = 10f, _ema = -1f, _gpu; private static bool _dead; private static int _said;
        private const float LobbySize = 0.88f, Floor = 0.9f; public static float Test = -1f; public static bool Always; public static float Now => _now;

        public static void OnLevel() { _quiet = Time.unscaledTime + 10f; _slow = _fast = 0f; _ema = -1f; }

        public static void Tick(bool playing, bool auto)
        {
            if (_dead) return;
            try
            {
                float dt = Time.unscaledDeltaTime, now = Time.unscaledTime, want = _now;
                if (dt <= 0f || dt > 0.4f) return;
                var cur = GraphicsSettings.currentRenderPipeline; if (cur == null) return; // the game swaps its set of picture settings between levels
                if (_rp == null || cur.Pointer != _rp.Pointer)
                {
                    try { if (_rp != null && _set > 0f) _rp.renderScale = _own; } catch { }
                    _rp = cur.TryCast<UniversalRenderPipelineAsset>(); if (_rp == null) return; _own = _rp.renderScale; _set = -1f; _now = want = 1f;
                }
                if (_set > 0f && Mathf.Abs(_rp.renderScale - _set) > 0.002f) { _own = _rp.renderScale; _set = -1f; _now = 1f; } // the game or another mod picked its own
                _ema = _ema < 0f ? dt : Mathf.Lerp(_ema, dt, 0.04f); if (Timing.Graphics > 0f) _gpu = Mathf.Lerp(_gpu, Timing.Graphics, 0.04f);
                if (Test > 0f) want = Test;
                else if (!Always) want = 1f; // since 2.7.1 the picture always keeps its size: changing it while playing could be seen
                else
                {
                    float low = LobbyMode.On ? LobbySize : Floor; if (_now < low - 0.01f) want = low; // switched off just now
                    if (!playing || now < _quiet) return;
                    float hz = Refresh.Hz(); if (hz < 30f) return; float full = 1000f / hz;
                    bool slow = _ema * hz > 1.07f && _gpu > full * 0.97f, fast = _now < 1f && _gpu > 0f && _gpu * (1f / (_now * _now)) < full * 0.86f;
                    _slow = slow && _now > low + 0.01f ? _slow + dt : 0f; _fast = fast ? _fast + dt : 0f;
                    if (_slow > (LobbyMode.On ? 1.5f : 3f)) want = low;
                    else if (_fast > _wait) { want = 1f; _wait = Mathf.Min(_wait * 2f, 120f); }
                }
                if (Mathf.Abs(want - _now) < 0.005f) return;
                _now = want; _slow = _fast = 0f; _quiet = now + 4f; _ema = -1f; _rp.renderScale = _set = _own * want; if (want >= 1f) _set = -1f;
                if (_said++ < 30) Mod.Log.Msg($"Headset picture: {want * 100f:0}% of its size (graphics {_gpu:0.0} ms)");
            }
            catch (Exception e) { _dead = true; Mod.Log.Warning("Headset picture size: left alone (" + e.Message + ")"); }
        }

        // Quitting or handing the game back: never leave a changed setting behind.
        public static void Back() { try { if (_rp != null && _set > 0f) _rp.renderScale = _own; } catch { } _set = -1f; _now = 1f; }
    }
}
