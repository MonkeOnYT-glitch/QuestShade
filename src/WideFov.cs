using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace QuestShade
{
    // Headset field of view above normal. The headset only ever asks for its own fixed angle (Unity's XRDevice.fovZoomFactor can't go wider),
    // so both eyes' matrices are changed inside the render pipeline. The order in there, every frame:
    //   "this camera is about to draw" -> XRSystem.UpdateFromCamera asks the headset for its normal view again (2.0.10 changed it before this, so
    //   its work was thrown away) -> renderer.SetupCullingParameters -> what's on screen is picked -> drawn.
    // SetupCullingParameters is a virtual method, so the game looks it up in the renderer's method table for every call. That entry is pointed here:
    // the view and the "skip what's off screen" planes are widened, then the game's own method runs. No game code is patched.
    // Nothing is touched until someone goes above 100.
    internal static unsafe class WideFov
    {
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void SetupCulling(IntPtr renderer, IntPtr culling, IntPtr cameraData, IntPtr method);

        private static SetupCulling _mine, _game; // keep both alive
        private static float _k = 1f; // 1 = normal, lower = wider
        private static IntPtr _head;
        private static int _xrOff, _passOff, _viewsOff, _stride, _projOff, _viewOff; private static float _since = -1f;
        private static float _lx, _ly, _rx, _ry; // each eye's normal width and height
        private static float _wrote; private static int _kept, _lost; private static bool _ready, _dead, _on; private static int _frames;
        private static string Trial => Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "QuestShade", "wideview.try");
        private static void Done() { try { File.Delete(Trial); } catch { } }

        public static void Tick(Config cfg, Camera head)
        {
            bool want = cfg.Enabled && cfg.HeadsetZoom < 0.99f && !_dead && head != null;
            if (want && !_ready)
            {
                // The game went down right after this was switched on last time: go back to normal instead of crashing on every start.
                if (File.Exists(Trial))
                {
                    File.Delete(Trial); cfg.HeadsetZoom = 1f; cfg.SaveMenuSettings(); // only back to normal: it can be turned up again by hand
                    Mod.Log.Warning("Wide view: the game closed while this was starting last time, so the field of view is back to 100");
                    return;
                }
                try { File.WriteAllText(Trial, "1"); Layout(); Attach(); _ready = true; }
                catch (Exception e) { _dead = true; want = false; Mod.Log.Warning("Wide view isn't possible here: " + e.Message); Tell(e.Message); Done(); }
            }
            _head = want ? head.Pointer : IntPtr.Zero;
            _k = want ? Mathf.Clamp(cfg.HeadsetZoom, 0.5f, 1f) : 1f;
            if (!want) { _on = false; return; }
            if (!_on)
            {
                if (_since < 0f) _since = Time.unscaledTime;
                else if (_since < 1e8f && Time.unscaledTime - _since > 90f) { _since = 1e9f; Mod.Log.Warning("Wide view: switched on, but the headset's eyes never came by (" + _why + ")"); Tell(_why); Done(); }
            }
            else if (_frames >= 0 && ++_frames > 300) { _frames = -1; Done(); }
        }
        private static void Tell(string why) { try { BoneMenuUi.Notify("The wider field of view couldn't start (" + why + "). Please send your Latest.log on Discord.", 8f); } catch { } }
        private static string _why = "its camera never drew"; // loading screens have no eyes for a while, so this is only said after a long time

        // What an eye of the headset is really drawn with: use this instead of the camera's own (normal) matrix.
        public static Matrix4x4 Eye(Camera cam, Camera.StereoscopicEye eye)
        {
            var p = cam.GetStereoProjectionMatrix(eye);
            // The camera may report the normal view or the already widened one: always start from the normal one.
            if (_k < 1f && _on && cam.Pointer == _head) { bool l = eye == Camera.StereoscopicEye.Left; p.m00 = (l ? _lx : _rx) * _k; p.m11 = (l ? _ly : _ry) * _k; }
            return p;
        }

        private static void Layout()
        {
            // Offsets inside plain structs come with the size of an object header on top.
            _xrOff = Off(typeof(CameraData), "xr") - 16; _passOff = Off(typeof(XRPass), "_multipassId_k__BackingField"); _viewsOff = Off(typeof(XRPass), "views");
            _projOff = Off(typeof(XRView), "projMatrix") - 16; _viewOff = Off(typeof(XRView), "viewMatrix") - 16;
            uint align = 0; _stride = IL2CPP.il2cpp_class_value_size(Il2CppClassPointerStore<XRView>.NativeClassPtr, ref align);
            if (_xrOff < 8 || _passOff < 16 || _projOff < 0 || _viewOff < 0 || _viewsOff < 16 || _stride < 128 || _stride > 1024) throw new Exception($"unexpected layout ({_xrOff}, {_passOff}, {_viewsOff}, {_projOff}, {_viewOff}, {_stride})");
            Mod.Log.Msg($"Wide view: ready (layout {_xrOff}, {_passOff}, {_viewsOff}, {_projOff}, {_viewOff}, {_stride})");
        }

        private static void Attach()
        {
            IntPtr info = IntPtr.Zero;
            foreach (var f in typeof(UniversalRenderer).GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
                if (f.Name.StartsWith("NativeMethodInfoPtr_SetupCullingParameters_")) info = (IntPtr)f.GetValue(null);
            if (info == IntPtr.Zero) throw new Exception("this game version works differently");
            IntPtr cls = Il2CppClassPointerStore<UniversalRenderer>.NativeClassPtr;
            IL2CPP.il2cpp_runtime_class_init(cls);
            var c = UnityVersionHandler.Wrap((Il2CppClass*)cls);
            var table = (VirtualInvokeData*)c.VTable; int count = c.VtableCount, at = -1;
            if (count < 4 || count > 512) throw new Exception("unexpected method table (" + count + ")");
            for (int i = 0; i < count; i++) if ((IntPtr)table[i].method == info) { at = i; break; }
            // The entry has to be exactly the method we know, with code behind it.
            if (at < 0 || table[at].methodPtr == IntPtr.Zero) throw new Exception("the method table looks different (" + at + " of " + count + ")");
            _game = Marshal.GetDelegateForFunctionPointer<SetupCulling>(table[at].methodPtr);
            _mine = OnCulling;
            table[at].methodPtr = Marshal.GetFunctionPointerForDelegate(_mine);
            Mod.Log.Msg($"Wide view: in place (entry {at} of {count})");
        }

        // The game is about to pick what's on screen for this camera. Every camera comes by here; only the headset's has eyes in its pass.
        private static void OnCulling(IntPtr renderer, IntPtr culling, IntPtr cameraData, IntPtr method)
        {
            try
            {
                if (_k < 1f && !_dead && culling != IntPtr.Zero && cameraData != IntPtr.Zero)
                {
                    IntPtr pass = *(IntPtr*)(cameraData + _xrOff);
                    if (Widen(pass, culling)) _first = pass;
                }
            }
            catch { _dead = true; }
            _game(renderer, culling, cameraData, method);
        }

        private static int Off(Type t, string field)
        {
            var f = t.GetField("NativeFieldInfoPtr_" + field, BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
            if (f == null) throw new Exception("no " + field);
            return (int)IL2CPP.il2cpp_field_get_offset((IntPtr)f.GetValue(null));
        }

        private static Matrix4x4* Views(IntPtr pass, out int n)
        {
            n = 0; if (pass == IntPtr.Zero) return null;
            IntPtr list = *(IntPtr*)(pass + _viewsOff); if (list == IntPtr.Zero) return null;
            IntPtr items = *(IntPtr*)(list + 16); n = *(int*)(list + 24);
            if (items == IntPtr.Zero || n < 1 || n > 2) { n = 0; return null; }
            return (Matrix4x4*)(items + 32);
        }

        // Widens the eyes of one pass. False when there was nothing to do (already wide, or not eyes at all).
        private static bool Widen(IntPtr pass, IntPtr culling)
        {
            var at = (IntPtr)Views(pass, out int n); if (n == 0) { if (!_on) _why = "no eyes in the pass"; return false; }
            int index = n == 1 ? *(int*)(pass + _passOff) : 0;
            float k = _k;
            for (int i = 0; i < n; i++)
            {
                var p = (Matrix4x4*)(at + i * _stride + _projOff);
                // Not a normal eye projection: the layout isn't what we think it is, so hands off.
                if (p->m32 != -1f || !(p->m00 > 0.2f && p->m00 < 5f) || !(p->m11 > 0.2f && p->m11 < 5f)) { _dead = true; Mod.Log.Warning($"Wide view: unexpected eye matrix ({p->m00}, {p->m11}, {p->m32}), switched off"); Done(); return false; }
                if (i == 0 && _wrote > 0f && Math.Abs(p->m00 - _wrote) < 1e-5f) return false; // these are ours already
            }
            int moved = 0, planes = 0;
            for (int i = 0; i < n; i++)
            {
                var p = (Matrix4x4*)(at + i * _stride + _projOff);
                if (i + index == 0) { _lx = p->m00; _ly = p->m11; }
                if (i + index == 1 || n == 1) { _rx = p->m00; _ry = p->m11; }
                p->m00 *= k; p->m11 *= k;
            }
            var p0 = (Matrix4x4*)(at + _projOff); _wrote = p0->m00;
            {
                IntPtr last = at + (n - 1) * _stride;
                var c = (ScriptableCullingParameters*)culling; planes = c->m_CullingPlaneCount;
                moved = WideCull.Planes((Plane*)&c->m_CullingPlanes, planes, *p0, *(Matrix4x4*)(at + _viewOff), *(Matrix4x4*)(last + _projOff), *(Matrix4x4*)(last + _viewOff));
                var m = c->m_CullingMatrix; m.m00 *= k; m.m01 *= k; m.m02 *= k; m.m03 *= k; m.m10 *= k; m.m11 *= k; m.m12 *= k; m.m13 *= k; c->m_CullingMatrix = m;
                c->m_StereoProjectionMatrix.m00 *= k; c->m_StereoProjectionMatrix.m11 *= k;
            }
            if (!_on) { _on = true; Mod.Log.Msg($"Wide view: on, {_lx:0.###} -> {_wrote:0.###}, {n} eye(s), {moved} of {planes} planes moved"); }
            return true;
        }

        private static IntPtr _first;

        // Right after it drew: is our view still in there?
        public static void End(Camera cam)
        {
            if (_kept > 30 || _lost > 5 || _k >= 1f || _dead || !_on || _first == IntPtr.Zero || cam == null || cam.Pointer != _head) return;
            try
            {
                var at = (IntPtr)Views(_first, out int n); if (n == 0) return;
                var p = (Matrix4x4*)(at + _projOff);
                // (Two passes, one per eye: the last one written is the second.)
                if (Math.Abs(p->m00 - _lx * _k) < 1e-4f) { if (++_kept == 30) Mod.Log.Msg("Wide view: the headset draws it"); return; }
                if (++_lost < 5) return;
                _lost = 6; Mod.Log.Warning($"Wide view: the game still puts its own view back ({p->m00:0.###} instead of {_lx * _k:0.###})");
            }
            catch (Exception e) { _dead = true; Mod.Log.Warning("Wide view stopped: " + e.Message); Done(); }
            finally { _first = IntPtr.Zero; }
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
