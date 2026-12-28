using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Il2CppSLZ.Marrow;
using UnityEngine;

namespace QuestShade
{
    // Fly the camera with the sticks: left = move along where it looks, right = look around, left stick pressed = faster.
    // The camera in your hand stays with you and shows what the flying one sees. You stand still meanwhile: the game gets no sticks and no
    // jump button from your controllers (the same way LabFusion holds you still), QuestShade reads them on its own.
    internal static class FreeCam
    {
        public static bool On { get; private set; }
        public static Vector3 Pos { get; private set; }
        public static float Fov;
        private static float _yaw, _pitch; private static Vector3 _vel; private static Vector2 _turn;
        private static bool _patched, _failed; private static float _seenAt;
        private static readonly HashSet<IntPtr> _mine = new HashSet<IntPtr>(), _notMine = new HashSet<IntPtr>();

        public static Quaternion Rot => Quaternion.Euler(_pitch, _yaw, 0f);

        public static void Start(HarmonyLib.Harmony harmony, Vector3 pos, Quaternion rot, float fov)
        {
            if (!_patched && !_failed)
            {
                try { Patch(harmony); _patched = true; Mod.Log.Msg("Free cam: you stand still while it flies"); }
                catch (Exception e) { _failed = true; Mod.Log.Warning("Free cam: can't hold you still here, you walk along: " + e.Message); }
            }
            var f = rot * Vector3.forward;
            _yaw = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg; _pitch = Mathf.Clamp(-Mathf.Asin(Mathf.Clamp(f.y, -1f, 1f)) * Mathf.Rad2Deg, -88f, 88f);
            Pos = pos; Fov = fov; _vel = Vector3.zero; _turn = Vector2.zero; _seenAt = Time.unscaledTime; On = true;
        }
        public static void Stop() { On = false; _vel = Vector3.zero; _turn = Vector2.zero; }
        public static void OnLevel() { Stop(); _mine.Clear(); _notMine.Clear(); }

        public static void Tick(Vector2 move, Vector2 look, bool fast, float speed, float dt)
        {
            _seenAt = Time.unscaledTime;
            dt = Mathf.Min(dt, 0.05f);
            move = Soft(move); look = Soft(look);
            // Speeds up and slows down gently, so a move looks like a real camera and not like a button.
            _vel = Vector3.Lerp(_vel, Rot * new Vector3(move.x, 0f, move.y) * (speed * (fast ? 3f : 1f)), 1f - Mathf.Exp(-6f * dt));
            Pos += _vel * dt;
            float zoomed = Mathf.Clamp(Fov / 60f, 0.2f, 1.3f); // zoomed in: turn slower, or it can't be aimed
            _turn = Vector2.Lerp(_turn, new Vector2(look.x * 85f, look.y * 60f) * zoomed, 1f - Mathf.Exp(-8f * dt));
            _yaw = Mathf.DeltaAngle(0f, _yaw + _turn.x * dt); _pitch = Mathf.Clamp(_pitch - _turn.y * dt, -88f, 88f);
        }
        // Nothing for a stick that only rests a little off its middle, and fine control near it.
        internal static Vector2 Soft(Vector2 v)
        {
            float m = Mathf.Min(1f, v.magnitude);
            if (m < 0.15f) return Vector2.zero;
            float k = (m - 0.15f) / 0.85f;
            return v.normalized * (k * k);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Patch(HarmonyLib.Harmony harmony)
        {
            var m = typeof(OpenController).GetMethod("OnUpdate", HarmonyLib.AccessTools.all);
            if (m == null) throw new Exception("this game version has no OpenController.OnUpdate");
            harmony.Patch(m, postfix: new HarmonyLib.HarmonyMethod(typeof(FreeCam).GetMethod(nameof(After), HarmonyLib.AccessTools.all)));
        }

        private static void After(OpenController __instance)
        {
            // Not ticked for a second: something went wrong on our side. Never leave anybody standing there without controls.
            if (!On || __instance == null || Time.unscaledTime - _seenAt > 1f) return;
            try
            {
                var p = __instance.Pointer;
                if (!_mine.Contains(p))
                {
                    if (_notMine.Contains(p)) return;
                    var my = BoneLib.Player.RigManager; var rig = __instance.contRig;
                    if (my == null || rig == null || rig.manager == null) return;
                    if (rig.manager.Pointer != my.Pointer) { _notMine.Add(p); return; }
                    _mine.Add(p);
                }
                __instance._thumbstickAxis = Vector2.zero; __instance._touchPadAxis = Vector2.zero;
                __instance._thumbstick = __instance._thumbstickDown = __instance._thumbstickUp = false;
                __instance._aButton = __instance._aButtonDown = __instance._aButtonUp = false;
            }
            catch (Exception e) { Stop(); Mod.Log.Warning("Free cam stopped: " + e.Message); }
        }
    }
}
