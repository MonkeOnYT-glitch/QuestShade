using System;
using UnityEngine;

namespace QuestShade
{
    // Things BONELAB does more often than anybody could notice.
    internal static class GameLoad
    {
        private static float _at = -1f; private static int _was; private static bool _dead, _said;

        public static void OnLevel() { if (_was > 0) try { QualitySettings.streamingMipmapsRenderersPerFrame = _was; } catch { } _was = 0; _at = Time.unscaledTime + 8f; }

        // How sharp does the texture of every object have to be? The game looks at 512 objects for that, in every single picture (0.6 ms in a big map).
        // While a level starts it may. After that 128 are plenty: it still gets around to every object of a big map several times a second.
        public static void Tick(Camera head)
        {
            if (_dead || _at < 0f || Time.unscaledTime < _at) return; _at = -1f;
            try { if (head != null) head.eventMask = 0; } catch { } // no mouse in VR, but the game looks for what it points at in every picture
            try
            {
                if (!QualitySettings.streamingMipmapsActive) return;
                int n = QualitySettings.streamingMipmapsRenderersPerFrame; if (n <= 128) return;
                QualitySettings.streamingMipmapsRenderersPerFrame = 128; _was = n;
                if (!_said) { _said = true; Mod.Log.Msg($"Textures: 128 objects a picture get checked instead of {n}"); }
            }
            catch (Exception e) { _dead = true; Mod.Log.Warning("Textures: left alone (" + e.Message + ")"); }
        }
    }

    // BONELAB works out soft 3D fog around you for every single picture, also in maps without any fog areas, and builds it up over many pictures so it never flickers.
    // Every second picture is enough for something that soft: it is stored in the world, not on the screen, so it stays where it belongs in between.
    // A quick turn or a jump gets it at once.
    internal static class FogPace
    {
        private static Il2Cpp.VolumetricRendering _fog; private static float _look; private static bool _held, _skip, _dead, _said; private static Vector3 _p, _f; private static Transform _t;
        // Off since 2.7.1: the fog only covers what was in view when it was worked out, so on a turn the edges had none in every second picture and flickered.
        public static bool Off = true;

        // Before the picture
        public static void Late()
        {
            if (_dead || Off) return;
            try
            {
                float now = Time.unscaledTime;
                if (now >= _look)
                {
                    _look = now + 1f; _fog = null; _t = null; var all = Il2Cpp.VolumetricRegisters.volumetricRenderers;
                    if (all != null && all.Count == 1) { var v = all[0]; if (v != null && v.isActiveAndEnabled && v.activeCam != null) { _fog = v; _t = v.activeCam.transform; } }
                }
                if (_fog == null || _t == null) return;
                Vector3 p = _t.position, f = _t.forward;
                if (_skip && (p - _p).sqrMagnitude < 0.04f && Vector3.Dot(f, _f) > 0.9976f && _fog.hasInitialized)
                {
                    _skip = false; _fog.hasInitialized = false; _held = true; // it leaves this picture out
                    if (!_said) { _said = true; Mod.Log.Msg("Fog: worked out for every second picture"); }
                }
                else { _skip = true; _p = p; _f = f; }
            }
            catch (Exception e) { _dead = true; Back(); Mod.Log.Warning("Fog: left alone (" + e.Message + ")"); }
        }

        // After it
        public static void Back()
        {
            if (!_held) return; _held = false;
            try { if (_fog != null && _fog.isActiveAndEnabled) _fog.hasInitialized = true; } catch { _dead = true; }
        }
    }
}
