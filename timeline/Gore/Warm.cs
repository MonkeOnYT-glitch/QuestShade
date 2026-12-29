#nullable disable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Timeline.WorldRecording;
using UnityEngine;

namespace TimelineGore
{
    // Everything the first shot needs, done in small bits right after a level loads instead of in the middle of a fight.
    internal static class Warm
    {
        private static List<MethodBase> _methods; private static int _next, _step = -1; private static bool _bodyDone;
        private static double _spent, _worst;

        public static void Start() => _step = 0;

        public static void Tick()
        {
            if (_step < 0) return;
            long since = Stopwatch.GetTimestamp();
            double Ms() => (Stopwatch.GetTimestamp() - since) * 1000.0 / Stopwatch.Frequency;
            switch (_step)
            {
                case 0: // code is translated the first time it runs, which is slow
                    _methods ??= Find();
                    while (_next < _methods.Count && Ms() < 1.5) { try { RuntimeHelpers.PrepareMethod(_methods[_next].MethodHandle); } catch (Exception) { } _next++; }
                    if (_next >= _methods.Count) _step++;
                    break;
                case 1: Mod.Try("preparing drops", Drops.Prepare); _step++; break;
                case 2: Mod.Try("preparing stains", () => Stains.Prepare(true)); _step++; break;
                case 3: Mod.Try("preparing stains", () => Stains.Prepare(false)); _step++; break;
                case 4: if (!_bodyDone) { _bodyDone = true; Mod.Try("preparing a body", Body); } _step++; break;
                case 5: Mod.Try("rehearsing blood", Blood); _step++; break;
                default:
                    _step = -1;
                    Mod.Log.Msg($"Prepared for the first shot: {_methods.Count} methods, {_spent:0} ms in total, longest {_worst:0.0} ms");
                    return;
            }
            double took = Ms(); _spent += took; if (took > _worst) _worst = took;
        }

        private static List<MethodBase> Find()
        {
            var all = new List<MethodBase>();
            const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            foreach (var t in typeof(Warm).Assembly.GetTypes())
            {
                if (t.Namespace != "TimelineGore" || t.ContainsGenericParameters) continue;
                foreach (var m in t.GetMethods(any)) if (!m.IsAbstract && !m.ContainsGenericParameters) all.Add(m);
                foreach (var c in t.GetConstructors(any)) if (!c.IsStatic) all.Add(c);
            }
            // What Timeline is asked to do when somebody dies.
            foreach (var t in new[] { typeof(Timeline.WorldRecording.Recorders.RigmanagerRecorder), typeof(Timeline.WorldRecording.Recorders.RigmanagerRecorder).GetField("rigmanagerExtrasTracker", any)?.FieldType })
                if (t != null) foreach (var m in t.GetMethods(any)) if (!m.IsAbstract && !m.ContainsGenericParameters && (m.Name is "SetVoiceMuted" or "SetStopped" || m.Name.StartsWith("UpdateActive"))) all.Add(m);
            return all;
        }

        // A shot far below the level: everything a real one does, gone before it is drawn.
        private static void Blood()
        {
            if (Stage.Actors.Count > 0 || !Art.Ready()) return; // too late, real blood may be flying
            Vector3 at = Geo.V(0f, -400f, 0f), up = Geo.V(0f, 1f, 0f), dir = Geo.V(0f, 0f, 1f);
            try
            {
                Effects.Hit(at, Geo.V(0f, 0f, -1f), at, dir, 0.5f, true);
                Stains.Landed(at, up, Geo.V(0f, -1f, 0f), 0.004f, 2f);
                Drops.Tick(0.011f); Stains.Tick(Time.time);
            }
            finally { Effects.Clear(); Guard.Pause(Guard.Drops, true); Guard.Pause(Guard.Stains, true); }
        }

        // A body far below the level, built and taken away again before physics gets to see it.
        private static void Body()
        {
            Vector3 P(float x, float y, float z) => Geo.V(x, y - 400f, z);
            var ends = new (Vector3 a, Vector3 b, int parent)[]
            {
                (P(0f, 0.95f, 0f), P(0f, 1.2f, 0f), -1), (P(0f, 1.2f, 0f), P(0f, 1.48f, 0f), 0), (P(0f, 1.58f, 0f), P(0f, 1.7f, 0f), 1),
                (P(-0.19f, 1.42f, 0f), P(-0.24f, 1.17f, 0f), 1), (P(-0.24f, 1.17f, 0f), P(-0.2f, 1f, 0.2f), 3), (P(0.19f, 1.42f, 0f), P(0.24f, 1.17f, 0f), 1), (P(0.24f, 1.17f, 0f), P(0.2f, 1f, 0.2f), 5),
                (P(-0.09f, 0.92f, 0f), P(-0.1f, 0.5f, 0.03f), 0), (P(-0.1f, 0.5f, 0.03f), P(-0.1f, 0.09f, 0f), 7), (P(0.09f, 0.92f, 0f), P(0.1f, 0.5f, 0.03f), 0), (P(0.1f, 0.5f, 0.03f), P(0.1f, 0.09f, 0f), 9)
            };
            var parts = new Ragdoll.Part[ends.Length]; var made = new List<GameObject>();
            try
            {
                for (int z = 0; z < parts.Length; z++)
                {
                    var go = new GameObject("GorePrepare"); made.Add(go);
                    go.transform.position = ends[z].a;
                    parts[z] = new Ragdoll.Part { Bone = go.transform, A = ends[z].a, B = ends[z].b, Radius = 0.06f, Mass = 5f, Parent = ends[z].parent, Exists = true };
                }
                var body = new Ragdoll(parts, 1.75f, 1f, 1, new Death { Zone = 1, Point = ends[1].b, Normal = Geo.V(0f, 0f, 1f), Dir = Geo.V(0f, 0f, -1f), Momentum = 6f, Height = 1.75f, Seed = 1 }) { Quiet = true };
                body.Tick(Time.time);
                for (int i = 0; i < 2; i++) body.FixedTick(0.02f);
                body.RemoveAll();
            }
            finally
            {
                Guard.Pause(Guard.Reflexes, true);
                foreach (var go in made) if (Geo.Alive(go)) UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }

    // Says in the log what was going on in a very long frame, and how much of it was this mod.
    internal static class LongFrames
    {
        private static int _collected; private static float _since; private static string _doing = "";
        public static long Ours;

        public static void Tick()
        {
            string doing = WorldPlayer.Instance == null ? "no scene" : WorldPlayer.recording ? "recording" : WorldPlayer.paused ? "paused" : WorldPlayer.playing ? "playing" : "scene stopped";
            float now = Time.unscaledTime, took = Time.unscaledDeltaTime; int collected = GC.CollectionCount(0);
            if (took > 0.12f)
                Mod.Log.Msg($"Long frame: {took * 1000f:0} ms, {Ours * 1000.0 / Stopwatch.Frequency:0.0} ms of it this mod; {(doing == _doing ? $"{doing} for {now - _since:0} s" : $"went from {_doing} to {doing}")}, {Stage.Actors.Count} actors, memory cleaned up {collected - _collected}x");
            if (doing != _doing) { _doing = doing; _since = now; }
            _collected = collected; Ours = 0;
        }
    }
}