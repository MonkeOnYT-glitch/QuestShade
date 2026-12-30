using System;
using UnityEngine;
using UnityEngine.Experimental.Rendering.Universal;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace QuestShade
{
    // Shadows (and a few other effects) need the headset's depth picture. Asking for it the normal way makes the engine stop halfway
    // through the frame to copy it: the whole anti-aliased picture is written out to memory and read back in, which is one of the most
    // expensive things a Quest GPU can do. QuestShade only reads it at the very end, so it asks for the copy to happen after everything
    // is drawn instead: an empty pass, queued late in the frame, that says "I need depth".
    internal static class HeadDepth
    {
        private static int _want = -10, _wantLens = -10;
        private static RenderObjectsPass _pass;
        private static bool _failed, _forced, _lensForced, _checked, _early, _logged, _lensLogged, _moved;
        private static RenderPassEvent _origCallback;
        private static UniversalAdditionalCameraData _forcedOn;
        private static UniversalRenderer _movedOn;

        // Anything that reads the headset's depth calls this every frame.
        public static void Want() => _want = Time.frameCount;
        public static bool Wanted => Time.frameCount - _want <= 1;
        public static void WantLens() => _wantLens = Time.frameCount;
        public static bool LensWanted => Time.frameCount - _wantLens <= 1;

        // Same late depth copy for the in-game camera: keeps opaque + transparent in one Vulkan render pass (no LoadColor/LoadDepth).
        public static void BeginLens(Config cfg, UniversalRenderer r, UniversalAdditionalCameraData d, bool want)
        {
            if (r == null || d == null) return;
            if (!want)
            {
                if (_lensForced || d.requiresDepthTexture) { _lensForced = false; d.requiresDepthTexture = false; }
                return;
            }
            if (!_failed && cfg != null && cfg.LateDepth && !Early(r))
            {
                try
                {
                    if (d.requiresDepthTexture) d.requiresDepthTexture = false;
                    _lensForced = false;
                    Late(r);
                    if (!_lensLogged) { _lensLogged = true; Mod.Log.Msg("Camera depth: copied once, after everything is drawn"); }
                    return;
                }
                catch (Exception e) { Mod.Log.Warning("Camera depth: late copy failed, using the normal one: " + e.Message); }
            }
            if (!d.requiresDepthTexture) d.requiresDepthTexture = true;
            _lensForced = true;
        }

        public static void Begin(Config cfg, UniversalRenderer r, UniversalAdditionalCameraData d)
        {
            if (r == null || d == null) return;
            if (Time.frameCount - _want > 1) { Release(); return; }
            if (!_forced && d.requiresDepthTexture) { Log("the game already makes one"); return; }
            if (!_failed && cfg != null && cfg.LateDepth && !Early(r))
            {
                try { Late(r); Log("copied once, after everything is drawn"); Check(); if (!_failed) return; }
                catch (Exception e) { _failed = true; Mod.Log.Warning("Headset depth: the cheap way failed, using the normal one: " + e.Message); }
            }
            PutBack();
            if (!_forced) { _forced = true; _forcedOn = d; }
            if (!d.requiresDepthTexture) d.requiresDepthTexture = true;
            Log("copied in the middle of the frame (slower)");
        }

        private static void Late(UniversalRenderer r)
        {
            if (_forced) Release();
            if (_pass == null)
            {
                _pass = new RenderObjectsPass("QuestShade depth", (RenderPassEvent)510, null, RenderQueueType.Transparent, 0, new RenderObjects.CustomCameraSettings());
                // No picture to draw into: the engine then leaves everything as it is for this pass.
                _pass.ConfigureTarget(new RenderTargetIdentifier(0));
                _pass.ConfigureInput(ScriptableRenderPassInput.Depth);
            }
            // The engine's own "extra things to draw" step has to stay in front of the copy: after it the picture can't be added to any more.
            if (!_moved)
            {
                var cb = r.m_OnRenderObjectCallbackPass;
                if (cb != null) { _origCallback = cb.renderPassEvent; cb.renderPassEvent = (RenderPassEvent)451; _moved = true; _movedOn = r; }
            }
            r.EnqueuePass(_pass);
        }

        // Is there really something in it? A strip down the middle of the picture (there is nearly always a floor, a wall or your own body)
        // that stays empty eight times in a row means this headset doesn't do the late copy: go back to the normal way by itself.
        private static bool _proved, _reading; private static float _checkAt = -1f; private static int _empty; private static AsyncGPUReadbackRequest _req;
        private static readonly int DepthId = Shader.PropertyToID("_CameraDepthTexture");
        private static unsafe void Check()
        {
            if (_proved) return;
            float now = Time.unscaledTime;
            if (_checkAt < 0f) { _checkAt = now + 4f; return; }
            try
            {
                if (_reading)
                {
                    if (!_req.done) return;
                    _reading = false;
                    if (_req.hasError) { _proved = true; Mod.Log.Msg("Headset depth: couldn't be checked on this headset"); return; }
                    var p = (byte*)_req.GetDataRaw(0); int n = _req.layerDataSize; bool any = false;
                    for (int i = 0; i < n && !any; i++) any = p[i] != 0;
                    if (any) { _proved = true; Mod.Log.Msg("Headset depth: checked, it works"); return; }
                    if (++_empty >= 8) { _failed = true; Mod.Log.Warning("Headset depth: the cheap way gives an empty picture here, using the normal one"); }
                    return;
                }
                if (now < _checkAt) return;
                _checkAt = now + 2f;
                var t = Shader.GetGlobalTexture(DepthId);
                if (t == null || t.width < 400) { if (++_empty >= 8) { _proved = true; Mod.Log.Msg("Headset depth: couldn't be checked (no picture to look at)"); } return; }
                _req = AsyncGPUReadback.Request(t, 0, t.width / 2, 16, 0, t.height, 0, 1, (Il2CppSystem.Action<AsyncGPUReadbackRequest>)null);
                _reading = true;
            }
            catch (Exception e) { _proved = true; _reading = false; Mod.Log.Msg("Headset depth: couldn't be checked (" + e.Message + ")"); }
        }

        // Render features of the game (or another mod) that might draw after the copy: then the late copy isn't safe.
        private static bool Early(UniversalRenderer r)
        {
            if (_checked) return _early;
            _checked = true; _early = false;
            try
            {
                var list = r.rendererFeatures;
                for (int i = 0; list != null && i < list.Count; i++)
                {
                    var f = list[i];
                    if (f == null || !f.isActive) continue;
                    string n = ""; try { n = f.GetIl2CppType().Name; } catch { }
                    if (n.IndexOf("VRS", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    _early = true; Mod.Log.Msg("Headset depth: render feature '" + n + "' is on");
                }
            }
            catch { _early = true; }
            return _early;
        }

        private static void PutBack()
        {
            if (!_moved) return;
            _moved = false;
            try { if (_movedOn != null && _movedOn.m_OnRenderObjectCallbackPass != null) _movedOn.m_OnRenderObjectCallbackPass.renderPassEvent = _origCallback; } catch { }
            _movedOn = null;
        }

        public static void Release()
        {
            if (_forced) { _forced = false; try { if (_forcedOn != null) _forcedOn.requiresDepthTexture = false; } catch { } _forcedOn = null; }
            PutBack();
        }

        public static void Unhooked() { Release(); _checked = false; _logged = false; _lensLogged = false; _lensForced = false; }

        // The headset picture is drawn the light way this frame (HeadPass): that needs no copy at all.
        public static void NotNeeded() { if (_forced) Release(); }

        private static void Log(string how) { if (_logged) return; _logged = true; Mod.Log.Msg("Headset depth: " + how); }
    }
}
