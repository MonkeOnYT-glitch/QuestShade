#nullable disable
using System;
using System.Collections.Generic;
using BoneLib;
using Il2CppSLZ.Marrow;
using Il2CppSLZ.Marrow.Interaction;
using Timeline.WorldRecording;
using Timeline.WorldRecording.Recorders;
using Timeline.WorldRecording.Utils;
using UnityEngine;

namespace TimelineGore
{
    internal static class Shooting
    {
        private const float Range = 150f;
        private static readonly System.Random _random = new System.Random();

        // When you shoot while recording, that shot was already worked out against these actors. The recorded gun must not hit them a second time.
        private static readonly Dictionary<GunRecorder, HashSet<RigmanagerRecorder>> _alreadyShotAt = new Dictionary<GunRecorder, HashSet<RigmanagerRecorder>>();

        public static void Forget() => _alreadyShotAt.Clear();

        public static void OnPlayerShot(Gun gun)
        {
            if (!Settings.Enabled || Stage.Actors.Count == 0 || !Geo.Alive(gun)) return;

            if (WorldPlayer.recording && Settings.KeepHits &&
                RecordingUtils.GetMarrowEntityRecorderFromGameObject<MarrowEntityRecorder>(gun.gameObject) is GunRecorder rec && rec.recording)
            {
                if (!_alreadyShotAt.TryGetValue(rec, out var seen)) _alreadyShotAt[rec] = seen = new HashSet<RigmanagerRecorder>();
                foreach (var a in Stage.Actors) seen.Add(a.Rec);
            }

            Fire(gun, null, null, true);
        }

        public static void OnRecordedShot(GunRecorder rec)
        {
            if (!Settings.Enabled || !Settings.ActorsShoot || Stage.Actors.Count == 0 || rec.released || !Geo.Alive(rec.playbackGun)) return;
            _alreadyShotAt.TryGetValue(rec, out var skip);
            Fire(rec.playbackGun, rec.lastRigmanagerRecorderParent, skip, false);
        }

        private static void Fire(Gun gun, RigmanagerRecorder shooter, HashSet<RigmanagerRecorder> skip, bool remember)
        {
            long since = Cost.Start;
            try { Bullets(gun, shooter, skip, remember); } finally { Cost.Shot(since); Cost.Add(Cost.Shots, since); }
        }

        private static readonly HashSet<int> _seen = new HashSet<int>();

        // How hard it hits compared to a pistol: bigger guns push further. Pellets already add up.
        private static float Power(float mass, float speed, int pellets)
        {
            float grams = mass < 0.2f ? mass * 1000f : mass, momentum = grams * speed / 1000f;
            float power = pellets > 1 || !(momentum > 0.3f && momentum < 200f) ? 1f : Math.Clamp(0.45f + momentum * 0.19f, 0.8f, 4f);
            if (_seen.Add(HashCode.Combine(mass, speed, pellets))) Mod.Log.Msg($"Bullet: mass {mass}, speed {speed}, count {pellets}, push {power:0.00}");
            return power;
        }

        // Read once when it is picked up, the first time is slow.
        public static void Look(GameObject held)
        {
            var gun = held.GetComponentInParent<Gun>();
            if (!Geo.Alive(gun)) return;
            var projectile = gun.defaultCartridge?.projectile;
            if (Geo.Alive(projectile)) Power(projectile.mass, projectile.startVelocity, Math.Clamp(projectile.count, 1, 10));
            var at = gun.firePointTransform; if (Geo.Alive(at)) { _ = at.position; _ = at.forward; }
        }

