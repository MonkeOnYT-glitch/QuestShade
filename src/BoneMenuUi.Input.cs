using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using BoneLib.BoneMenu;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace QuestShade
{
    // PC: which microphone goes into videos. A Quest only has its own.
    internal static class MicPick
    {
        private static string Safe(string s) => (s ?? "").Replace(';', ',').Trim(); // ; starts a comment in the settings file
        public static bool Same(string device, string saved) => string.Equals(Safe(device), Safe(saved), StringComparison.OrdinalIgnoreCase);
        public static string Save(string device) => Safe(device);

        public static List<string> All()
        {
            var l = new List<string>();
            try { var d = Microphone.devices; if (d != null) foreach (var x in d) if (!string.IsNullOrEmpty(x) && !l.Contains(x)) l.Add(x); }
            catch (Exception e) { Mod.Log.Warning("Microphones: " + e.Message); }
            return l;
        }

        // null = the one Windows uses. Also when the picked one isn't plugged in right now.
        public static string Device(Config cfg, out bool gone)
        {
            gone = false;
            if (!Plat.PC || string.IsNullOrEmpty(cfg.MicDevice)) return null;
            var d = All().FirstOrDefault(x => Same(x, cfg.MicDevice)); gone = d == null; return d;
        }

        // Timeline takes have a mic setting of their own (its built-in version or the player's own mod): picking one here sets both.
        public static void Timeline(string device)
        {
            try
            {
                foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (a.GetName().Name != "Timeline") continue;
                    var t = a.GetTypes().FirstOrDefault(x => x.Name == "GlobalSettings"); const BindingFlags F = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                    var f = t?.GetField("targetMic", F); if (f == null || f.FieldType != typeof(string)) return;
                    f.SetValue(null, device); t.GetMethod("Save", F, null, Type.EmptyTypes, null)?.Invoke(null, null); return;
                }
            }
            catch (Exception e) { Mod.Log.Warning("Timeline's microphone: " + (e.InnerException ?? e).Message); }
        }
    }

    // Says out loud what the picked microphone hears, for a few seconds.
    internal static class MicTest
    {
        public static bool On; public static float Peak, Now; public static string Error;
        private static AudioClip _clip; private static string _dev; private static bool _own; private static int _last; private static float _until; private static Il2CppStructArray<float> _all; private static float[] _buf;

        public static void Start(Config cfg)
        {
            Stop(); Peak = Now = 0f; Error = null;
            try
            {
                _dev = MicPick.Device(cfg, out bool gone);
                if (gone) { Error = "That microphone isn't plugged in"; return; }
                if (MicPick.All().Count == 0) { Error = "Windows has no microphone"; return; }
                if (Microphone.IsRecording(_dev)) { _clip = AudioCapture.FindLiveMicClip(); _own = false; if (_clip == null) { Error = "Another mod is using it right now"; return; } }
                else
                {
                    Microphone.GetDeviceCaps(_dev, out int min, out int max);
                    _clip = Microphone.Start(_dev, true, 1, min == 0 && max == 0 ? 48000 : Mathf.Clamp(48000, min, max)); _own = _clip != null;
                    if (_clip == null) { Error = "Windows doesn't let BONELAB use it"; return; }
                }
                int n = _clip.samples * Math.Max(1, _clip.channels); _all = new Il2CppStructArray<float>((long)n); _buf = new float[n];
                _last = _own ? 0 : Math.Max(0, Microphone.GetPosition(_dev)); _until = Time.unscaledTime + 8f; On = true;
            }
            catch (Exception e) { Error = "It didn't start"; Mod.Log.Warning("Microphone test: " + e.Message); Stop(); }
        }

        // How loud it is in the video: the same boost and volume.
        public static void Tick(Config cfg)
        {
            if (!On) return;
            try
            {
                if (_clip == null || Time.unscaledTime > _until || !Microphone.IsRecording(_dev)) { Stop(); return; }
                int pos = Microphone.GetPosition(_dev), len = _clip.samples, ch = Math.Max(1, _clip.channels); int n = pos - _last; if (n < 0) n += len; if (n <= 0 || pos >= len) return;
                if (!_clip.GetData(_all, 0)) return;
                Marshal.Copy(IntPtr.Add(_all.Pointer, IntPtr.Size * 4), _buf, 0, _buf.Length);
                float top = 0f; for (int k = 0; k < n; k++) { float a = Math.Abs(_buf[(_last + k) % len * ch]); if (a > top) top = a; }
                _last = pos; top *= AudioCapture.Boost * cfg.MicVolume; Now = top; if (top > Peak) Peak = top;
            }
            catch (Exception e) { Error = "It stopped"; Mod.Log.Warning("Microphone test: " + e.Message); Stop(); }
        }

        public static void Stop()
        {
            if (_own) try { Microphone.End(_dev); } catch { }
            _own = false; _clip = null; _all = null; _buf = null; On = false;
        }
    }

    // PC: BoneMenu > QuestShade > Camera > Input devices.
    internal static class InputMenu
    {
        private static readonly Color Soft = new Color(0.75f, 0.8f, 0.86f);
        private static Page _page, _mics; private static Mod _mod; private static Config _cfg; private static FunctionElement _test; private static float _at; private static bool _was;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Build(Page cam, Mod mod, Config cfg)
        {
            _mod = mod; _cfg = cfg; _page = cam.CreatePage("Input devices", Color.white, 0, true);
            _mics = _page.CreatePage("Pick a microphone", Color.white, 0, false);
            Draw(); Menu.OnPageOpened += p => { if (p == _page) Draw(); else if (p == _mics) Mics(); }; // plugged in or out since last time
        }
        private static FunctionElement Text(Page p, string s) { var e = p.CreateFunction(s, Soft, () => { }); e.SetProperty(ElementProperties.NoBorder); return e; }
        private static string Short(string s) => s.Length > 44 ? s.Substring(0, 43) + "..." : s;

        private static void Draw()
        {
            var p = _page; p.RemoveAll(); var dev = MicPick.Device(_cfg, out bool gone);
            Text(p, gone ? Short(_cfg.MicDevice) + " isn't plugged in, using Windows' default" : "Using: " + (dev == null ? "Windows default" : Short(dev)));
            p.CreatePageLink(_mics);
            p.CreateBool("Microphone in videos", Color.white, _cfg.RecordMic, v => _mod.SetMic(v));
            p.CreateInt("Microphone volume %", Color.white, Mathf.RoundToInt(_cfg.MicVolume * 100f), 10, 0, 400, v => { _cfg.MicVolume = v / 100f; _cfg.SaveMenuSettings(); });
            _test = p.CreateFunction("Test the microphone", Color.green, Test);
            p.CreateBool("Keyboard keys (F6 to F11, R)", Color.white, _cfg.Keyboard, v => { _cfg.Keyboard = v; _cfg.SaveMenuSettings(); });
        }

        private static void Mics()
        {
            _mics.RemoveAll(); var dev = MicPick.Device(_cfg, out _); var all = MicPick.All();
            Row("Windows default", null, dev == null); foreach (var x in all) Row(x, x, x == dev);
            if (all.Count == 0) Text(_mics, "Windows has no microphone right now");
        }
        private static void Row(string name, string dev, bool now) => _mics.CreateFunction((now ? "> " : "") + Short(name), now ? Color.green : Color.white, () => Pick(dev));

        internal static void Pick(string dev)
        {
            MicTest.Stop(); _cfg.MicDevice = MicPick.Save(dev); _cfg.SaveMenuSettings(); MicPick.Timeline(dev); Mics(); Draw();
            Mod.Log.Msg("Microphone: " + (dev ?? "Windows default"));
            BoneMenuUi.Notify((dev == null ? "Using Windows' default microphone" : "Using " + Short(dev)) + (_mod.Recording ? ", from your next video on" : ""), 3f);
        }

        internal static void Test()
        {
            if (MicTest.On) { MicTest.Stop(); return; }
            if (_mod.Recording) { BoneMenuUi.Notify("Stop recording first", 2f); return; }
            MicTest.Start(_cfg); if (MicTest.Error != null) _test.ElementName = MicTest.Error; _at = 0f;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Tick()
        {
            if (!MicTest.On && !_was) return;
            if (MicTest.On && _mod.Recording) MicTest.Stop();
            if (MicTest.On && Time.unscaledTime < _at) return; _at = Time.unscaledTime + 0.12f;
            MicTest.Tick(_cfg);
            if (MicTest.On) { _was = true; int n = Mathf.Clamp(Mathf.RoundToInt(Mathf.Sqrt(MicTest.Now) * 12f), 0, 12); _test.ElementName = "Say something:  " + new string('|', n) + new string('.', 12 - n); return; }
            _was = false; _test.ElementName = MicTest.Error ?? (MicTest.Peak < 0.002f ? "Heard nothing. Pick another one?" : MicTest.Peak < 0.06f ? "Too quiet, turn the volume up. Test again" : "It hears you. Test again");
        }
    }
}
