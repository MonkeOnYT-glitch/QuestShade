using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using UnityEngine;

namespace QuestShade
{
    // Makes the "Fluid Lab" mod (by Lakatrazz, MIT) light in levels with a lot of loose things.
    // It asks the game about every single object of the level in every round of physics, and only then looks whether that object is in water. In big maps
    // that is hundreds of objects and several ms for every picture, also where there is no water at all. Its list of objects is public, so everything that is
    // dry waits outside that list here, and goes back in as soon as it touches water. Floating, splashing and swimming work exactly like before.
    internal static class DryBodies
    {
        private interface IWork { void Step(); string Now(); bool Many { get; } }
        private static IWork _work; private static bool _dead; private static int _tries, _wait; private static float _tell; private static bool _told;
        public static bool Off; // tests

        // Once in every round of physics
        public static void Fixed()
        {
            if (_dead) return; if (Off) { (_work as IDisposable)?.Dispose(); return; }
            try
            {
                if (_work == null) { if (_wait-- > 0) return; _wait = 200; if (_tries++ > 20 || !Find()) return; }
                _work.Step();
                if (!_told && _work.Many && Time.unscaledTime > _tell) { if (_tell == 0f) _tell = Time.unscaledTime + 20f; else { _told = true; Mod.Log.Msg("Fluid Lab: " + _work.Now()); } }
            }
            catch (Exception e) { _dead = true; Mod.Log.Warning("Fluid Lab: left alone (" + e.Message + ")"); try { (_work as IDisposable)?.Dispose(); } catch { } }
        }

        private static bool Find()
        {
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (a.GetName().Name != "FluidLab") continue;
                var body = a.GetType("FluidLab.VoxelBody"); var all = a.GetType("FluidLab.VoxelBodyManager")?.GetProperty("VoxelBodies", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
                var wet = body?.GetField("_submergedLiquid", BindingFlags.NonPublic | BindingFlags.Instance);
                if (body == null || all == null || wet == null || all.GetType() != typeof(HashSet<>).MakeGenericType(body)) { _dead = true; Mod.Log.Msg("Fluid Lab: another version than I know, left alone"); return false; }
                _work = (IWork)Activator.CreateInstance(typeof(Work<>).MakeGenericType(body), all, wet); return true;
            }
            return false;
        }

        private sealed class Work<T> : IWork, IDisposable where T : MonoBehaviour
        {
            private readonly HashSet<T> _its, _known = new HashSet<T>(); private readonly List<T> _dry = new List<T>(), _move = new List<T>(); private readonly Func<T, object> _wet; private int _look, _back, _part;

            public Work(object its, FieldInfo wet)
            {
                _its = (HashSet<T>)its;
                try
                {
                    var m = new DynamicMethod("QS_Wet", typeof(object), new[] { typeof(T) }, typeof(T), true); var g = m.GetILGenerator();
                    g.Emit(OpCodes.Ldarg_0); g.Emit(OpCodes.Ldfld, wet); g.Emit(OpCodes.Ret); _wet = (Func<T, object>)m.CreateDelegate(typeof(Func<T, object>));
                }
                catch { _wet = x => wet.GetValue(x); }
            }

            public bool Many => _dry.Count > 60;
            public string Now() => $"{_dry.Count} dry objects wait outside its list, {_its.Count} in it, {_back} went into water so far";

            public void Step()
            {
                // back in: touched water. A quarter of them every round, so each one gets asked about 20 times a second
                _part = (_part + 1) & 3; if (_part >= _dry.Count) _part = 0;
                for (int i = _dry.Count - 1 - _part; i >= 0; i -= 4)
                {
                    var x = _dry[i]; if (_wet(x) == null) continue;
                    if (x.Pointer == IntPtr.Zero || !x.isActiveAndEnabled) continue; // it only looks after the ones that are switched on, too
                    Drop(i); _its.Add(x); _back++;
                }
                // out: dry (a new object, or one that left the water)
                if (_its.Count > 0)
                {
                    foreach (var x in _its) if (_wet(x) == null) _move.Add(x);
                    foreach (var x in _move) { _its.Remove(x); if (_known.Add(x)) _dry.Add(x); }
                    _move.Clear();
                }
                // forget the ones the game has thrown away, a few at a time
                for (int n = 0; n < 4 && _dry.Count > 0; n++) { if (_look >= _dry.Count) _look = 0; if (_dry[_look] == null) Drop(_look); else _look++; }
            }

            private void Drop(int i) { _known.Remove(_dry[i]); int last = _dry.Count - 1; _dry[i] = _dry[last]; _dry.RemoveAt(last); }

            // Something went wrong: everything back to where it was
            public void Dispose() { foreach (var x in _dry) if (x != null && x.isActiveAndEnabled) _its.Add(x); _dry.Clear(); _known.Clear(); }
        }
    }
}
