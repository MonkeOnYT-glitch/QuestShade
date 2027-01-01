using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.XR;

namespace QuestShade
{
    internal static class ShaderPack
    {
        public static Shader FinalBlit, FinalBlitLens, Screen, Yuv, Scene, Post, Body, Outline, Shadow, ShadowCaster, WallCaster, HeadGlow, Live;
        private static Il2CppAssetBundle _bundle; private static readonly System.Collections.Generic.Dictionary<string, Texture2D> _tex = new System.Collections.Generic.Dictionary<string, Texture2D>();

        // Overlay pictures are big: each one is only loaded when you pick it.
        public static Texture2D Tex(string name)
        {
            if (_tex.TryGetValue(name, out var t) && t != null) return t;
            if (_bundle == null) return null;
            try { t = _bundle.LoadAsset<Texture2D>("Assets/QuestShade/Overlays/" + name + ".png"); if (t != null) t.hideFlags = HideFlags.DontUnloadUnusedAsset; else Mod.Log.Warning("Overlay picture missing: " + name); }
            catch (Exception e) { Mod.Log.Warning("Overlay picture " + name + ": " + e.Message); t = null; }
            return _tex[name] = t;
        }
        public static GameObject Handheld;
        public static string Error;
        private static bool _tried;

        public static bool Load()
        {
            if (FinalBlit != null) return true;
            if (_tried) return false;
            _tried = true;
            try
            {
                var bytes = Pack();
                if (bytes == null) { Error = "shader pack missing from DLL"; Mod.Log.Error(Error); return false; }
                var bundle = Il2CppAssetBundleManager.LoadFromMemory(bytes);
                if (bundle == null) { Error = "shader pack failed to load"; Mod.Log.Error(Error); return false; }
                _bundle = bundle;
                FinalBlit = Get(bundle, "Assets/QuestShade/QSFinalBlit.shader");
                FinalBlitLens = Get(bundle, "Assets/QuestShade/QSFinalBlitLens.shader"); // the in-game camera draws every step a shader has: this one has only one
                Screen = Get(bundle, "Assets/QuestShade/QSScreen.shader");
                Yuv = Get(bundle, "Assets/QuestShade/QSYUV.shader");
                Scene = Get(bundle, "Assets/QuestShade/QSScene.shader");
                Post = Get(bundle, "Assets/QuestShade/QSPost.shader");
                Body = Get(bundle, "Assets/QuestShade/QSBody.shader");
                Outline = Get(bundle, "Assets/QuestShade/QSOutline.shader");
                Shadow = Get(bundle, "Assets/QuestShade/QSShadow.shader");
                ShadowCaster = Get(bundle, "Assets/QuestShade/QSShadowCaster.shader");
                WallCaster = Get(bundle, "Assets/QuestShade/QSWallCaster.shader");
                HeadGlow = Get(bundle, "Assets/QuestShade/QSHeadGlow.shader");
                if (Plat.PC) Live = Get(bundle, "Assets/QuestShade/QSLive.shader");
                try
                {
                    Handheld = Body != null ? bundle.LoadAsset<GameObject>("Assets/QuestShade/HandheldCam/QSHandheld.prefab") : null;
                    if (Handheld != null) Handheld.hideFlags = HideFlags.DontUnloadUnusedAsset;
                }
                catch (Exception e) { Mod.Log.Warning("Camera model failed to load: " + e.Message); Handheld = null; }
                if (FinalBlit == null) { Error = "post shader not supported on this GPU"; Mod.Log.Error(Error); return false; }
                Mod.Log.Msg($"Shader pack loaded ({bytes.Length / 1024} KB): blit={Ok(FinalBlit)} camera={Ok(FinalBlitLens)} screen={Ok(Screen)} yuv={Ok(Yuv)} bloom/dof={Ok(Post)} headset glow={Ok(HeadGlow)} shadows={Ok(Shadow)} shadow map={Ok(ShadowCaster)} camera model={(Handheld != null ? "ok" : "missing")}");
                return true;
            }
            catch (Exception e) { Error = "shader pack error: " + e.Message; Mod.Log.Error("Shader pack: " + e); return false; }

            static string Ok(Shader s) => s != null ? "ok" : "unsupported";
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void Unpack(System.IO.Stream s, System.IO.Stream to) { using var g = new System.IO.Compression.BrotliStream(s, System.IO.Compression.CompressionMode.Decompress); g.CopyTo(to); }

        // Quest and PC each need shaders of their own (Vulkan and Direct3D 11). Both packs are in the DLL, the one for PC zipped up.
        private static byte[] Pack()
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(Plat.Quest ? "QuestShade.Bundles.android" : "QuestShade.Bundles.windows");
            if (s == null) return null;
            using var m = new System.IO.MemoryStream();
            if (Plat.Quest) s.CopyTo(m); else Unpack(s, m);
            return m.ToArray();
        }

        private static Shader Get(Il2CppAssetBundle b, string path)
        {
            var s = b.LoadAsset<Shader>(path);
            if (s == null || !s.isSupported) return null;
            s.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return s;
        }

        public static bool HeadsetActive
        {
            get { try { return XRSettings.enabled && XRSettings.isDeviceActive && XRSettings.eyeTextureWidth > 0; } catch { return false; } }
        }

        public static void SetStereo(Material m, bool stereo, bool procedural = false)
        {
            if (m == null) return;
            m.DisableKeyword("QS_STEREO_MULTIVIEW");
            m.DisableKeyword("QS_STEREO_INSTANCING");
            if (procedural) m.EnableKeyword("QS_PROCEDURAL"); else m.DisableKeyword("QS_PROCEDURAL");
            if (!stereo || !XRSettings.enabled || XRSettings.stereoRenderingMode == XRSettings.StereoRenderingMode.MultiPass) return;
            m.EnableKeyword(SystemInfo.supportsMultiview ? "QS_STEREO_MULTIVIEW" : "QS_STEREO_INSTANCING");
        }
    }
}
