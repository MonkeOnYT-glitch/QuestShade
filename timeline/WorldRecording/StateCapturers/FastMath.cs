using System;
using UnityEngine;

namespace Timeline.WorldRecording.StateCapturers
{
    // The same math as Unity's, done here. Under Il2CppInterop every Vector3/Quaternion method and operator is a call into the game,
    // which is far slower than the math itself. Playback does this for every bone of every actor on every frame.
    internal static class FastMath
    {
        private static float Clamp01(float t)
        {
            return t < 0f ? 0f : (t > 1f ? 1f : t);
        }

        public static Vector3 One
        {
            get
            {
                Vector3 one = default;
                one.x = one.y = one.z = 1f;
                return one;
            }
        }

        public static Quaternion Multiply(Quaternion a, Quaternion b)
        {
            Quaternion o = default;
            o.x = a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y;
            o.y = a.w * b.y + a.y * b.w + a.z * b.x - a.x * b.z;
            o.z = a.w * b.z + a.z * b.w + a.x * b.y - a.y * b.x;
            o.w = a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z;
            return o;
        }

        public static float SqrDistance(Vector3 a, Vector3 b)
        {
            float x = a.x - b.x;
            float y = a.y - b.y;
            float z = a.z - b.z;
            return x * x + y * y + z * z;
        }

        public static Vector3 Lerp(Vector3 a, Vector3 b, float t)
        {
            t = Clamp01(t);

            a.x += (b.x - a.x) * t;
            a.y += (b.y - a.y) * t;
            a.z += (b.z - a.z) * t;
            return a;
        }

        public static Quaternion Lerp(Quaternion a, Quaternion b, float t)
        {
            t = Clamp01(t);

            // q and -q are the same rotation, take the short way around.
            float sign = a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w < 0f ? -1f : 1f;

            a.x += (b.x * sign - a.x) * t;
            a.y += (b.y * sign - a.y) * t;
            a.z += (b.z * sign - a.z) * t;
            a.w += (b.w * sign - a.w) * t;

            float length = MathF.Sqrt(a.x * a.x + a.y * a.y + a.z * a.z + a.w * a.w);
            if (length < 0.00001f)
            {
                return b;
            }

            a.x /= length;
            a.y /= length;
            a.z /= length;
            a.w /= length;
            return a;
        }

        // What "if (unityObject)" checks, without the call into the game.
        public static bool IsAlive(UnityEngine.Object target)
        {
            return target is not null && BoneMover.NativeObject(target) != IntPtr.Zero;
        }
    }
}