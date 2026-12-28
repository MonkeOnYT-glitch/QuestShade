using System;
using UnityEngine;

namespace QuestShade
{
    // What the Timeline studio does to the camera, next to moving it (that goes through ExternalLens).
    internal sealed partial class PhotoCamera
    {
        public float StudioZoom, StudioShake, StudioClock; // -1..1, 0..1, the second of the scene
        public float StudioBlack, StudioWhite;             // fade and flash, 0..1
        public bool HideMe;                                // you are the one filming: not in the picture
        public bool HideMenus;                             // the studio's camera never films menus, also with "Camera can see menus" on
        public Action<bool, bool> StudioHide; private bool _menusOut;
        private void StudioHideTick()
        {
            if (_menusOut != HideMenus) { _menusOut = HideMenus; _layoutMode = -1; } // which layers it sees
            if (StudioHide != null) try { StudioHide(Open && HideMe, Open && HideMenus); } catch (Exception e) { Mod.Log.Warning("Studio camera: couldn't leave you out: " + e.Message); StudioHide = null; }
        }
        public string StudioLabel;                         // replaces the text above the camera while it flies
        private bool Covered => StudioBlack > 0.001f || StudioWhite > 0.001f;

        private float _fovPlain; // the zoom somebody chose, without slow-mo and studio on top
        public float LensFov => _fovPlain > 0f ? _fovPlain : _cam != null ? _cam.fieldOfView : 60f;

        // Where the picture is taken from, the right way up (a vertical video turns the lens on its side).
        public bool LensPose(out Vector3 pos, out Quaternion rot)
        {
            pos = _lensPos; rot = _vertical ? _lensRot * Quaternion.Euler(0f, 0f, -90f) : _lensRot;
            return Open && _hasLensPose && _lensGo != null;
        }

        private float StudioFov(float fov)
        {
            if (StudioZoom == 0f) return fov;
            float times = Mathf.Pow(StudioZoom > 0f ? 3f : 1.8f, StudioZoom); // 1 = three times closer
            return Mathf.Clamp(2f * Mathf.Atan(Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad) / times) * Mathf.Rad2Deg, 4f, 150f);
        }

        // Worked out from the time in the scene, so the same moment always shakes the same way: in the preview, and in every render.
        private Quaternion StudioJolt(out Vector3 push)
        {
            push = Vector3.zero;
            if (StudioShake <= 0.001f) return Quaternion.identity;
            float a = StudioShake, t = StudioClock;
            float N(float p) => 0.55f * Mathf.Sin(t * 41f + p) + 0.3f * Mathf.Sin(t * 67f + p * 2.7f) + 0.15f * Mathf.Sin(t * 23f + p * 5.1f);
            push = new Vector3(N(1f), N(2.3f), 0f) * (0.02f * a);
            return Quaternion.Euler(3f * a * N(3.7f), 3f * a * N(5.2f), 2.2f * a * N(7.9f));
        }
    }
}
