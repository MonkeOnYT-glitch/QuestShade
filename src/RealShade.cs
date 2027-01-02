using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace QuestShade
{
    // PC: the real ReShade (by crosire, https://reshade.me, BSD 3-Clause). It isn't part of QuestShade: its maker asks for people to be sent to the website
    // for it, so that's what the menu does. When it's in the game, QuestShade signs up as one of its add-ons. Then its effects can be switched from the
    // menu in VR, and QuestShade's photos and videos get them too.
    // The numbers below are places in the function tables of ReShade's add-on interface (include/reshade_api.hpp), the same since ReShade 6.3.
    internal static unsafe class RealShade
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr LoadLibraryW(string file);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] private static extern IntPtr GetProcAddress(IntPtr module, string name);

        private const uint Api = 14; // ReShade 6.3
        private const int OnRuntimeGone = 10, OnPresent = 75, OnReloaded = 78;

        private static IntPtr _dll; private static float _next; private static int _tries; private static bool _refused;
        private static volatile bool _ready;
        private static readonly object Gate = new object();
        private static readonly List<IntPtr> _all = new List<IntPtr>(); // one for the window, one for the headset if ReShade does OpenXR
        public static bool Here => _dll != IntPtr.Zero;
        public static bool Refused => _refused;
        public static bool Ready => _ready;
        public static bool InHeadset { get; private set; }
        private static volatile bool _onWindow;
        // It puts its effects over the game's window by itself. A picture of ours that goes there would get them a second time (PcScreen.cs).
        public static bool Twice => _onWindow && Any;

        internal sealed class Effect { public string File, Name; public bool On; }
        public static List<Effect> Effects { get; private set; } = new List<Effect>();
        public static bool On { get; private set; }
        public static string Preset { get; private set; } = "";
        public static int Version { get; private set; } // goes up when the menu has something new to show

        private static void* Fn(IntPtr o, int n) => (*(void***)o)[n];

        private static Config _cfg; private static bool _camera;
        public static void Tick(Config cfg, bool camera)
        {
            if (!Plat.PC) return; _cfg = cfg; _camera = camera;
            if (_dll == IntPtr.Zero && _tries < 12 && Time.unscaledTime >= _next) { _next = Time.unscaledTime + 5f; _tries++; Look(); }
            Prime();
        }

        private static void Look()
        {
            try
            {
                foreach (System.Diagnostics.ProcessModule m in System.Diagnostics.Process.GetCurrentProcess().Modules)
                {
                    if (GetProcAddress(m.BaseAddress, "ReShadeVersion") == IntPtr.Zero) continue;
                    _dll = m.BaseAddress; string v = m.FileVersionInfo.ProductVersion;
                    var join = (delegate* unmanaged<IntPtr, uint, byte>)GetProcAddress(_dll, "ReShadeRegisterAddon"); var listen = (delegate* unmanaged<IntPtr, uint, void*, void>)GetProcAddress(_dll, "ReShadeRegisterEventForAddon");
                    if (join == null || listen == null) { _refused = true; Mod.Log.Msg($"ReShade {v} is in the game, but too old to talk to (6.3 or newer needed)"); return; }
                    string file = Path.Combine(Config.Root, "QuestShadeAddon.dll");
                    using (var s = typeof(RealShade).Assembly.GetManifestResourceStream("QuestShade.reshade_addon.dll")) { var b = new byte[s.Length]; s.Read(b, 0, b.Length); try { File.WriteAllBytes(file, b); } catch (IOException) { } }
                    var me = LoadLibraryW(file); if (me == IntPtr.Zero) throw new Exception("Windows error " + Marshal.GetLastWin32Error());
                    if (join(me, Api) == 0) { _refused = true; Mod.Log.Msg($"ReShade {v} is in the game, but doesn't let QuestShade in (6.3 or newer needed, see ReShade.log)"); return; }
                    listen(me, OnPresent, (delegate* unmanaged<IntPtr, void>)&Present); listen(me, OnRuntimeGone, (delegate* unmanaged<IntPtr, void>)&Gone); listen(me, OnReloaded, (delegate* unmanaged<IntPtr, void>)&Reloaded);
                    Mod.Log.Msg($"ReShade {v} is in the game ({m.ModuleName})"); return;
                }
            }
            catch (Exception e) { _refused = true; Mod.Log.Warning("ReShade: " + e.Message); }
        }

        // ---------- on the drawing thread, called by ReShade itself ----------

        private static readonly ConcurrentQueue<Action<IntPtr>> _jobs = new ConcurrentQueue<Action<IntPtr>>();
        private static volatile bool _stale = true; private static int _frame; private static readonly List<(IntPtr id, Effect e)> _found = new List<(IntPtr, Effect)>();

        [UnmanagedCallersOnly]
        private static void Present(IntPtr rt)
        {
            try
            {
                lock (Gate) if (!_all.Contains(rt)) { _all.Add(rt); _stale = true; if (((delegate* unmanaged<IntPtr, IntPtr>)Fn(rt, 4))(rt) == IntPtr.Zero) InHeadset = true; else _onWindow = true; }
                if (rt != Main()) return;
                while (_jobs.TryDequeue(out var j)) { lock (Gate) foreach (var r in _all) j(r); _stale = true; }
                if (_stale || ++_frame % 60 == 0) Read(rt); // (somebody may use ReShade's own window as well)
            }
            catch (Exception e) { Bad(e); }
        }
        [UnmanagedCallersOnly] private static void Gone(IntPtr rt) { lock (Gate) { _all.Remove(rt); _found.Clear(); _stale = true; if (_all.Count == 0) _ready = false; _onWindow = false; foreach (var r in _all) if (((delegate* unmanaged<IntPtr, IntPtr>)Fn(r, 4))(r) != IntPtr.Zero) _onWindow = true; } }
        [UnmanagedCallersOnly] private static void Reloaded(IntPtr rt) { lock (Gate) { _found.Clear(); _stale = true; } }

        // The window's. The headset's own only when there's nothing else.
        private static IntPtr Main()
        {
            lock (Gate) { foreach (var r in _all) if (((delegate* unmanaged<IntPtr, IntPtr>)Fn(r, 4))(r) != IntPtr.Zero) return r; return _all.Count > 0 ? _all[0] : IntPtr.Zero; }
        }

        [ThreadStatic] private static List<IntPtr> _ids;
        [UnmanagedCallersOnly] private static void One(IntPtr rt, IntPtr id, IntPtr data) => _ids.Add(id);
        private static List<IntPtr> Techniques(IntPtr rt)
        {
            (_ids ??= new List<IntPtr>()).Clear();
            ((delegate* unmanaged<IntPtr, byte*, void*, void*, void>)Fn(rt, 47))(rt, null, (delegate* unmanaged<IntPtr, IntPtr, IntPtr, void>)&One, null);
            return _ids;
        }
        private static string Name(IntPtr rt, int fn, IntPtr of)
        {
            var b = stackalloc byte[512]; nuint n = 512;
            if (of != IntPtr.Zero) ((delegate* unmanaged<IntPtr, IntPtr, byte*, nuint*, void>)Fn(rt, fn))(rt, of, b, &n); else ((delegate* unmanaged<IntPtr, byte*, nuint*, void>)Fn(rt, fn))(rt, b, &n);
            b[511] = 0; return Marshal.PtrToStringUTF8((IntPtr)b) ?? "";
        }
        private static void Read(IntPtr rt)
        {
            _stale = false; var all = new List<Effect>(); bool other = false;
            lock (Gate)
            {
                _found.Clear();
                foreach (var id in Techniques(rt))
                {
                    var e = new Effect { Name = Name(rt, 49, id), File = Name(rt, 70, id), On = ((delegate* unmanaged<IntPtr, IntPtr, byte>)Fn(rt, 55))(rt, id) != 0 };
                    _found.Add((id, e)); all.Add(e);
                }
            }
            bool on = ((delegate* unmanaged<IntPtr, byte>)Fn(rt, 60))(rt) != 0; string preset = Name(rt, 62, IntPtr.Zero);
            var was = Effects; other = was.Count != all.Count || on != On || preset != Preset || !_ready;
            for (int i = 0; i < all.Count && !other; i++) other = was[i].Name != all[i].Name || was[i].On != all[i].On;
            On = on; Preset = preset; _ready = true;
            if (other) { Effects = all; _primeUntil = -1f; Version++; }
        }
        private static int _bad;
        private static void Bad(Exception e) { if (_bad++ < 3) Mod.Log.Warning("ReShade: " + e.Message); }

        // ---------- from the menu ----------

        public static void Switch(bool on) => _jobs.Enqueue(r => ((delegate* unmanaged<IntPtr, byte, void>)Fn(r, 61))(r, (byte)(on ? 1 : 0)));
        public static void Switch(string file, string name, bool on) => _jobs.Enqueue(r =>
        {
            foreach (var id in Techniques(r).ToArray()) if (Name(r, 49, id) == name && Name(r, 70, id) == file) ((delegate* unmanaged<IntPtr, IntPtr, byte, void>)Fn(r, 56))(r, id, (byte)(on ? 1 : 0));
            Save(r); // ReShade reads the preset again after getting a new effect ready, so it has to be in there. Its own window does the same
        });
        public static void Use(string preset) => _jobs.Enqueue(r => { fixed (byte* p = Encoding.UTF8.GetBytes(preset + "\0")) ((delegate* unmanaged<IntPtr, byte*, void>)Fn(r, 63))(r, p); });
        private static void Save(IntPtr r) => ((delegate* unmanaged<IntPtr, void>)Fn(r, 71))(r);

        // Every ReShade preset next to the one that's in use, in the game's folder and in QuestShade's own.
        public static List<string> Presets()
        {
            var l = new List<string>(); var dirs = new List<string> { MelonLoader.Utils.MelonEnvironment.GameRootDirectory, Path.Combine(Config.Root, "ReShade") };
            try { if (Preset.Length > 0) dirs.Insert(0, Path.GetDirectoryName(Path.GetFullPath(Preset))); } catch { }
            foreach (var d in dirs)
                try { if (Directory.Exists(d)) foreach (var f in Directory.GetFiles(d, "*.ini")) if (!l.Contains(f, StringComparer.OrdinalIgnoreCase) && new FileInfo(f).Length < 2_000_000 && File.ReadAllText(f).Contains("Techniques=")) l.Add(f); } catch { }
            return l;
        }
        private static bool Contains(this List<string> l, string s, StringComparer c) { foreach (var x in l) if (c.Equals(x, s)) return true; return false; }

        // ---------- photos and videos ----------

        private static readonly ConcurrentQueue<IntPtr> _paint = new ConcurrentQueue<IntPtr>(); private static int _known; private static IntPtr _knownPtr;
        private static bool Any { get { if (!_ready || !On || _cfg?.ReShadeInVideos != true) return false; foreach (var e in Effects) if (e.On) return true; return false; } }

        // Puts the effects that are on over a finished picture. again: the same picture many times in a row (a video).
        public static void Paint(RenderTexture t, bool again)
        {
            if (!Plat.PC || t == null || !Any) return;
            int id = t.GetInstanceID(); var p = again && id == _known ? _knownPtr : t.GetNativeTexturePtr(); if (p == IntPtr.Zero) return;
            _known = again ? id : 0; _knownPtr = p; _paint.Enqueue(p);
            GL.IssuePluginEvent((IntPtr)(delegate* unmanaged<int, void>)&Draw, 0);
        }

        [StructLayout(LayoutKind.Sequential)] private struct View { public uint Type, Format, FirstLevel, Levels, FirstLayer, Layers; }
        [UnmanagedCallersOnly]
        private static void Draw(int _)
        {
            try
            {
                if (!_paint.TryDequeue(out var tex)) return;
                var rt = Main(); if (rt == IntPtr.Zero) return;
                var dev = ((delegate* unmanaged<IntPtr, IntPtr>)Fn(rt, 3))(rt); var queue = ((delegate* unmanaged<IntPtr, IntPtr>)Fn(rt, 8))(rt); var list = ((delegate* unmanaged<IntPtr, IntPtr>)Fn(queue, 7))(queue);
                var make = (delegate* unmanaged<IntPtr, IntPtr, uint, View*, IntPtr*, byte>)Fn(dev, 11); var drop = (delegate* unmanaged<IntPtr, IntPtr, void>)Fn(dev, 12);
                IntPtr plain = IntPtr.Zero, srgb = IntPtr.Zero; var v = new View { Type = 4, Format = 28, Levels = 1, Layers = 1 };
                if (make(dev, tex, 4, &v, &plain) == 0) { Bad(new Exception("can't draw on this picture")); return; }
                v.Format = 29; if (make(dev, tex, 4, &v, &srgb) == 0) srgb = IntPtr.Zero;
                try
                {
                    lock (Gate) foreach (var (id, e) in _found) if (e.On) ((delegate* unmanaged<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, void>)Fn(rt, 59))(rt, id, list, plain, srgb);
                }
                finally { drop(dev, plain); if (srgb != IntPtr.Zero) drop(dev, srgb); }
            }
            catch (Exception e) { Bad(e); }
        }

        // ReShade prepares every effect once for each size of picture, which takes some seconds. Done as soon as the camera is out, so the first photo has them already.
        private static float _primeUntil = -1f, _primeNext; private static RenderTexture _small, _big;
        private static void Prime()
        {
            bool open = _camera && Any;
            if (open && _primeUntil < 0f) _primeUntil = Time.unscaledTime + 25f;
            if (!open || Time.unscaledTime > _primeUntil) { if (_small != null) { UnityEngine.Object.Destroy(_small); UnityEngine.Object.Destroy(_big); _small = _big = null; } return; }
            if (Time.unscaledTime < _primeNext) return; _primeNext = Time.unscaledTime + 0.5f;
            var cfg = _cfg;
            if (_small != null && _small.width != (cfg.RecordWidth & ~15)) { UnityEngine.Object.Destroy(_small); _small = null; _primeUntil = Time.unscaledTime + 25f; } // another video size was picked
            _small ??= Picture(cfg.RecordWidth & ~15, cfg.RecordHeight & ~1); _big ??= Picture(cfg.PhotoWidth, cfg.PhotoHeight);
            Paint(_small, false); Paint(_big, false);
        }
        private static RenderTexture Picture(int w, int h) { var t = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "QuestShade_ReShade", hideFlags = HideFlags.HideAndDontSave }; t.Create(); return t; }

        // ---------- getting it ----------

        public static string GameFile { get { try { return System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName; } catch { return MelonLoader.Utils.MelonEnvironment.GameRootDirectory; } } }
        public static void Get() { GUIUtility.systemCopyBuffer = GameFile; Application.OpenURL("https://reshade.me/#download"); }
    }
}
