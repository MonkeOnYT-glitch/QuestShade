using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace QuestShade
{
    // The game picks how detailed a model is by how much of the picture it fills, not by how many dots that is. A video is 720 dots high and
    // the headset's picture about 1900, so the video camera kept drawing detail that no dot of the video can show. While filming, the
    // simpler models come a little sooner for that camera only; photos and the headset keep everything.
    internal static class LensDetail
    {
        public static bool Split = true, TestNoScene, TestNoFx, TestNoSend;       // tests
        public static bool Filming;            // set while a video or stream runs
        private static float Least = 0.6f;     // never less than this part of the usual distance (1 = off)
        private static float _was = -1f;

        public static void Begin(Camera cam)
        {
            if (!Filming || Least >= 1f || _was >= 0f) return;
            var rt = cam.targetTexture;
            int eye = UnityEngine.XR.XRSettings.eyeTextureHeight;
            if (rt == null || eye <= 0) return;
            float part = Mathf.Clamp(rt.height / (float)eye, Least, 1f);
            if (part >= 1f) return;
            float now = QualitySettings.lodBias;
            QualitySettings.lodBias = now * part;
            _was = now;
        }

        public static void Back()
        {
            if (_was < 0f) return;
            QualitySettings.lodBias = _was;
            _was = -1f;
        }

        // The fog and light settings of the place the camera is in were put together from all the zones of the level for every filmed picture.
        // They change slowly, so while filming that happens a few times a second, and the pictures in between use the last ones.
        private static bool _own, _noZones; private static float _zonesAt; public static bool Zones = true; // tests
        // The headset's own picture may be a little simpler towards its edges while filming (the video is drawn by itself, nothing changes in it).
        public static int Edges = 0; private static int _edgesWas = -1; private static bool _noEdges; // 0 = left alone
        private static void EdgeTick()
        {
            if (Plat.Quest && !_noEdges && (_edgesWas >= 0 || (Filming && Edges > 0))) EdgeSet();
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void EdgeSet()
        {
            try
            {
                int now = (int)Il2Cpp.OVRManager.foveatedRenderingLevel; if (now < 0 || now > 4) { _noEdges = true; return; }
                if (Filming && Edges > 0) { if (_edgesWas < 0) { _edgesWas = now; Mod.Log.Msg($"Recording: headset edges {now} -> {Edges}"); } if (now < Edges) Il2Cpp.OVRManager.foveatedRenderingLevel = (Il2Cpp.OVRManager.FoveatedRenderingLevel)Edges; }
                else { Il2Cpp.OVRManager.foveatedRenderingLevel = (Il2Cpp.OVRManager.FoveatedRenderingLevel)_edgesWas; _edgesWas = -1; }
            }
            catch (System.Exception e) { _noEdges = true; Mod.Log.Warning("Recording: headset edges left alone (" + e.Message + ")"); }
        }

        public static void Look(Camera cam, UniversalAdditionalCameraData data)
        {
            EdgeTick();
            if (Plat.PC) return; // the game's own glow and colours come from these zones there. With a set of its own the camera lost part of them, and videos came out hazier than photos
            if (_noZones || cam == null || data == null || (!_own && !(Filming && Zones))) return;
            try
            {
                if (!Filming || !Zones) { _own = false; CameraExtensions.SetVolumeFrameworkUpdateMode(cam, VolumeFrameworkUpdateMode.UsePipelineSettings); CameraExtensions.DestroyVolumeStack(cam, data); return; }
                if (!_own) { _own = true; _zonesAt = 0f; CameraExtensions.SetVolumeFrameworkUpdateMode(cam, VolumeFrameworkUpdateMode.ViaScripting); }
                if (Time.unscaledTime < _zonesAt) return; _zonesAt = Time.unscaledTime + 0.2f; CameraExtensions.UpdateVolumeStack(cam, data);
            }
            catch (System.Exception e) { _noZones = true; Mod.Log.Warning("Video camera: zones every picture again (" + e.Message + ")"); try { CameraExtensions.SetVolumeFrameworkUpdateMode(cam, VolumeFrameworkUpdateMode.UsePipelineSettings); } catch { } }
        }
    }
}
