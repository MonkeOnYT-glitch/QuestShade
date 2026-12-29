using System;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using UnityEngine;
using UnityEngine.Rendering;

namespace QuestShade
{
    // Straight to the engine. A normal call from a mod into the game goes through several layers, and every yes/no and every position comes back
    // in a box of its own that has to be cleaned up later. That is fine now and then, but shadows ask thousands of small questions a second
    // (is it on? where is it?). These ask the engine itself, the same functions the game's own calls end up in.
    // An engine function that is handed something destroyed would take the game down, so everything here looks first (Alive).
    // Works with plain addresses: keep the object itself around as long as its address is used.
    internal static unsafe class Fast
    {
        public struct Box { public float X, Y, Z, EX, EY, EZ; } // middle and half size, laid out like Unity's Bounds
        public struct V3 { public float X, Y, Z; }

        private static readonly int _native = Offset(); // where a Unity object keeps the address of its engine half (0 = destroyed)
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, byte> _enabled = (delegate* unmanaged[Cdecl]<IntPtr, byte>)Find("UnityEngine.Renderer::get_enabled");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, byte> _seen = (delegate* unmanaged[Cdecl]<IntPtr, byte>)Find("UnityEngine.Renderer::get_isVisible");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, byte> _batched = (delegate* unmanaged[Cdecl]<IntPtr, byte>)Find("UnityEngine.Renderer::get_isPartOfStaticBatch");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, Box*, void> _bounds = (delegate* unmanaged[Cdecl]<IntPtr, Box*, void>)Find("UnityEngine.Renderer::get_bounds_Injected");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, IntPtr> _go = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)Find("UnityEngine.Component::get_gameObject");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, IntPtr> _tr = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)Find("UnityEngine.Component::get_transform");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, IntPtr> _trOf = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)Find("UnityEngine.GameObject::get_transform");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, byte> _active = (delegate* unmanaged[Cdecl]<IntPtr, byte>)Find("UnityEngine.GameObject::get_activeInHierarchy");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, int> _layer = (delegate* unmanaged[Cdecl]<IntPtr, int>)Find("UnityEngine.GameObject::get_layer");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, V3*, void> _pos = (delegate* unmanaged[Cdecl]<IntPtr, V3*, void>)Find("UnityEngine.Transform::get_position_Injected");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, Quaternion*, void> _rot = (delegate* unmanaged[Cdecl]<IntPtr, Quaternion*, void>)Find("UnityEngine.Transform::get_rotation_Injected");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, int> _kids = (delegate* unmanaged[Cdecl]<IntPtr, int>)Find("UnityEngine.Transform::get_childCount");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, int, IntPtr> _kid = (delegate* unmanaged[Cdecl]<IntPtr, int, IntPtr>)Find("UnityEngine.Transform::GetChild");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, int> _tree = (delegate* unmanaged[Cdecl]<IntPtr, int>)Find("UnityEngine.Transform::internal_getHierarchyCount");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, int, int, void> _draw = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, int, int, void>)Find("UnityEngine.Rendering.CommandBuffer::Internal_DrawRenderer");
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, int, Vector4*, void> _cbVec = (delegate* unmanaged[Cdecl]<IntPtr, int, Vector4*, void>)Find("UnityEngine.Rendering.CommandBuffer::SetGlobalVector_Injected");
        private static readonly delegate* unmanaged[Cdecl]<int, Vector4*, void> _vec = (delegate* unmanaged[Cdecl]<int, Vector4*, void>)Find("UnityEngine.Shader::SetGlobalVectorImpl_Injected");
        private static readonly delegate* unmanaged[Cdecl]<int, Matrix4x4*, void> _mat = (delegate* unmanaged[Cdecl]<int, Matrix4x4*, void>)Find("UnityEngine.Shader::SetGlobalMatrixImpl_Injected");
        private static readonly delegate* unmanaged[Cdecl]<int, float, void> _flt = (delegate* unmanaged[Cdecl]<int, float, void>)Find("UnityEngine.Shader::SetGlobalFloatImpl");

        private static readonly int _idAt = IdAt(); // where the engine half keeps the object's number

        private static int IdAt()
        {
            try { var f = (delegate* unmanaged[Cdecl]<int>)Find("UnityEngine.Object::GetOffsetOfInstanceIDInCPlusPlusObject"); int at = f != null ? f() : 0; if (at > 0 && at < 256) return at; } catch { }
            return 0;
        }
        private static IntPtr Find(string name) { try { return IL2CPP.il2cpp_resolve_icall(name); } catch { return IntPtr.Zero; } }
        private static int Offset()
        {
            try { int at = (int)IL2CPP.il2cpp_field_get_offset(IL2CPP.GetIl2CppField(Il2CppClassPointerStore<UnityEngine.Object>.NativeClassPtr, "m_CachedPtr")); if (at >= 8 && at <= 64) return at; } catch { }
            return 0;
        }

        // Everything there? If a single one is missing on some build of the game, all of them go the normal way.
        public static readonly bool On = _native > 0 && _idAt > 0 && _enabled != null && _batched != null && _bounds != null && _go != null && _tr != null && _trOf != null && _active != null && _layer != null && _pos != null && _rot != null
            && _kids != null && _kid != null && _tree != null && _draw != null && _cbVec != null && _vec != null && _mat != null && _flt != null;

        public static IntPtr Of(Il2CppObjectBase o) => o is null ? IntPtr.Zero : o.Pointer;
        // Not destroyed. (Same test as Unity's own "== null", without asking.)
        public static bool Alive(IntPtr o) => o != IntPtr.Zero && *(IntPtr*)(o + _native) != IntPtr.Zero;

        // ---- Renderers. R is passed along for the normal way.
        // Exists, is switched on, and so is everything it hangs from.
        public static bool Shown(Renderer r, IntPtr p)
        {
            if (!On) return r != null && r.enabled && r.gameObject.activeInHierarchy;
            if (!Alive(p) || _enabled(p) == 0) return false;
            var g = _go(p); return Alive(g) && _active(g) != 0;
        }
        // Its object is switched on (the renderer itself may be off).
        public static bool Here(Renderer r, IntPtr p)
        {
            if (!On) return r != null && r.gameObject.activeInHierarchy;
            if (!Alive(p)) return false;
            var g = _go(p); return Alive(g) && _active(g) != 0;
        }
        // Some camera had it in its picture last frame.
        public static bool Seen(Renderer r, IntPtr p) => On && _seen != null ? Alive(p) && _seen(p) != 0 : r != null && r.isVisible;
        public static bool Exists(UnityEngine.Object o, IntPtr p) => On ? Alive(p) : o != null;
        public static int LayerOf(Component c, IntPtr p) => On ? _layer(_go(p)) : c.gameObject.layer;
        // Same number as GetInstanceID.
        public static int Id(UnityEngine.Object o, IntPtr p) => On ? *(int*)(*(IntPtr*)(p + _native) + _idAt) : o.GetInstanceID();
        // One address out of a list the game returned (only when On).
        public static IntPtr At<T>(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppArrayBase<T> list, int i) => ((IntPtr*)(list.Pointer + 4 * IntPtr.Size))[i];
        public static Box Bounds(Renderer r, IntPtr p)
        {
            Box b;
            if (On) { _bounds(p, &b); return b; }
            var u = r.bounds; return *(Box*)&u;
        }
        public static bool Batched(Renderer r, IntPtr p) => On ? _batched(p) != 0 : r.isPartOfStaticBatch;

        // ---- Places. False: it is gone.
        public static bool Pos(Transform t, IntPtr p, out V3 v)
        {
            if (On) { if (!Alive(p)) { v = default; return false; } V3 q; _pos(p, &q); v = q; return true; }
            if (t == null) { v = default; return false; }
            var u = t.position; v = *(V3*)&u; return true;
        }
        public static bool Rot(Transform t, IntPtr p, out Quaternion v)
        {
            if (On) { if (!Alive(p)) { v = default; return false; } Quaternion q; _rot(p, &q); v = q; return true; }
            if (t == null) { v = default; return false; }
            v = t.rotation; return true;
        }

        // ---- Walking through a level (only when On).
        public static IntPtr Object(IntPtr component) => _go(component);
        public static IntPtr Place(IntPtr component) => _tr(component);
        public static IntPtr PlaceOf(IntPtr obj) => _trOf(obj);
        public static int Layer(IntPtr obj) => _layer(obj);
        public static int Kids(IntPtr place) => _kids(place);
        public static IntPtr Kid(IntPtr place, int i) => _kid(place, i);
        public static int Tree(IntPtr place) => _tree(place);

        // ---- Drawing lists and shader values.
        public static void Draw(CommandBuffer cb, IntPtr list, Renderer r, IntPtr rp, Material m, IntPtr mp, int sub, int pass)
        {
            if (On) { if (Alive(rp) && Alive(mp)) _draw(list, rp, mp, sub, pass); }
            else cb.DrawRenderer(r, m, sub, pass);
        }
        public static void Set(CommandBuffer cb, IntPtr list, int id, float x, float y, float z, float w)
        {
            Vector4 v; float* f = (float*)&v; f[0] = x; f[1] = y; f[2] = z; f[3] = w;
            if (On) _cbVec(list, id, &v); else cb.SetGlobalVector(id, v);
        }
        public static void Set(int id, float x, float y, float z, float w)
        {
            Vector4 v; float* f = (float*)&v; f[0] = x; f[1] = y; f[2] = z; f[3] = w;
            if (On) _vec(id, &v); else Shader.SetGlobalVector(id, v);
        }
        public static void Set(int id, float v) { if (On) _flt(id, v); else Shader.SetGlobalFloat(id, v); }
        public static void Set(int id, in Mat m) { fixed (Mat* p = &m) { if (On) _mat(id, (Matrix4x4*)p); else Shader.SetGlobalMatrix(id, *(Matrix4x4*)p); } }

        // What a camera at (x, y, z) sees, looking along f. r, u: its right and up. (Unity's: the far side is negative.)
        public static Mat View(float x, float y, float z, Vector3 r, Vector3 u, Vector3 f)
        {
            Mat m = default; float* a = m.M;
            a[0] = r.x; a[4] = r.y; a[8] = r.z; a[12] = -(r.x * x + r.y * y + r.z * z);
            a[1] = u.x; a[5] = u.y; a[9] = u.z; a[13] = -(u.x * x + u.y * y + u.z * z);
            a[2] = -f.x; a[6] = -f.y; a[10] = -f.z; a[14] = f.x * x + f.y * y + f.z * z;
            a[15] = 1f; return m;
        }
        // Right and up for a light that shines along f, the same as LookRotation gives.
        public static void Sides(Vector3 f, out Vector3 r, out Vector3 u)
        {
            float ux = 0f, uy = 1f, uz = 0f; if (Math.Abs(f.y) > 0.99f) { uy = 0f; uz = 1f; }
            float x = uy * f.z - uz * f.y, y = uz * f.x - ux * f.z, z = ux * f.y - uy * f.x, k = 1f / (float)Math.Sqrt(x * x + y * y + z * z);
            r = default; u = default; r.x = x *= k; r.y = y *= k; r.z = z *= k;
            u.x = f.y * z - f.z * y; u.y = f.z * x - f.x * z; u.z = f.x * y - f.y * x;
        }
        public static Mat From(Matrix4x4 m) => *(Mat*)&m;

        // A matrix with plain numbers, laid out like Unity's (column by column): r row, c column.
        public struct Mat
        {
            public fixed float M[16];
            public float this[int r, int c] { get { return M[r + c * 4]; } set { M[r + c * 4] = value; } }
            public static Mat operator *(in Mat a, in Mat b)
            {
                Mat o;
                for (int c = 0; c < 4; c++) for (int r = 0; r < 4; r++)
                    o.M[r + c * 4] = a.M[r] * b.M[c * 4] + a.M[r + 4] * b.M[1 + c * 4] + a.M[r + 8] * b.M[2 + c * 4] + a.M[r + 12] * b.M[3 + c * 4];
                return o;
            }
        }
    }
}
