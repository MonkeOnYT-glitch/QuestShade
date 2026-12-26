using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppSLZ.Data;
using Il2CppSLZ.Marrow;
using UnityEngine;

namespace QuestShadeExtras
{
    // What sprays out of a Nullbody when you hit it, in the colour you gave them. They don't use blood: each kind has its own surface
    // (Zapper: orange, green for agents, purple for corrupted ones) and all of them share one spark effect that the game tints with the
    // surface's colour. So that colour is changed, and nobody else's blood. One spark fades to orange and red by itself, that fade is made neutral.
    internal static class NullZap
    {
        private static readonly Dictionary<IntPtr, (SurfaceData Sd, Color Was)> _surfaces = new Dictionary<IntPtr, (SurfaceData, Color)>();
        private static readonly Dictionary<IntPtr, ParticleSystem> _sparks = new Dictionary<IntPtr, ParticleSystem>();
        private static bool _broken, _logged;

        // Particles can't be brighter than 1: the strongest part of the colour gets 1, so the shade stays right.
        private static Color Tint(Color c) { float m = Mathf.Max(c.r, Mathf.Max(c.g, c.b)); float k = m > 0.02f ? 1f / m : 1f; return new Color(c.r * k, c.g * k, c.b * k, 1f); }

        // True once there's nothing left to do for this one. The game loads surfaces and effects a moment after the Nullbody.
        public static bool Apply(Transform npc, Color color)
        {
            if (_broken || npc == null) return true;
            try { return Surface(npc, color); }
            catch (Exception e) { _broken = true; Mod.Log.Warning("Nullbody sparks: " + e.Message); return true; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool Surface(Transform npc, Color color)
        {
            var ip = npc.GetComponentInChildren<ImpactProperties>(true); if (ip == null) return true;
            var sd = ip.surfaceData; if (sd == null) sd = ip._cachedSurfaceData;
            if (sd == null) return false;
            if (!sd.name.StartsWith("Zapper", StringComparison.Ordinal)) return true; // bleeds like people do: that blood is shared, leave it
            if (!_surfaces.ContainsKey(sd.Pointer))
            {
                _surfaces[sd.Pointer] = (sd, sd.ParicleColorTint);
                sd.ParicleColorTint = Tint(color);
                if (!_logged) { _logged = true; Mod.Log.Msg($"Nullbody sparks: '{sd.name}' is {Config.Hex(color)} now"); }
            }
            return Fade(sd);
        }

        // The effect's original: every one spawned from now on is a copy of it.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool Fade(SurfaceData sd)
        {
            var crate = sd.impactEffectSpawnable?.crateRef?.Crate; if (crate == null) return true;
            var go = crate.MainGameObject?.Asset; if (go == null) return false;
            if (!go.name.StartsWith("Impact_Energy_Zap", StringComparison.Ordinal)) return true;
            foreach (var ps in go.GetComponentsInChildren<ParticleSystem>(true))
            {
                if (ps == null || ps.gameObject.name != "Ring Glower" || _sparks.ContainsKey(ps.Pointer)) continue;
                _sparks[ps.Pointer] = ps; Set(ps, false);
            }
            return true;
        }

        // The game has no way left to read a fade, only to set one. These are the effect's own numbers: white, orange, red, and it fades in and out.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Set(ParticleSystem ps, bool own)
        {
            var c = new Il2CppStructArray<GradientColorKey>(3); var a = new Il2CppStructArray<GradientAlphaKey>(4);
            c[0] = new GradientColorKey(Color.white, 0.043f); c[1] = new GradientColorKey(own ? new Color(0.858f, 0.503f, 0.182f) : new Color(0.86f, 0.86f, 0.86f), 0.319f); c[2] = new GradientColorKey(own ? new Color(1f, 0f, 0f) : new Color(0.7f, 0.7f, 0.7f), 1f);
            a[0] = new GradientAlphaKey(0f, 0f); a[1] = new GradientAlphaKey(1f, 0.03f); a[2] = new GradientAlphaKey(1f, 0.565f); a[3] = new GradientAlphaKey(0f, 1f);
            var g = new Gradient(); g.SetKeys(c, a);
            var life = ps.colorOverLifetime; life.color = new ParticleSystem.MinMaxGradient(g);
        }

        public static void Recolor(Color color) { if (!_broken) try { foreach (var s in _surfaces.Values) if (s.Sd != null) s.Sd.ParicleColorTint = Tint(color); } catch (Exception e) { _broken = true; Mod.Log.Warning("Nullbody sparks: " + e.Message); } }

        // After a level change: forget what the game unloaded.
        public static void Sweep()
        {
            var dead = new List<IntPtr>();
            foreach (var kv in _surfaces) if (kv.Value.Sd == null) dead.Add(kv.Key);
            foreach (var k in dead) _surfaces.Remove(k);
            dead.Clear();
            foreach (var kv in _sparks) if (kv.Value == null) dead.Add(kv.Key);
            foreach (var k in dead) _sparks.Remove(k);
        }

        public static void Restore()
        {
            foreach (var s in _surfaces.Values) try { if (s.Sd != null) s.Sd.ParicleColorTint = s.Was; } catch { }
            foreach (var p in _sparks.Values) try { if (p != null) Set(p, true); } catch { }
            _surfaces.Clear(); _sparks.Clear();
        }
    }
}