        private static void Bullets(Gun gun, RigmanagerRecorder shooter, HashSet<RigmanagerRecorder> skip, bool remember)
        {
            Transform muzzle = gun.firePointTransform;
            if (!Geo.Alive(muzzle)) muzzle = gun.transform;

            Vector3 from = muzzle.position, forward = muzzle.forward;
            int pellets = 1; float spread = 0f, power = 1f;

            var projectile = gun.defaultCartridge?.projectile;
            if (Geo.Alive(projectile))
            {
                pellets = Math.Clamp(projectile.count, 1, 10);
                power = Power(projectile.mass, projectile.startVelocity, pellets);
                if (pellets > 1) spread = Math.Clamp(projectile.angle, 1f, 15f) * MathF.PI / 180f;
            }

            Cost.Mark("gun");
            foreach (var a in Stage.Actors) a.Sample();
            Cost.Mark("actors");

            for (int p = 0; p < pellets; p++)
            {
                Vector3 dir = forward;
                if (spread > 0f)
                {
                    Vector3 side = Geo.AnyPerpendicular(forward), up = Geo.Cross(forward, side);
                    double turn = _random.NextDouble() * Math.PI * 2.0; float off = MathF.Sqrt((float)_random.NextDouble()) * spread;
                    dir = Geo.Norm(Geo.Along(Geo.Along(forward, side, MathF.Cos((float)turn) * off), up, MathF.Sin((float)turn) * off));
                }

                Actor victim = null; int zone = -1; float best = Range; Vector3 point = default, normal = default;
                foreach (var a in Stage.Actors)
                {
                    if (ReferenceEquals(a.Rec, shooter) || (skip != null && skip.Contains(a.Rec))) continue;
                    if (a.Raycast(from, dir, best, out int z, out float d, out var hp, out var hn)) { victim = a; zone = z; best = d; point = hp; normal = hn; }
                }
                Cost.Mark("aim");
                if (victim == null) continue;

                // Walls stop bullets. Loose things don't, or your own gun would block its shots.
                if (best > 0.3f && Physics.Raycast(Geo.Along(from, dir, 0.1f), dir, out var wall, best - 0.2f, Effects.WorldMask, QueryTriggerInteraction.Ignore) && !Geo.Alive(wall.rigidbody)) continue;

                victim.Take(zone, point, dir, normal, pellets > 1 ? HitKind.Pellet : HitKind.Bullet, 1f, remember, power);
            }
        }
    }

    // Punches, and swings of whatever you hold.
    internal static class Swinging
    {
        private sealed class Side
        {
            public Vector3 LastHand, LastTip; public bool Known;
            public float NextHit;
            public IntPtr Held; public Rigidbody Body; public bool Blade;
        }

        private static readonly Side _left = new Side(), _right = new Side();
        private static Vector3 _lastHead;

        public static void Tick()
        {
            float dt = Time.deltaTime;
            var head = Player.Head;
            if (dt <= 0f || !Geo.Alive(head)) return;

            // Walking and riding are not swinging.
            Vector3 headNow = head.position, walk = Geo.Sub(headNow, _lastHead);
            _lastHead = headNow;

            Move(_left, Player.LeftHand, walk, dt);
            Move(_right, Player.RightHand, walk, dt);
        }

        private static void Move(Side s, Hand hand, Vector3 walk, float dt)
        {
            if (!Geo.Alive(hand)) { s.Known = false; return; }

            Vector3 at = hand.transform.position, tip = at;
            GameObject held = hand.m_CurrentAttachedGO;
            IntPtr id = Geo.Alive(held) ? held.Pointer : IntPtr.Zero;

            if (id != s.Held)
            {
                s.Held = id; s.Body = null; s.Blade = false; s.Known = false;
                if (id != IntPtr.Zero)
                {
                    Mod.Try("looking at a gun", () => Shooting.Look(held));
                    s.Body = held.GetComponentInParent<Rigidbody>();
                    var entity = held.GetComponentInParent<MarrowEntity>();
                    s.Blade = Geo.Alive(entity) && Geo.Alive(entity.GetComponentInChildren<StabSlash>());
                    if (Geo.Alive(s.Body) && s.Body.isKinematic) s.Body = null; // holding on to the level
                }
            }

            bool weapon = Geo.Alive(s.Body);
            if (weapon)
            {
                // The far end is about as far past the middle as the hand is before it.
                Vector3 toMiddle = Geo.Sub(s.Body.worldCenterOfMass, at);
                float reach = MathF.Min(Geo.Len(toMiddle) * 2.3f, 1.3f);
                tip = Geo.Along(at, Geo.Norm(toMiddle), reach);
            }

            Vector3 lastTip = s.LastTip; bool known = s.Known;
            s.LastTip = tip; s.LastHand = at; s.Known = true;
            if (!known || Time.time < s.NextHit) return;

            Vector3 move = Geo.Sub(Geo.Sub(tip, lastTip), walk);
            float speed = Geo.Len(move) / dt;
            float needed = weapon ? (s.Blade ? 2.5f : 3f) : 3f;
            if (speed < needed || speed > 60f) return; // that fast is a teleport

            Vector3 dir = Geo.Norm(move);
            foreach (var a in Stage.Actors)
            {
                if (!a.Near(tip, 1.6f)) continue;
                a.Sample();
                if (!a.Touch(at, tip, weapon ? 0.05f : 0.07f, out int zone, out var point, out var normal)) continue;

                s.NextHit = Time.time + 0.35f;
                var kind = !weapon ? HitKind.Fist : s.Blade ? HitKind.Blade : HitKind.Blunt;
                a.Take(zone, point, dir, normal, kind, Math.Clamp(speed / 6f, 0.5f, 2f), true);
                break;
            }
        }
    }
}
