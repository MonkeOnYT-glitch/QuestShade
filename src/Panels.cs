using System;
using System.Collections.Generic;
using UnityEngine;

namespace QuestShade
{
    // Flat things in front of you that effects must leave alone: the in-game camera's screens and the game's menus. Effects worked
    // out from scene depth (clouds, wet floors, shadows, blur) are meant for what is behind them and used to be drawn over them.
    // The final pass gets a "world -> rectangle" matrix for up to three.
    internal static class Panels
    {
        private static readonly int[] Ids = { Shader.PropertyToID("_QS_Panel0"), Shader.PropertyToID("_QS_Panel1"), Shader.PropertyToID("_QS_Panel2") };
        private static readonly int OnId = Shader.PropertyToID("_QS_Panels");
        public static float Gain { get; private set; } // over 1: a menu is held back while eyes are adjusted to the dark
        public static Action<List<MeshRenderer>> Screens; // the in-game camera's screens
        public static Func<(Transform t, Rect r)?> Menu;   // the open menu, if any
        private static readonly List<MeshRenderer> _screens = new List<MeshRenderer>();
        private static readonly Dictionary<int, Bounds> _bounds = new Dictionary<int, Bounds>();
        // How much brighter eye adaptation makes the picture. The world keeps it while a menu is open, only the menu's bright text is held back.
        public static float EyeGain = 1f;
        private static bool _was;

        public static void OnLevel() => _bounds.Clear();

        public static void BeginCamera(bool head)
        {
            if (!head) { if (_was) { Shader.SetGlobalVector(OnId, Vector4.zero); _was = false; Gain = 0f; } return; }
            int n = 0; float gain = 0f;
            try
            {
                var m = Menu?.Invoke();
                if (m != null && m.Value.t != null) { Set(n++, FromRect(m.Value.t, m.Value.r)); gain = EyeGain > 1.01f ? EyeGain : 0f; } // always slot 0
                var c = WristChat.Panel();
                if (c != null) Set(n++, FromRect(c.Value.Item1, c.Value.Item2));
                _screens.Clear(); Screens?.Invoke(_screens);
                foreach (var r in _screens)
                {
                    if (n >= 3) break;
                    if (r != null && r.enabled && r.gameObject.activeInHierarchy && Box(r, out var b)) Set(n++, FromBox(r.transform, b));
                }
            }
            catch { }
            _was = n > 0;
            Shader.SetGlobalVector(OnId, new Vector4(n > 0 ? 1 : 0, n > 1 ? 1 : 0, n > 2 ? 1 : 0, gain)); Gain = gain;
        }

        private static void Set(int i, Matrix4x4 m) => Shader.SetGlobalMatrix(Ids[i], m);

        private static bool Box(MeshRenderer r, out Bounds b)
        {
            int id = r.GetInstanceID();
            if (_bounds.TryGetValue(id, out b)) return true;
            var f = r.GetComponent<MeshFilter>(); var mesh = f != null ? f.sharedMesh : null;
            if (mesh == null) return false;
            _bounds[id] = b = mesh.bounds;
            return true;
        }

        private static Matrix4x4 FromRect(Transform t, Rect r)
        {
            var m = Matrix4x4.identity;
            m.m00 = 2f / Mathf.Max(r.width, 1e-4f); m.m03 = -r.center.x * m.m00;
            m.m11 = 2f / Mathf.Max(r.height, 1e-4f); m.m13 = -r.center.y * m.m11;
            return m * t.worldToLocalMatrix;
        }

        // The thinnest side of the mesh is the way it faces.
        private static Matrix4x4 FromBox(Transform t, Bounds b)
        {
            var s = t.lossyScale; var e = b.extents; var c = b.center;
            var size = new Vector3(Mathf.Abs(e.x * s.x), Mathf.Abs(e.y * s.y), Mathf.Abs(e.z * s.z));
            int thin = size.x <= size.y && size.x <= size.z ? 0 : size.y <= size.z ? 1 : 2, u = thin == 0 ? 1 : 0, v = thin == 2 ? 1 : 2;
            float At(Vector3 a, int i) => i == 0 ? a.x : i == 1 ? a.y : a.z;
            Vector4 Row(int i, float k) => new Vector4(i == 0 ? k : 0f, i == 1 ? k : 0f, i == 2 ? k : 0f, -At(c, i) * k);
            var m = Matrix4x4.identity;
            m.SetRow(0, Row(u, 1f / Mathf.Max(At(e, u), 1e-5f)));
            m.SetRow(1, Row(v, 1f / Mathf.Max(At(e, v), 1e-5f)));
            m.SetRow(2, Row(thin, 1f));
            return m * t.worldToLocalMatrix;
        }
    }
}
