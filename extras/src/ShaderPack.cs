using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.XR;

namespace QuestShadeExtras
{
    // The four small shaders of QS Extras, loaded the first time something needs one.
    internal static class ShaderPack
    {
        public static Shader Beam, Glow, Blood, BloodPaint;
        private static bool _tried, _ok;

        public static bool Load()
        {
            if (_tried) return _ok;
            _tried = true;
            try
            {
                using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("QuestShadeExtras.Bundles.android");
                if (s == null) { Mod.Log.Error("Shaders missing from the DLL"); return false; }
                var bytes = new byte[s.Length];
                int read = 0; while (read < bytes.Length) { int n = s.Read(bytes, read, bytes.Length - read); if (n <= 0) break; read += n; }
                var bundle = Il2CppAssetBundleManager.LoadFromMemory(bytes);
                if (bundle == null) { Mod.Log.Error("Shaders didn't load"); return false; }
                Beam = Get(bundle, "QSBeam"); Glow = Get(bundle, "QSGlow"); Blood = Get(bundle, "QSBlood"); BloodPaint = Get(bundle, "QSBloodPaint");
                if (BloodPaint == null) Blood = null;
                _ok = true;
                Mod.Log.Msg($"Shaders loaded ({bytes.Length / 1024} KB): beam={Beam != null} glow={Glow != null} blood={Blood != null}");
            }
            catch (Exception e) { Mod.Log.Error("Shaders: " + e); }
            return _ok;
        }

        private static Shader Get(Il2CppAssetBundle b, string name)
        {
            var s = b.LoadAsset<Shader>("Assets/QuestShade/" + name + ".shader");
            if (s == null || !s.isSupported) return null;
            s.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return s;
        }

        public static bool HeadsetActive { get { try { return XRSettings.enabled && XRSettings.isDeviceActive && XRSettings.eyeTextureWidth > 0; } catch { return false; } } }

        // The headset draws both eyes in one go, the in-game camera has one.
        public static void SetStereo(Material m, bool stereo)
        {
            if (m == null) return;
            m.DisableKeyword("QS_STEREO_MULTIVIEW"); m.DisableKeyword("QS_STEREO_INSTANCING"); m.DisableKeyword("QS_PROCEDURAL");
            if (!stereo || !XRSettings.enabled || XRSettings.stereoRenderingMode == XRSettings.StereoRenderingMode.MultiPass) return;
            m.EnableKeyword(SystemInfo.supportsMultiview ? "QS_STEREO_MULTIVIEW" : "QS_STEREO_INSTANCING");
        }
    }
}
