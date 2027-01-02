using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MelonLoader;
using UnityEngine;

namespace QuestShade
{
    // PC: while the camera is out, the game's window shows what the camera sees instead of what you see in your headset. So people in the room, a screen
    // share or OBS get the camera's picture, also when nothing is being recorded. PhotoCamera.PcScreen.cs draws it, this puts it into the window.
    internal static class PcScreen
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string kind, string title);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
        [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr window);
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Box box);
        [StructLayout(LayoutKind.Sequential)] private struct Box { public int Left, Top, Right, Bottom; }

        public static RenderTexture Pic { get; private set; }
        private static bool _side, _hooked, _bad, _away; private static float _look; private static IntPtr _window; private static int _w, _h;

        // Not for somebody who plays without a headset (they need the window to see anything), not over the Timeline's own screen (F4), and not while the
        // window is minimized: nobody would see it, and drawing it isn't free.
        public static bool Wanted(Config cfg)
        {
            if (!Plat.PC || !cfg.CameraOnPcScreen || _bad || !ShaderPack.HeadsetActive) return false;
            if (Time.unscaledTime >= _look) { _look = Time.unscaledTime + 1f; Look(); }
            return !_away && !TimelineLink.OnMonitor;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Look()
        {
            try
            {
                if (_window == IntPtr.Zero || !IsWindow(_window))
                {
                    _window = IntPtr.Zero; int me = Environment.ProcessId;
                    for (var w = FindWindowExW(IntPtr.Zero, IntPtr.Zero, "UnityWndClass", null); w != IntPtr.Zero; w = FindWindowExW(IntPtr.Zero, w, "UnityWndClass", null))
                        if (GetWindowThreadProcessId(w, out int owner) != 0 && owner == me) { _window = w; break; }
                }
                _away = _window != IntPtr.Zero && IsIconic(_window);
                if (!_away && _window != IntPtr.Zero && GetClientRect(_window, out var b) && b.Right > 15 && b.Bottom > 15) { _w = b.Right; _h = b.Bottom; return; }
            }
            catch (Exception e) { _look = float.MaxValue; _away = false; Mod.Log.Warning("PC screen: couldn't look at the window: " + e.Message); }
            if (!_away || _w == 0) { _w = Mathf.Max(16, Screen.width); _h = Mathf.Max(16, Screen.height); }
        }

        // As big as the window has room for, in the shape of a video. 1080p at most, or the size of your videos if that's more.
        public static void Fit(Config cfg, bool sideways, out int w, out int h)
        {
            float shape = cfg.PreviewWidth / (float)Mathf.Max(1, cfg.PreviewHeight);
            float low = sideways ? Mathf.Min(_w, _h / shape) : Mathf.Min(_h, _w / shape);
            h = Mathf.Clamp(Mathf.RoundToInt(low), 360, Mathf.Max(1080, cfg.RecordHeight)) & ~1; w = Mathf.RoundToInt(h * shape) & ~1;
        }

        // Your headset comes first: when the game can't keep up, the window gets new pictures less often.
        private static bool _half; private static float _for, _wait = 12f, _backAt = -999f;
        public static float Rate(float dt)
        {
            float behind = Perf.Behind; _for = (_half ? behind < 1.05f : behind > 1.15f) ? _for + dt : 0f;
            if (_for > (_half ? _wait : 2f))
            {
                _half = !_half; _for = 0f; float now = Time.unscaledTime;
                if (!_half) _backAt = now; else if (now - _backAt < 45f) _wait = Mathf.Min(_wait * 2f, 300f); // that didn't last: wait longer before the next try
                Mod.Log.Msg($"PC screen: {(_half ? "30" : "60")} pictures a second (game {behind:0.00}x behind)");
            }
            return Perf.Level >= 2 ? 15f : Perf.Level == 1 ? 24f : _half ? 30f : 60f;
        }

        // sideways: a vertical video, which the camera films lying on its side.
        public static void Show(RenderTexture pic, bool sideways)
        {
            if (pic is not null && !_hooked) { _hooked = true; Hook(); }
            if (Pic is null && pic is not null) Mod.Log.Msg($"PC screen: shows the camera, {pic.width}x{pic.height}{(sideways ? " upright" : "")} (window {_w}x{_h}, the game says {Screen.width}x{Screen.height})");
            Pic = pic; _side = sideways;
        }
        public static void Swap(RenderTexture was, RenderTexture now) { if (Pic is not null && Pic == was) Pic = now; }

        // Before everybody else, so what other mods put into the window stays on top.
        [MethodImpl(MethodImplOptions.NoInlining)] private static void Hook() => MelonEvents.OnGUI.Subscribe(Draw, -5000);

        private static void Draw()
        {
            if (Pic is null) return;
            try
            {
                if (Event.current.type != EventType.Repaint) return;
                if (Pic == null) { Pic = null; return; }
                float sw = Screen.width, sh = Screen.height, window = _h > 0 ? _w / (float)_h : sw / sh, shape = Pic.width / (float)Pic.height; if (_side) shape = 1f / shape;
                float w = sw * Mathf.Min(1f, shape / window), h = sh * Mathf.Min(1f, window / shape);
                GUI.color = Color.white;
                if (w < sw - 1f || h < sh - 1f) GUI.DrawTexture(new Rect(0f, 0f, sw, sh), Texture2D.blackTexture, ScaleMode.StretchToFill, false); else { w = sw; h = sh; }
                if (!_side) { GUI.DrawTexture(new Rect((sw - w) * 0.5f, (sh - h) * 0.5f, w, h), Pic, ScaleMode.StretchToFill, false); return; }
                var was = GUI.matrix; GUIUtility.RotateAroundPivot(-90f, new Vector2(sw * 0.5f, sh * 0.5f));
                GUI.DrawTexture(new Rect((sw - h) * 0.5f, (sh - w) * 0.5f, h, w), Pic, ScaleMode.StretchToFill, false); GUI.matrix = was;
            }
            catch (Exception e) { _bad = true; Pic = null; Mod.Log.Warning("PC screen: shows the headset again (" + e.Message + ")"); }
        }
    }
}
