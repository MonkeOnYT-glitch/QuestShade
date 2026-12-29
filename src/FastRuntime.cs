using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Il2CppTMPro;
using MelonLoader.Utils;
using UnityEngine;

namespace QuestShade
{
    // LemonLoader's .NET runtime (libcoreclr.so) was compiled without optimization, so every call from any mod into the game costs far more
    // than it has to. This puts an optimized build of the same source in its place. A running runtime can't be swapped, so the file is
    // replaced and used from the next launch on.
    //   libcoreclr.so      our small starter (runtime/shim.c): opens one of the two below
    //   qsrt_fast.so       the optimized build
    //   qsrt_original.so   the player's own file, untouched
    //   qsrt_pending       written by the starter before a fast start, removed here once the game runs. Still there at the next launch =
    //                      that start went wrong, and the starter takes the original.
    // Only done when the player's file is exactly the one this was built from. Everything else stays as it is.
    internal static unsafe class FastRuntime
    {
        private const string Known = "df2db163f1423dbfa9889c6f34839a96f9c7bb80aa38b0f98bad852176ae3269";
        private const int MaxFails = 3, MaxInstalls = 3;
        private static string _dir;
        private static volatile bool _installed; private static bool _confirmed, _closing;
        private static float _healthy, _closeAt = -1f, _killAt = -1f;
        private static int _shown = -1;
        private static GameObject _go; private static TextMeshPro _text;

        public static int Which { get; private set; } // 1 fast, 2 original, 0 not ours
        public static bool Off => File.Exists(OffFile);
        private static string OffFile => Path.Combine(MelonEnvironment.UserDataDirectory, "QuestShade", "original-runtime.txt");
        private static string Notes => Path.Combine(MelonEnvironment.UserDataDirectory, "QuestShade", "runtime.txt");
        private static string At(string n) => Path.Combine(_dir, n);

