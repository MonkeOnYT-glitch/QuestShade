#nullable disable
using System;
using UnityEngine;

namespace TimelineGore
{
    // Vector math without calls into the game. Under Il2CppInterop every Vector3 operator is one, and hit tests do thousands.
    internal static class Geo
    {
        public static Vector3 V(float x, float y, float z) { Vector3 v = default; v.x = x; v.y = y; v.z = z; return v; }
        public static Vector3 Add(Vector3 a, Vector3 b) => V(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vector3 Sub(Vector3 a, Vector3 b) => V(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vector3 Mul(Vector3 a, float s) => V(a.x * s, a.y * s, a.z * s);
        public static Vector3 Along(Vector3 a, Vector3 dir, float s) => V(a.x + dir.x * s, a.y + dir.y * s, a.z + dir.z * s);
        public static float Dot(Vector3 a, Vector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
        public static Vector3 Cross(Vector3 a, Vector3 b) => V(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
        public static float Len(Vector3 a) => MathF.Sqrt(Dot(a, a));
        public static float Dist(Vector3 a, Vector3 b) => Len(Sub(a, b));

        public static Vector3 Norm(Vector3 a)
        {
            float l = Len(a);
            return l > 1e-6f ? Mul(a, 1f / l) : V(0f, 1f, 0f);
        }

        public static Vector3 AnyPerpendicular(Vector3 a) => Norm(Cross(a, MathF.Abs(a.y) < 0.9f ? V(0f, 1f, 0f) : V(1f, 0f, 0f)));

        private static float Clamp01(float t) => t < 0f ? 0f : (t > 1f ? 1f : t);

        // Closest points of two line pieces, p1-q1 and p2-q2. s is how far along the first one (0 to 1). Returns the distance.
        public static float SegmentSegment(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2, out float s, out Vector3 c1, out Vector3 c2)
        {
            Vector3 d1 = Sub(q1, p1), d2 = Sub(q2, p2), r = Sub(p1, p2);
            float a = Dot(d1, d1), e = Dot(d2, d2), f = Dot(d2, r), t;

            if (a <= 1e-9f && e <= 1e-9f) { s = 0f; t = 0f; }
            else if (a <= 1e-9f) { s = 0f; t = Clamp01(f / e); }
            else
            {
                float c = Dot(d1, r);
                if (e <= 1e-9f) { t = 0f; s = Clamp01(-c / a); }
                else
                {
                    float b = Dot(d1, d2), denom = a * e - b * b;
                    s = denom > 1e-9f ? Clamp01((b * f - c * e) / denom) : 0f;
                    t = (b * s + f) / e;
                    if (t < 0f) { t = 0f; s = Clamp01(-c / a); }
                    else if (t > 1f) { t = 1f; s = Clamp01((b - c) / a); }
                }
            }

            c1 = Along(p1, d1, s);
            c2 = Along(p2, d2, t);
            return Dist(c1, c2);
        }

        // Where a line piece enters a capsule. enter is in meters from the start.
        public static bool HitCapsule(Vector3 from, Vector3 dir, float length, Vector3 a, Vector3 b, float radius, out float enter, out Vector3 point, out Vector3 normal)
        {
            float d = SegmentSegment(from, Along(from, dir, length), a, b, out float s, out Vector3 onLine, out Vector3 onBone);
            enter = 0f; point = onLine; normal = Mul(dir, -1f);
            if (d > radius) return false;

            // Good enough for a body: step back from the closest point to the surface.
            enter = MathF.Max(0f, s * length - MathF.Sqrt(radius * radius - d * d));
            point = Along(from, dir, enter);
            normal = Norm(Sub(point, onBone));
            return true;
        }

        // Turning by some degrees around an axis.
        public static Quaternion Turn(Vector3 axis, float degrees)
        {
            float h = degrees * 0.00872665f, s = MathF.Sin(h);
            Quaternion q = default; q.x = axis.x * s; q.y = axis.y * s; q.z = axis.z * s; q.w = MathF.Cos(h);
            return q;
        }

        public static Quaternion Mul(Quaternion a, Quaternion b)
        {
            Quaternion q = default;
            q.x = a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y;
            q.y = a.w * b.y + a.y * b.w + a.z * b.x - a.x * b.z;
            q.z = a.w * b.z + a.z * b.w + a.x * b.y - a.y * b.x;
            q.w = a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z;
            return q;
        }

        public static Vector3 Rotate(Quaternion q, Vector3 v)
        {
            Vector3 u = V(q.x, q.y, q.z), t = Mul(Cross(u, v), 2f);
            return Add(Along(v, t, q.w), Cross(u, t));
        }

        public static bool Same(Quaternion a, Quaternion b) => MathF.Abs(a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w) > 0.999999f;

        public static bool Alive(UnityEngine.Object o) => o is not null && o.m_CachedPtr != IntPtr.Zero;
    }
}
