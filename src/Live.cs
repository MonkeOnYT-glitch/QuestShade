using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace QuestShade
{
    // PC only, experimental: DLSS 5 on what you see in the headset, while you play. Full size would be far too much for any card, so DLSS 5 gets a small
    // copy of both eyes, and only what it changed (brighter, darker, another colour) is put over the full picture (QSLive.shader). It runs in a program of
    // its own (windows/live), which shares pictures with the game on the card itself. The game never waits for it: whatever is finished is used, moved to
    // where your head is by now. If that program goes down, this switches itself off and the game plays on.
    internal static unsafe class Live
    {
        public enum Size { Low, Medium, High }
        private static readonly int[] Wide = { 640, 832, 1088 }; // one eye

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr LoadLibraryW(string file);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] private static extern IntPtr GetProcAddress(IntPtr module, string name);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateFileMappingW(IntPtr file, IntPtr a, uint protect, uint high, uint low, string name);
        [DllImport("kernel32.dll")] private static extern IntPtr MapViewOfFile(IntPtr m, uint access, uint high, uint low, UIntPtr size);
        [DllImport("kernel32.dll")] private static extern bool UnmapViewOfFile(IntPtr p);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);

        // The same as Board in windows/live/helper.inc
        [StructLayout(LayoutKind.Sequential)] private struct Board { public int State, Width, Height, Quit; public float Intensity, Tone, Structure, Skin; public uint Style, Mask; public int Reset0, Reset1, Reset2, Count; }

        private const int Sets = 3;
        public static bool On { get; private set; }
        public static Size Detail = Size.Low;
        public static string Status { get; private set; } = "";
        private static Config _cfg; private static IntPtr _dll, _map, _program, _group; private static Board* _board;
        private static delegate* unmanaged<IntPtr*, uint, uint, char*, int> _start; private static delegate* unmanaged<void> _stop; private static delegate* unmanaged<int> _done; private static IntPtr _send, _fetch;
        private static Material _mat; private static CommandBuffer _cb; private static RenderTexture[] _in; private static RenderTexture _mv, _out;
        private static int _w, _h, _n, _shown, _names; private static bool _ready, _want; private static float _keep, _since, _rateAt, _quiet; private static int _rateN, _lastDone;
        private static readonly Matrix4x4[] _vpL = new Matrix4x4[Sets], _vpR = new Matrix4x4[Sets]; private static Matrix4x4 _nowL, _nowR;

        private static readonly int EyeId = Shader.PropertyToID("_QS_LiveEye"), DepthId = Shader.PropertyToID("_CameraDepthTexture"), NowId = Shader.PropertyToID("_QS_LiveNow"), InId = Shader.PropertyToID("_QS_LiveIn"), OutId = Shader.PropertyToID("_QS_LiveOut"),
            InvL = Shader.PropertyToID("_QS_LiveInvL"), InvR = Shader.PropertyToID("_QS_LiveInvR"), PrevL = Shader.PropertyToID("_QS_LivePrevL"), PrevR = Shader.PropertyToID("_QS_LivePrevR"), ThenL = Shader.PropertyToID("_QS_LiveThenL"), ThenR = Shader.PropertyToID("_QS_LiveThenR"),
            SizeId = Shader.PropertyToID("_QS_LiveSize"), HowId = Shader.PropertyToID("_QS_LiveHow");

        // From the menu. Returns what to tell the player if it can't be switched on.
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static string Switch(Config cfg, bool on)
        {
            _cfg = cfg;
            if (!on) { Stop("Off"); return null; }
            if (!Plat.PC) return "Only on PC";
            if (!DlssLocal.Ready) return "Set up DLSS 5 first";
            if (ShaderPack.Live == null) return "Doesn't work on this graphics card";
            if (!ShaderPack.HeadsetActive) return "Put your headset on first";
            if (UnityEngine.XR.XRSettings.stereoRenderingMode == UnityEngine.XR.XRSettings.StereoRenderingMode.MultiPass) return "Your headset draws the eyes one by one, that doesn't work with this";
            try { Close(); Begin(); On = true; return null; }
            catch (Exception e) { Mod.Log.Warning("Live DLSS 5: " + e); Stop("Didn't start: " + e.Message); return "Live DLSS 5 didn't start"; }
        }

        private static void Begin()
        {
            if (_dll == IntPtr.Zero)
            {
                string file = Path.Combine(Config.Root, "QuestShadeLive.dll"); DlssLocal.Put("QuestShade.live_game.dll", file);
                var d = LoadLibraryW(file); if (d == IntPtr.Zero) throw new Exception("Windows error " + Marshal.GetLastWin32Error());
                _start = (delegate* unmanaged<IntPtr*, uint, uint, char*, int>)GetProcAddress(d, "QsStart"); _stop = (delegate* unmanaged<void>)GetProcAddress(d, "QsStop"); _done = (delegate* unmanaged<int>)GetProcAddress(d, "QsDone");
                _send = ((delegate* unmanaged<IntPtr>)GetProcAddress(d, "QsSend"))(); _fetch = ((delegate* unmanaged<IntPtr>)GetProcAddress(d, "QsFetch"))(); _dll = d;
            }
            int ew = UnityEngine.XR.XRSettings.eyeTextureWidth, eh = UnityEngine.XR.XRSettings.eyeTextureHeight; _w = Wide[(int)Detail]; _h = Mathf.Clamp(Mathf.RoundToInt(_w * eh / (float)ew / 16f) * 16, 256, 2048);
            if (_mat == null) { _mat = new Material(ShaderPack.Live) { name = "QuestShade_Live", hideFlags = HideFlags.HideAndDontSave }; ShaderPack.SetStereo(_mat, true); }
            _cb ??= new CommandBuffer { name = "QuestShade live DLSS 5" };
            var all = stackalloc IntPtr[5]; _in = new RenderTexture[Sets];
            for (int i = 0; i < Sets; i++) { _in[i] = Picture(RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB, "In" + i); all[i] = _in[i].GetNativeTexturePtr(); }
            _mv = Picture(RenderTextureFormat.RGHalf, RenderTextureReadWrite.Linear, "Moved"); all[3] = _mv.GetNativeTexturePtr(); _out = Picture(RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB, "Out"); all[4] = _out.GetNativeTexturePtr();
            string name = $"Local\\QSLive-{Environment.ProcessId}-{++_names}-{Guid.NewGuid():N}"; int r; fixed (char* p = name) r = _start(all, (uint)(_w * 2), (uint)_h, p);
            if (r != 0) throw new Exception($"the pictures can't be shared (0x{r:X8})");
            _map = CreateFileMappingW((IntPtr)(-1), IntPtr.Zero, 4, 0, (uint)sizeof(Board), name + "-board"); _board = (Board*)MapViewOfFile(_map, 0xF001F, 0, 0, (UIntPtr)(uint)sizeof(Board)); if (_board == null) throw new Exception("no shared memory");
            *_board = new Board { Width = _w * 2, Height = _h }; Look();
            _n = _shown = _lastDone = _rateN = 0; _ready = false; _since = _rateAt = _quiet = Time.unscaledTime; Status = "Starting";
            string bad = DlssLocal.StartLive(name, out _program, out _group); if (bad != null) throw new Exception(bad);
            Mod.Log.Msg($"Live DLSS 5: starting, {_w}x{_h} per eye (the headset has {ew}x{eh})");
        }
        private static RenderTexture Picture(RenderTextureFormat f, RenderTextureReadWrite c, string name)
        {
            var t = new RenderTexture(_w * 2, _h, 0, f, c) { name = "QuestShade_Live" + name, hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, useMipMap = false };
            if (!t.Create()) throw new Exception("no room for pictures"); return t;
        }

        // The look from the DLSS 5 page. Realistic means everything at full with the natural style, like on videos.
        private static void Look()
        {
            var c = _cfg; float more = Mathf.Max(1f, c.DlssStrength); bool real = c.DlssLook == Dlss5.Look.Realistic; var n = Dlss5.Looks[(int)Dlss5.Look.Realistic];
            _board->Style = c.DlssLook is Dlss5.Look.Strong or Dlss5.Look.Extreme ? 2u : c.DlssLook is Dlss5.Look.Realistic or Dlss5.Look.Natural ? 1u : 0u; _board->Mask = _board->Style == 2 ? 1u : 0u;
            _keep = real ? Mathf.Clamp01((c.DlssColours - 0.7f) / 0.3f) : c.DlssLook != Dlss5.Look.Normal ? c.DlssColours : c.DlssColours <= 0.7f ? c.DlssColours * 0.5f / 0.7f : 0.5f + (c.DlssColours - 0.7f) * 0.5f / 0.3f;
            float i = c.DlssStrength, l = c.DlssLight, d = c.DlssDetail, s = c.DlssSkin; if (real) { i /= n[0]; l /= n[1]; d /= n[2]; s /= n[3]; }
            _board->Intensity = Mathf.Min(1f, i); _board->Tone = Mathf.Min(3f, l * more); _board->Structure = Mathf.Min(3f, d * more); _board->Skin = Mathf.Min(3f, s * more);
        }

        private static void Stop(string say)
        {
            if (On) Mod.Log.Msg("Live DLSS 5: off (" + say + ")");
            On = false; Status = say; Close();
        }
        private static void Close()
        {
            _want = _ready = false;
            if (_board != null) { _board->Quit = 1; UnmapViewOfFile((IntPtr)_board); _board = null; }
            if (_map != IntPtr.Zero) { CloseHandle(_map); _map = IntPtr.Zero; }
            DlssLocal.StopLive(ref _program, ref _group);
            if (_stop != null) _stop();
            if (_in != null) foreach (var t in _in) Drop(t); Drop(_mv); Drop(_out); _in = null; _mv = _out = null;
        }
        private static void Drop(RenderTexture t) { if (t == null) return; t.Release(); UnityEngine.Object.Destroy(t); }

        // Once per frame, right before the headset's camera draws.
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Frame(Camera cam)
        {
            _want = false; if (!On) return;
            float now = Time.unscaledTime;
            if (_board == null) return;
            if (_board->State < 0) { Mod.Log.Warning("Live DLSS 5: the helper said " + _board->State + ", see dlss5-feed-host.log in DLSS5\\run\\live"); Fail("DLSS 5 didn't start on this card"); return; }
            if (!DlssLocal.Alive(_program)) { Fail("DLSS 5 closed by itself"); return; }
            if (!_ready) { if (_board->State == 1) { _ready = true; _quiet = _rateAt = now; Status = "Running"; Mod.Log.Msg($"Live DLSS 5: running (ready after {now - _since:0.0} s)"); } else if (now - _since > 60f) { Fail("DLSS 5 took too long to start"); return; } else return; }
            Look(); HeadDepth.Want();
            var l = Camera.StereoscopicEye.Left; var r = Camera.StereoscopicEye.Right;
            _nowL = GL.GetGPUProjectionMatrix(WideFov.Eye(cam, l), false) * cam.GetStereoViewMatrix(l); _nowR = GL.GetGPUProjectionMatrix(WideFov.Eye(cam, r), false) * cam.GetStereoViewMatrix(r);
            int done = _done(); if (done < 0) { Fail("DLSS 5 stopped"); return; }
            if (done != _lastDone) { _lastDone = done; _quiet = now; } else if (_n > done && now - _quiet > 4f) { Fail("DLSS 5 got stuck"); return; } else if (_n == done) _quiet = now;
            if (now - _rateAt > 2f) { Rate = (done - _rateN) / (now - _rateAt); _rateN = done; _rateAt = now; Status = $"Running, {Rate:0} times a second"; }
            _want = true;
        }
        public static float Rate { get; private set; }
        private static void Fail(string why) { Mod.Log.Warning("Live DLSS 5: " + why); Stop(why); BoneMenuUi.Notify("Live DLSS 5 is off: " + why, 5f); DlssMenu.Redraw(); }

        // The headset's picture is finished (HeadPass.cs calls this on the last step).
        [MethodImpl(MethodImplOptions.NoInlining)] // (the Quest game doesn't have some of these calls, and never gets here)
        public static void Draw(IntPtr context, RenderTargetIdentifier eye, RenderTargetIdentifier depth, bool hasDepth)
        {
            if (!_want) return; _want = false;
            var cb = _cb; cb.Clear();
            int done = _lastDone, next = _n + 1; bool send = next - done <= 2; // never more than two waiting, and never over the set that is being shown
            cb.SetGlobalTexture(EyeId, eye); if (hasDepth) cb.SetGlobalTexture(DepthId, depth);
            cb.SetGlobalVector(SizeId, new Vector4(_w, _h, 1f / _w, 1f / _h)); cb.SetGlobalMatrix(InvL, _nowL.inverse); cb.SetGlobalMatrix(InvR, _nowR.inverse);
            if (send)
            {
                int s = next % Sets, was = _n % Sets; bool first = _n == 0;
                cb.SetGlobalMatrix(PrevL, first ? _nowL : _vpL[was]); cb.SetGlobalMatrix(PrevR, first ? _nowR : _vpR[was]);
                Small(cb, _in[s], 0); Small(cb, _mv, 1); cb.IssuePluginEvent(_send, next);
                _vpL[s] = _nowL; _vpR[s] = _nowR; _n = next;
            }
            if (done > 0 && _n - done < Sets)
            {
                int s = done % Sets;
                if (_shown != done) { cb.IssuePluginEvent(_fetch, done); _shown = done; }
                cb.SetGlobalTexture(NowId, new RenderTargetIdentifier(_in[_n % Sets])); cb.SetGlobalTexture(InId, new RenderTargetIdentifier(_in[s])); cb.SetGlobalTexture(OutId, new RenderTargetIdentifier(_out));
                cb.SetGlobalMatrix(ThenL, _vpL[s]); cb.SetGlobalMatrix(ThenR, _vpR[s]); cb.SetGlobalVector(HowId, new Vector4(1f, _keep, 0f, 0f));
                cb.SetRenderTarget(eye, RenderBufferLoadAction.Load, RenderBufferStoreAction.Store, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
                cb.DrawProcedural(Matrix4x4.identity, _mat, 2, MeshTopology.Triangles, 3);
            }
            var ctx = *(ScriptableRenderContext*)&context; ctx.ExecuteCommandBuffer(cb);
        }
        private static void Small(CommandBuffer cb, RenderTexture to, int pass)
        {
            cb.SetRenderTarget(new RenderTargetIdentifier(to), RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.DontCare);
            cb.DrawProcedural(Matrix4x4.identity, _mat, pass, MeshTopology.Triangles, 3);
        }
        public static void Broke(Exception e) { Mod.Log.Warning("Live DLSS 5: " + e); Stop("Something went wrong (see the log)"); }
    }
}