        private static byte[] Packed(string name)
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("QuestShade.Runtime." + name);
            if (s == null) return null;
            using var g = new GZipStream(s, CompressionMode.Decompress); using var m = new MemoryStream(); g.CopyTo(m); return m.ToArray();
        }
        private static string Hash(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();
        private static void Put(string path, byte[] b)
        {
            using (var f = new FileStream(path + ".tmp", FileMode.Create, FileAccess.Write)) { f.Write(b, 0, b.Length); f.Flush(true); }
            if (Hash(File.ReadAllBytes(path + ".tmp")) != Hash(b)) { File.Delete(path + ".tmp"); throw new IOException("the copy is damaged"); }
            File.Move(path + ".tmp", path, true); // in one step: there is always a whole file
        }
        // "version fails installs"
        private static (int fails, int installs) Count()
        {
            try { var p = File.ReadAllText(Notes).Split(' '); if (p.Length == 3 && p[0] == Mod.BuildVersion) return (int.Parse(p[1]), int.Parse(p[2])); } catch { }
            return (0, 0);
        }
        private static void Count(int fails, int installs) { try { File.WriteAllText(Notes, $"{Mod.BuildVersion} {fails} {installs}"); } catch { } }

        public static void Start()
        {
            if (OperatingSystem.IsWindows()) return;
            try
            {
                string core = typeof(object).Assembly.Location;
                _dir = string.IsNullOrEmpty(core) ? null : Path.GetDirectoryName(core);
                if (_dir == null || !File.Exists(At("libcoreclr.so"))) { Mod.Log.Msg("Runtime: not where it was expected, left alone"); return; }
                if (NativeLibrary.TryLoad(At("libcoreclr.so"), out var lib) && NativeLibrary.TryGetExport(lib, "qsrt_which", out var fn)) Which = ((delegate* unmanaged<int>)fn)();
                Mod.Log.Msg("Runtime: " + (Which == 1 ? "fast" : Which == 2 ? "original (through the starter)" : "original"));
                Task.Run(Check);
            }
            catch (Exception e) { Mod.Log.Warning("Runtime: " + e.Message); }
        }

        private static void Check()
        {
            try
            {
                byte[] now = File.ReadAllBytes(At("libcoreclr.so")), shim = Packed("shim"), fast = null;
                bool ours = Which != 0;
                if (shim == null) return;
                if (Off) { if (ours) Restore(); return; }
                var (fails, installs) = Count();
                if (!ours && Hash(now) != Known) { Mod.Log.Msg("Runtime: a different version than the one QuestShade knows, left alone"); return; }
                if (ours && Which == 2 && File.Exists(At("qsrt_pending")))
                {
                    Count(++fails, installs);
                    Mod.Log.Warning($"Runtime: the last start with the fast one didn't get into the game ({fails} of {MaxFails})" + (fails >= MaxFails ? ". The original stays until the next QuestShade version" : ", trying it again next time"));
                    if (fails >= MaxFails) return;
                    File.Delete(At("qsrt_pending"));
                }
                if (fails >= MaxFails) return;
                fast = Packed("fast"); if (fast == null) return;
                bool same = ours && Hash(now) == Hash(shim) && File.Exists(At("qsrt_fast.so")) && Hash(File.ReadAllBytes(At("qsrt_fast.so"))) == Hash(fast);
                if (same) return;
                if (installs >= MaxInstalls) { Mod.Log.Warning("Runtime: the fast one doesn't stay in place, giving up"); return; }
                Count(fails, installs + 1);
                if (!ours) Put(At("qsrt_original.so"), now);
                else if (!File.Exists(At("qsrt_original.so"))) return;
                Put(At("qsrt_fast.so"), fast);
                if (!ours && File.Exists(At("qsrt_pending"))) File.Delete(At("qsrt_pending"));
                Put(At("libcoreclr.so"), shim); // last: from here on it's used
                Mod.Log.Msg("Runtime: the fast one is in place, used from the next launch on");
                _installed = true;
            }
            catch (Exception e) { Mod.Log.Warning("Runtime: couldn't put the fast one in place, nothing changes: " + e.Message); }
        }

        private static void Restore()
        {
            if (!File.Exists(At("qsrt_original.so"))) return;
            File.Move(At("qsrt_original.so"), At("libcoreclr.so"), true);
            Mod.Log.Msg("Runtime: the original is back, used from the next launch on");
        }

        public static string Switch(bool fast)
        {
            try
            {
                if (fast) { if (File.Exists(OffFile)) File.Delete(OffFile); }
                else File.WriteAllText(OffFile, "QuestShade leaves the game's original runtime in place while this file is here.");
                return "Takes effect after you've started the game twice";
            }
            catch (Exception e) { return "Couldn't change it: " + e.Message; }
        }

        // The game is running for real: tell the starter, or count down to the restart.
        public static void Tick(Camera head, bool loading, bool busy)
        {
            if (_dir == null || (_confirmed && !_installed)) return;
            if (head == null && Which == 1 && !_confirmed) head = Camera.main; // also when QuestShade itself is off
            float now = Time.unscaledTime;
            if (_killAt > 0f) { if (now > _killAt) System.Diagnostics.Process.GetCurrentProcess().Kill(); return; }
            if (head == null || loading) { if (_closeAt < 0f) _healthy = 0f; return; }
            _healthy += Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            if (!_confirmed && Which == 1 && _healthy > 5f)
            {
                _confirmed = true;
                try { if (File.Exists(At("qsrt_pending"))) File.Delete(At("qsrt_pending")); Count(0, 0); Mod.Log.Msg("Runtime: started fine with the fast one"); } catch (Exception e) { Mod.Log.Warning("Runtime: " + e.Message); }
            }
            if (!_installed || _closing || _healthy < 5f) return;
            if (busy) { _closeAt = -1f; _shown = -1; if (_go != null) _go.SetActive(false); return; } // never in the middle of a recording
            if (_closeAt < 0f) _closeAt = now + 10f;
            int left = Mathf.CeilToInt(_closeAt - now);
            if (left != _shown) { _shown = left; Say($"RESTARTING IN {Mathf.Max(left, 0)}\nTO UPDATE RUNTIME\n<size=55%>The game closes. Open it again and it runs faster"); }
            if (_go != null) { var t = head.transform; _go.transform.SetPositionAndRotation(t.position + t.forward * 1.1f + t.up * 0.24f, t.rotation); }
            if (left > 0) return;
            _closing = true; _killAt = now + 3f;
            Mod.Log.Msg("Runtime: closing the game so the fast one is used");
            HeadPass.Front(false); Application.Quit();
        }

        private static void Say(string s)
        {
            try
            {
                if (_go == null)
                {
                    _go = new GameObject("QuestShade_Runtime") { layer = 5, hideFlags = HideFlags.DontSave };
                    UnityEngine.Object.DontDestroyOnLoad(_go);
                    _text = _go.AddComponent<TextMeshPro>();
                    _text.alignment = TextAlignmentOptions.Center; _text.fontSize = 1f; _text.enableWordWrapping = false; _text.color = Color.white;
                    _text.outlineWidth = 0.2f; _text.outlineColor = new Color32(0, 0, 0, 255); _text.rectTransform.sizeDelta = new Vector2(2f, 0.6f);
                }
                _go.SetActive(true); _text.text = s;
            }
            catch (Exception e) { Mod.Log.Warning("Runtime: can't show the countdown: " + e.Message); }
        }
    }
}
