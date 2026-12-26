using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace QuestShadeExtras
{
    // "Hide my body in the headset": your avatar, holsters and body slots stop drawing for your eyes only. The in-game
    // camera (photos, videos, streams), your shadow and other players still see all of it.
    internal static class SelfHide
    {
        private static readonly List<Renderer> _list = new List<Renderer>();
        private static float _next; private static bool _off, _on; private static int _last = -1;

        public static void OnLevel() { Set(false); _list.Clear(); _last = -1; _next = Time.unscaledTime + 2f; }

        public static void Tick(bool want)
        {
            if (!want) { if (_on) { Set(false); _list.Clear(); _on = false; } return; }
            _on = true;
            // Visible again as soon as a new frame starts, so the game keeps animating it. (Left hidden until the next camera drew, the
            // body froze and flickered on the in-game camera.)
            Set(false);
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 1f;
            try
            {
                _list.Clear();
                Collect();
                if (_list.Count != _last) { _last = _list.Count; Mod.Log.Msg($"Hide my body: {_last} parts hidden in the headset"); }
            }
            catch (Exception e) { Mod.Log.Warning("Hide my body: " + e.Message); _next = Time.unscaledTime + 10f; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Collect()
        {
            var rm = BoneLib.Player.RigManager;
            if (rm == null) return;
            // Only the avatar and the physics body: the game's menus live elsewhere in the rig and must stay visible.
            if (rm.avatar != null) Add(rm.avatar.transform);
            if (rm.physicsRig != null) Add(rm.physicsRig.transform);
        }

        private static void Add(Transform root)
        {
            foreach (var r in root.GetComponentsInChildren<Renderer>(false))
            {
                if (r == null || r.forceRenderingOff || r.gameObject.name.StartsWith("QuestShade", StringComparison.Ordinal)) continue;
                if (r.GetComponentInParent<Canvas>() != null) continue;
                _list.Add(r);
            }
        }

        // Called right before each camera draws.
        public static void BeginCamera(bool headset) { if (_on) Set(headset); }

        private static void Set(bool off)
        {
            if (off == _off) return;
            _off = off;
            foreach (var r in _list) { try { if (r != null) r.forceRenderingOff = off; } catch { } }
        }
    }
}
