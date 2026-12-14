using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using MelonLoader.NativeUtils;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace QuestShade
{
    // Headset field of view above normal. The headset only ever asks for its own fixed angle (Unity's XRDevice.fovZoomFactor can't go wider),
    // so the eye matrices are changed inside the render pipeline, where it writes down each eye's view at the start of a frame:
    // both eyes get a wider projection and the "skip what's off screen" planes are moved out to match. (Until 2.0.8 this was done at a later
    // step, ScriptableRenderer.SetupCullingParameters. That got hooked on a Quest, but the view never changed.)
    // Nothing is hooked until someone goes above 100.
    internal static unsafe class WideFov
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void AddView(IntPtr pass, IntPtr view, IntPtr method);

        private static NativeHook<AddView> _hook; private static AddView _mine; // keep the delegate alive
        private static volatile float _k = 1f; // 1 = normal, lower = wider
        private static IntPtr _head;
        private static int _cullOff, _viewsOff, _stride, _projOff, _viewOff; private static float _since = -1f;
        private static float _lx, _ly, _rx, _ry; // each eye's normal width and height
        private static bool _dead; private static int _frames; private static string _note; private static bool _logged;
        private static string Trial => Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "QuestShade", "widefov.try");

        public static void Tick(Config cfg, Camera head)
        {
            bool want = cfg.Enabled && cfg.HeadsetZoom < 0.99f && !_dead && head != null;
            if (want && _hook == null)
            {
                // The game went down right after this was switched on last time: go back to normal instead of crashing on every start.
                if (File.Exists(Trial))
                {
                    File.Delete(Trial); _dead = true; cfg.HeadsetZoom = 1f; cfg.SaveMenuSettings();
                    Mod.Log.Warning("Wide view: the game closed while this was starting last time, so the field of view is back to 100");
                    return;
                }
                try { File.WriteAllText(Trial, "1"); Attach(); }
                catch (Exception e) { _dead = true; want = false; Mod.Log.Warning("Wide view isn't possible here: " + e.Message); try { File.Delete(Trial); } catch { } }
            }
            _head = want ? head.Pointer : IntPtr.Zero;
            _k = want ? Mathf.Clamp(cfg.HeadsetZoom, 0.5f, 1f) : 1f;
            if (_note != null) { Mod.Log.Msg(_note); _note = null; }
            if (want && !_logged && _hook != null)
            {
                if (_since < 0f) _since = Time.unscaledTime;
                else if (_since < 1e8f && Time.unscaledTime - _since > 5f) { _since = 1e9f; Mod.Log.Warning("Wide view: switched on, but the headset's eyes never came by"); try { File.Delete(Trial); } catch { } }
            }
            if (want && _frames >= 0 && _logged && ++_frames > 300) { _frames = -1; try { File.Delete(Trial); } catch { } }
        }

        // What an eye of the headset is really drawn with: use this instead of the camera's own (normal) matrix.
        public static Matrix4x4 Eye(Camera cam, Camera.StereoscopicEye eye)
        {
            var p = cam.GetStereoProjectionMatrix(eye);
            // The camera may report the normal view or the already widened one: always start from the normal one.
            if (_k < 1f && _logged && cam.Pointer == _head) { bool l = eye == Camera.StereoscopicEye.Left; p.m00 = (l ? _lx : _rx) * _k; p.m11 = (l ? _ly : _ry) * _k; }
            return p;
        }

        private static void Attach()
        {
            IntPtr info = IntPtr.Zero;
            foreach (var f in typeof(XRPass).GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
                if (f.Name.StartsWith("NativeMethodInfoPtr_AddViewInternal_")) info = (IntPtr)f.GetValue(null);
            if (info == IntPtr.Zero) throw new Exception("this game version works differently");
            // Offsets inside plain structs come with the size of an object header on top.
            _cullOff = Off(typeof(XRPass), "_cullingParams_k__BackingField"); _viewsOff = Off(typeof(XRPass), "views");
            _projOff = Off(typeof(XRView), "projMatrix") - 16; _viewOff = Off(typeof(XRView), "viewMatrix") - 16;
            uint align = 0; _stride = IL2CPP.il2cpp_class_value_size(Il2CppClassPointerStore<XRView>.NativeClassPtr, ref align);
            if (_cullOff < 16 || _projOff < 0 || _viewOff < 0 || _viewsOff < 16 || _stride < 128 || _stride > 1024) throw new Exception($"unexpected layout ({_cullOff}, {_viewsOff}, {_projOff}, {_viewOff}, {_stride})");
            _mine = Detour;
            var hook = new NativeHook<AddView>(*(IntPtr*)info, Marshal.GetFunctionPointerForDelegate(_mine));
            hook.Attach(); _hook = hook;
            Mod.Log.Msg($"Wide view: ready (layout {_cullOff}, {_viewsOff}, {_projOff}, {_viewOff}, {_stride})");
        }

        private static int Off(Type t, string field)
        {
            var f = t.GetField("NativeFieldInfoPtr_" + field, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (f == null) throw new Exception("no " + field);
            return (int)IL2CPP.il2cpp_field_get_offset((IntPtr)f.GetValue(null));
        }

        // view: the eye's matrices, a copy made for this call (too big to be handed over any other way).
        private static void Detour(IntPtr pass, IntPtr view, IntPtr method)
        {
            float k = _k, w = 0f; bool on = k < 1f && !_dead && _head != IntPtr.Zero && view != IntPtr.Zero;
            if (on)
            {
                var p = (Matrix4x4*)(view + _projOff);
                // Not a normal eye projection: the layout isn't what we think it is, so hands off.
                if (p->m32 != -1f || !(p->m00 > 0.2f && p->m00 < 5f) || !(p->m11 > 0.2f && p->m11 < 5f)) { on = false; _dead = true; _note = $"Wide view: unexpected eye matrix ({p->m00}, {p->m11}, {p->m32}), switched off"; }
                else { w = p->m00; float h = p->m11; p->m00 = w * k; p->m11 = h * k; _rx = w; _ry = h; }
            }
            _hook.Trampoline(pass, view, method);
            if (!on) return;
            try
            {
                IntPtr list = *(IntPtr*)(pass + _viewsOff); if (list == IntPtr.Zero) return;
                IntPtr items = *(IntPtr*)(list + 16); int n = *(int*)(list + 24);
                if (items == IntPtr.Zero || n < 1 || n > 2) return;
                IntPtr first = items + 32, last = first + (n - 1) * _stride;
                var p0 = (Matrix4x4*)(first + _projOff); var p1 = (Matrix4x4*)(last + _projOff);
                if (n == 1) { _lx = p0->m00 / k; _ly = p0->m11 / k; }
                var c = (ScriptableCullingParameters*)(pass + _cullOff);
                int moved = WideCull.Planes((Plane*)&c->m_CullingPlanes, c->m_CullingPlaneCount, *p0, *(Matrix4x4*)(first + _viewOff), *p1, *(Matrix4x4*)(last + _viewOff));
                if (n == 1) // once per frame, not once per eye
                {
                    var m = c->m_CullingMatrix; m.m00 *= k; m.m01 *= k; m.m02 *= k; m.m03 *= k; m.m10 *= k; m.m11 *= k; m.m12 *= k; m.m13 *= k; c->m_CullingMatrix = m;
                    c->m_StereoProjectionMatrix.m00 *= k; c->m_StereoProjectionMatrix.m11 *= k;
                }
                if (!_logged && n == 2) { _logged = true; _note = $"Wide view: on, {w:0.###} -> {p1->m00:0.###}, {moved} of {c->m_CullingPlaneCount} planes moved"; }
            }
            catch (Exception e) { _dead = true; _note = "Wide view stopped: " + e.Message; }
        }
    }

    internal static unsafe class WideCull
    {
        // Moves the left/right/top/bottom planes out to the wider view of both eyes. Near and far stay.
        public static int Planes(Plane* planes, int count, Matrix4x4 p0, Matrix4x4 v0, Matrix4x4 p1, Matrix4x4 v1)
        {
            if (count < 4 || count > 10) return 0;
            Vector3 e0 = Pos(v0), e1 = Pos(v1), fwd = new Vector3(-v0.m20, -v0.m21, -v0.m22);
            Vector3 inside = (e0 + e1) * 0.5f + fwd * 5f;
            var side = stackalloc Plane[4];
            for (int i = 0; i < 4; i++)
            {
                Plane a = Side(p0, v0, i), b = Side(p1, v1, i);
                // The eye that looks furthest to this side decides the angle, then the plane backs off until both eyes are behind it.
                Vector3 nrm = Vector3.Dot(a.normal, fwd) > Vector3.Dot(b.normal, fwd) ? a.normal : b.normal;
                side[i] = new Plane { normal = nrm, distance = -Mathf.Min(Vector3.Dot(nrm, e0), Vector3.Dot(nrm, e1)) };
            }
            int moved = 0;
            for (int i = 0; i < count; i++)
            {
                var n = planes[i].normal; float f = Vector3.Dot(n, fwd);
                if (f > 0.97f || f < -0.97f) continue; // near, far
                float sign = Vector3.Dot(n, inside) + planes[i].distance >= 0f ? 1f : -1f;
                int best = -1; float bd = -2f;
                // Compare only the direction across the view, so the angle itself doesn't matter.
                Vector3 flat = (n * sign) - fwd * (f * sign);
                for (int s = 0; s < 4; s++) { Vector3 sf = side[s].normal - fwd * Vector3.Dot(side[s].normal, fwd); float d = Vector3.Dot(flat.normalized, sf.normalized); if (d > bd) { bd = d; best = s; } }
                if (bd < 0.8f) continue;
                planes[i] = new Plane { normal = side[best].normal * sign, distance = side[best].distance * sign };
                moved++;
            }
            return moved;
        }

        private static Vector3 Pos(Matrix4x4 v) => new Vector3(-(v.m00 * v.m03 + v.m10 * v.m13 + v.m20 * v.m23), -(v.m01 * v.m03 + v.m11 * v.m13 + v.m21 * v.m23), -(v.m02 * v.m03 + v.m12 * v.m13 + v.m22 * v.m23));

        // 0 left, 1 right, 2 bottom, 3 top; pointing inwards.
        private static Plane Side(Matrix4x4 p, Matrix4x4 v, int i)
        {
            float s = (i & 1) == 0 ? 1f : -1f;
            Vector3 c = i < 2 ? new Vector3(s * p.m00, 0f, s * p.m02 - 1f) : new Vector3(0f, s * p.m11, s * p.m12 - 1f); // in eye space: w plus or minus x (y)
            var n = new Vector3(c.x * v.m00 + c.y * v.m10 + c.z * v.m20, c.x * v.m01 + c.y * v.m11 + c.z * v.m21, c.x * v.m02 + c.y * v.m12 + c.z * v.m22).normalized;
            return new Plane { normal = n, distance = -Vector3.Dot(n, Pos(v)) };
        }
    }
}
