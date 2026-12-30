using System;
using System.IO;
using Il2CppInterop.Runtime;
using Timeline.Logging;
using Timeline.Serialization;
using UnityEngine;

namespace Timeline.WorldRecording.StateCapturers
{
    // Playback moves about sixty bones per actor on every frame. Transform.SetPositionAndRotation goes through a general purpose
    // invoke that costs more than moving the bone, so this asks the game for the function behind it and calls that one.
    // It is tried on an object of its own first. If anything is off, everything goes the normal way.
    internal static unsafe class BoneMover
    {
        private static delegate* unmanaged[Cdecl]<IntPtr, Vector3*, Quaternion*, void> direct;
        private static int nativeOffset = -1;
        private static bool looked = false;

        public static void Set(Transform target, Vector3 position, Quaternion rotation)
        {
            if (direct == null)
            {
                target.SetPositionAndRotation(position, rotation);
                return;
            }

            // A destroyed transform would crash the game here.
            IntPtr pointer = target.Pointer;
            if (pointer != IntPtr.Zero && *(IntPtr*)(pointer + nativeOffset) != IntPtr.Zero)
            {
                direct(pointer, &position, &rotation);
            }
        }

        // The game's side of an object, zero when it was destroyed.
        public static IntPtr NativeObject(UnityEngine.Object target)
        {
            return nativeOffset > 0 ? *(IntPtr*)(target.Pointer + nativeOffset) : target.m_CachedPtr;
        }

        public static void Prepare()
        {
            if (looked)
            {
                return;
            }
            looked = true;

            // Still there when the game closed during the test: never try it again.
            string mark = Path.Combine(Path.GetDirectoryName(SaveManager.TIMELINE_SAVE_DIRECTORY), "bonemover-test.txt");
            GameObject test = null;
            bool keepMark = false;

            try
            {
                if (File.Exists(mark))
                {
                    keepMark = true;
                    TimelineLogger.Msg("Moving bones the normal way, the direct way closed the game before");
                    return;
                }
                File.WriteAllText(mark, "Delete this file to let Timeline try the faster way of moving bones again.");

                test = new GameObject("TIMELINE_TEST");
                Transform transform = test.transform;

                IntPtr field = IL2CPP.GetIl2CppField(Il2CppClassPointerStore<UnityEngine.Object>.NativeClassPtr, "m_CachedPtr");
                int offset = field == IntPtr.Zero ? 0 : (int)IL2CPP.il2cpp_field_get_offset(field);
                IntPtr function = IL2CPP.il2cpp_resolve_icall("UnityEngine.Transform::SetPositionAndRotation_Injected");

                if (offset < 8 || offset > 64 || function == IntPtr.Zero || *(IntPtr*)(transform.Pointer + offset) != transform.m_CachedPtr)
                {
                    TimelineLogger.Msg("Moving bones the normal way");
                    return;
                }

                Vector3 position = default;
                position.x = 1.5f;
                position.y = -2.25f;
                position.z = 3f;
                Quaternion rotation = default;
                rotation.y = 0.6f;
                rotation.w = 0.8f;

                var found = (delegate* unmanaged[Cdecl]<IntPtr, Vector3*, Quaternion*, void>)function;
                found(transform.Pointer, &position, &rotation);

                Vector3 nowAt = transform.position;
                Quaternion nowTurned = transform.rotation;

                bool works = FastMath.SqrDistance(nowAt, position) < 0.0001f
                    && Math.Abs(nowTurned.x) < 0.01f && Math.Abs(nowTurned.y - 0.6f) < 0.01f
                    && Math.Abs(nowTurned.z) < 0.01f && Math.Abs(nowTurned.w - 0.8f) < 0.01f;

                if (works)
                {
                    nativeOffset = offset;
                    direct = found;
                }

                TimelineLogger.Msg(works ? "Moving bones the direct way" : "Moving bones the normal way, the test did not match");
            }
            catch (Exception ex)
            {
                TimelineLogger.Msg("Moving bones the normal way: " + ex.Message);
            }
            finally
            {
                if (test)
                {
                    GameObject.Destroy(test);
                }

                try
                {
                    if (!keepMark)
                    {
                        File.Delete(mark);
                    }
                }
                catch (Exception)
                {
                }
            }
        }
    }
}