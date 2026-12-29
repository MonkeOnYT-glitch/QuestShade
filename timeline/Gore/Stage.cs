#nullable disable
using System;
using System.Collections.Generic;
using Timeline.WorldRecording;
using Timeline.WorldRecording.Recorders;
using UnityEngine;

namespace TimelineGore
{
    internal enum HitKind { Bullet, Pellet, Blade, Blunt, Fist }

    // A hit that happened, stored relative to the bone so it lands in the same spot when the scene is played again.
    internal sealed class Hit
    {
        public RigmanagerRecorder Victim;
        public int Zone;
        public Vector3 LocalPoint, LocalDir, LocalNormal;
        public HitKind Kind;
        public float Strength, Time, Power;
        public int AppliedIn; // the run of the scene it was last applied in
    }

    // Keeps track of the actors on stage and plays earlier hits back.
    internal static class Stage
    {
        public static readonly List<Actor> Actors = new List<Actor>();
        private static readonly List<Hit> _hits = new List<Hit>();
        private static int _run = 1;
        private static float _lastHead, _nextLook; private static bool _wasOn;
        private static WorldPlayer _player;

        public static void Tick()
        {
            var player = WorldPlayer.Instance;
            bool on = player != null && (WorldPlayer.playing || WorldPlayer.paused);

            if (!on || !ReferenceEquals(player, _player))
            {
                if (Actors.Count > 0) ResetActors(); // the blood stays when a scene ends
                if (!ReferenceEquals(player, _player)) { _hits.Clear(); Shooting.Forget(); }
                _player = player; _lastHead = 0f; _nextLook = 0f; _wasOn = false;
                Effects.Tick();
                return;
            }

            // A new take starts clean, because the hits of the last one come by again.
            if (!_wasOn) { _wasOn = true; if (Settings.KeepHits) Effects.Clear(); }

            float head = WorldPlayer.playHead;

            // Rewound or started again: everyone is healthy until their hits come by again.
            if (head < _lastHead - 0.05f) { ResetActors(); if (Settings.KeepHits) Effects.Clear(); _nextLook = 0f; }
            _lastHead = head;

            float now = Time.time;
            if (now >= _nextLook) { _nextLook = now + 0.25f; Look(player); if (Settings.ActorsShoot) LookAtGuns(player); }
            Work();

            if (Actors.Count > 0) Effects.Preload();
            long since = Cost.Start;
            for (int i = 0; i < Actors.Count; i++) Actors[i].Tick(now);
            Cost.Add(Cost.Actors, since);

            if (Settings.KeepHits && _hits.Count > 0) Replay(head);
            for (int i = 0; i < Actors.Count; i++) if (Actors[i].Prepare(now)) break; // one bit per frame
            if (Settings.Melee && Actors.Count > 0) Swinging.Tick();
            Effects.Tick();
        }

        // One hit is a lot of work: drops, splatters, wounds. Spread over the next few frames nobody sees the difference, and no frame gets long.
        private static readonly Queue<(string what, Action work)> _soon = new Queue<(string, Action)>();
        public static void Soon(string what, Action work) => _soon.Enqueue((what, work));

        private static void Work()
        {
            if (_soon.Count == 0) return;
            long since = Cost.Start; double ms = 1000.0 / System.Diagnostics.Stopwatch.Frequency; string last;
            do { var (what, work) = _soon.Dequeue(); last = what; Mod.Try(what, work); }
            while (_soon.Count > 0 && (_soon.Count > 40 || (Cost.Start - since) * ms < 1.5));
            double took = (Cost.Start - since) * ms;
            if (took > 10) Mod.Log.Msg($"Slow {last}: {took:0.0} ms");
            Cost.Add(Cost.Shots, since);
        }

        // The first look at a gun is slow, so it happens before it fires.
        private static readonly HashSet<GunRecorder> _known = new HashSet<GunRecorder>();
        private static void LookAtGuns(WorldPlayer player)
        {
            long since = Cost.Start; double ms = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            foreach (var r in player.playbackRecorders)
            {
                if (r is not GunRecorder gun || !gun.initialized || _known.Contains(gun) || !Geo.Alive(gun.playbackGun)) continue;
                _known.Add(gun);
                Mod.Try("looking at a gun", () => Shooting.Look(gun.playbackGun.gameObject));
                if ((Cost.Start - since) * ms > 2) return; // the others next time
            }
        }

        public static void LateTick() { float now = Time.time; for (int i = 0; i < Actors.Count; i++) Actors[i].LateTick(now); }

        // Reactions cost a little every physics step, so only a few bodies have them at a time.
        public static bool MayReact(Actor newest)
        {
            int n = 0;
            foreach (var a in Actors) if (a != newest && a.Reacting) n++;
            return n < 4;
        }

        public static void FixedTick()
        {
            long since = Cost.Start; float dt = Time.fixedDeltaTime;
            for (int i = 0; i < Actors.Count; i++) if (Actors[i].Reacting || Actors[i].RagdollMoving) Actors[i].FixedTick(dt);
            Cost.Add(Cost.Reactions, since);
        }

        private static void Look(WorldPlayer player)
        {
            for (int i = Actors.Count - 1; i >= 0; i--)
            {
                var a = Actors[i];
                if (a.StillThere && player.playbackRecorders.Contains(a.Rec)) continue;
                a.Reset();
                Actors.RemoveAt(i);
            }

            foreach (var r in player.playbackRecorders)
            {
                if (r is not RigmanagerRecorder rig || !rig.initialized || rig.hidden || !Geo.Alive(rig.currentPlaybackAvatar)) continue;
                if (Find(rig) == null) Actors.Add(new Actor(rig));
            }
        }

        private static Actor Find(RigmanagerRecorder rec)
        {
            foreach (var a in Actors) if (ReferenceEquals(a.Rec, rec)) return a;
            return null;
        }

        public static void Remember(Hit hit)
        {
            if (!Settings.KeepHits) return;
            hit.Time = WorldPlayer.playHead;
            hit.AppliedIn = _run;
            _hits.Add(hit);
        }

        private static void Replay(float head)
        {
            for (int i = 0; i < _hits.Count; i++)
            {
                var h = _hits[i];
                if (h.AppliedIn == _run || h.Time > head) continue;
                var actor = Find(h.Victim);
                if (actor == null) continue; // still loading
                h.AppliedIn = _run;
                actor.Replay(h, head - h.Time > 0.5f);
            }
        }

        public static void ResetAll() { ResetActors(); Effects.Clear(); }

        private static void ResetActors()
        {
            foreach (var a in Actors) Mod.Try("reset", a.Reset);
            Actors.Clear(); _soon.Clear(); _known.Clear();
            _run++;
        }

        public static void ClearHits()
        {
            _hits.Clear();
            ResetAll(); Falls.ForgetAll();
            _nextLook = 0f;
        }

        // The level is gone and everything in it with it.
        public static void Forget()
        {
            foreach (var a in Actors) a.LetGo();
            Actors.Clear(); _soon.Clear(); _known.Clear(); _hits.Clear(); Shooting.Forget();
            _run++;
        }

        // Only a few ragdolls move at once, the oldest one settles early.
        public static void LimitRagdolls(Actor newest)
        {
            const int most = 5;
            int moving = 0; Actor oldest = null;
            foreach (var a in Actors)
            {
                if (!a.RagdollMoving || a == newest) continue;
                moving++;
                if (oldest == null || a.DiedAt < oldest.DiedAt) oldest = a;
            }
            if (moving >= most) oldest?.Settle();
        }
    }
}
