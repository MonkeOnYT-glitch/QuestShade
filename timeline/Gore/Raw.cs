#nullable disable
using System;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace TimelineGore
{
    // Lists that belong to the game, copied as plain memory. On Quest, reading one item by item (list[i], or turning it into a normal
    // array) closes the whole game: that is what mesh corners did in 0.1.0 and skeleton poses in 0.3.0.
    // New lists need a long: new Il2CppStructArray<T>(5) means "the list at address 5" in newer C#. That was the crash in 0.1.0 and 0.3.x.
    internal static unsafe class Raw
    {
        // What comes before the items: type, lock, bounds, length.
        private static byte* Items<T>(Il2CppStructArray<T> list, int needed) where T : unmanaged
        {
            byte* p = (byte*)list.Pointer;
            long length = *(long*)(p + 24);
            if (length < needed || length > 10000000) throw new InvalidOperationException($"a list of {length} where {needed} are needed");
            return p + 32;
        }

        public static T[] Read<T>(Il2CppStructArray<T> list, int count) where T : unmanaged
        {
            var to = new T[count];
            if (count == 0) return to;
            long bytes = (long)count * sizeof(T);
            fixed (T* p = to) Buffer.MemoryCopy(Items(list, count), p, bytes, bytes);
            GC.KeepAlive(list);
            return to;
        }

        public static void Write<T>(T[] from, Il2CppStructArray<T> list) where T : unmanaged
        {
            if (from.Length == 0) return;
            long bytes = (long)from.Length * sizeof(T);
            fixed (T* p = from) Buffer.MemoryCopy(p, Items(list, from.Length), bytes, bytes);
            GC.KeepAlive(list);
        }
    }

    // A placement in space, worked out here instead of in the game: three rows, the last number of each is the position.
    internal struct Frame
    {
        public float a, b, c, x, d, e, f, y, g, h, i, z;

        // From the 16 numbers of a matrix as the game stores them, column after column.
        public static Frame Inverse(float[] m, int at)
        {
            float a = m[at], d = m[at + 1], g = m[at + 2], b = m[at + 4], e = m[at + 5], h = m[at + 6], c = m[at + 8], f = m[at + 9], i = m[at + 10], x = m[at + 12], y = m[at + 13], z = m[at + 14];
            float A = e * i - f * h, B = f * g - d * i, C = d * h - e * g, det = a * A + b * B + c * C;
            float k = MathF.Abs(det) > 1e-20f ? 1f / det : 0f;
            Frame r = default;
            r.a = A * k; r.b = (c * h - b * i) * k; r.c = (b * f - c * e) * k;
            r.d = B * k; r.e = (a * i - c * g) * k; r.f = (c * d - a * f) * k;
            r.g = C * k; r.h = (b * g - a * h) * k; r.i = (a * e - b * d) * k;
            r.x = -(r.a * x + r.b * y + r.c * z); r.y = -(r.d * x + r.e * y + r.f * z); r.z = -(r.g * x + r.h * y + r.i * z);
            return r;
        }

        public UnityEngine.Vector3 Turn(UnityEngine.Vector3 v) => Geo.V(a * v.x + b * v.y + c * v.z, d * v.x + e * v.y + f * v.z, g * v.x + h * v.y + i * v.z);
        public UnityEngine.Vector3 Place(UnityEngine.Vector3 v) { var t = Turn(v); return Geo.V(t.x + x, t.y + y, t.z + z); }
    }
}
