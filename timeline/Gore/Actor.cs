#nullable disable
using System;
using System.Collections.Generic;
using Il2CppSLZ.Marrow.Interaction;
using Timeline.WorldRecording;
using Timeline.WorldRecording.Recorders;
using UnityEngine;

namespace TimelineGore
{
    // One recorded actor: where it can be hit, how hurt it is, and its ragdoll once it dies.
    internal sealed class Actor
    {
        private struct ZoneInfo
        {
            public HumanBodyBones From, To; public float Radius, Mass, Damage; public int Parent;
            public ZoneInfo(HumanBodyBones from, HumanBodyBones to, float radius, float mass, float damage, int parent) { From = from; To = to; Radius = radius; Mass = mass; Damage = damage; Parent = parent; }
        }

        // Every zone is a capsule between two bones, and becomes one ragdoll part. Radius is a part of the actor's height.
        private static readonly ZoneInfo[] Zones =
        {
            new ZoneInfo(HumanBodyBones.Hips, HumanBodyBones.Chest, 0.075f, 14f, 34f, -1),
            new ZoneInfo(HumanBodyBones.Chest, HumanBodyBones.Neck, 0.08f, 16f, 40f, 0),
            new ZoneInfo(HumanBodyBones.Head, HumanBodyBones.LastBone, 0.06f, 5f, 100f, 1),
            new ZoneInfo(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, 0.03f, 2.5f, 20f, 1),
            new ZoneInfo(HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, 0.027f, 2f, 15f, 3),
            new ZoneInfo(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, 0.03f, 2.5f, 20f, 1),
            new ZoneInfo(HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, 0.027f, 2f, 15f, 5),
            new ZoneInfo(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, 0.045f, 7f, 20f, 0),
            new ZoneInfo(HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, 0.035f, 4f, 15f, 7),
            new ZoneInfo(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, 0.045f, 7f, 20f, 0),
            new ZoneInfo(HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, 0.035f, 4f, 15f, 9),
        };
        private const int Pelvis = 0, Chest = 1, Head = 2, FirstLeg = 7;

        public readonly RigmanagerRecorder Rec;
        public float DiedAt;
        public bool Dead { get; private set; }
        public bool RagdollMoving => Dead && _ragdoll != null && !_ragdoll.Settled;

        private readonly Il2CppSLZ.VRMK.Avatar _avatar;
        private readonly float _height;
        private float _health = Settings.Health;

        private readonly Transform[] _bone = new Transform[Zones.Length], _end = new Transform[Zones.Length];
        private readonly Vector3[] _a = new Vector3[Zones.Length], _b = new Vector3[Zones.Length];
        private Transform _neck;

        private Skin _skin; private bool _rebuilt, _rehearsed; private int _life; // goes up when it is healed
        private readonly List<GameObject> _wounds = new List<GameObject>(); private readonly List<Mesh> _woundShapes = new List<Mesh>();
        private readonly List<MarrowEntityRecorder> _dropped = new List<MarrowEntityRecorder>();

        private Ragdoll _ragdoll;
        private int _diedFrame;
        private bool _falling, _headshot, _neckshot, _pooled; private Vector3 _killPoint, _killNormal; private Vector3[] _before; // where the body was one frame before it falls
        private (int zone, Vector3 point, Vector3 dir, float momentum)? _push;

        private readonly List<Bleeding> _bleeding = new List<Bleeding>();
        private int _killedAt = -1;

        private struct Flinch { public Transform Bone; public Quaternion Rest, Written; public bool Touched; public Vector3 Axis; public float Start, Angle; }
        private readonly List<Flinch> _flinches = new List<Flinch>();
        public bool StillThere => Geo.Alive(_avatar) && Geo.Alive(Rec.currentPlaybackAvatar) && Rec.currentPlaybackAvatar.Pointer == _avatar.Pointer && !Rec.hidden;

        public Actor(RigmanagerRecorder rec)
        {
            Rec = rec;
            _avatar = rec.currentPlaybackAvatar;
            _neck = Bone(HumanBodyBones.Neck);

            for (int z = 0; z < Zones.Length; z++)
            {
                _bone[z] = Bone(Zones[z].From);
                if (z == Chest && _bone[z] == null) _bone[z] = Bone(HumanBodyBones.Spine);
                _end[z] = z == Head ? null : Bone(Zones[z].To);
            }
            if (_end[Pelvis] == null) _end[Pelvis] = _bone[Chest] ?? _bone[Head];
            if (_end[Chest] == null) _end[Chest] = _bone[Head];

            float h = _avatar.height;
            _height = h > 0.2f && h < 30f ? h : 1.75f;
        }

        // Timeline already looked up every bone, so this doesn't call into the game.
        private Transform Bone(HumanBodyBones bone) =>
            Rec.avatarTransformCapturers.TryGetValue(bone, out var c) && Geo.Alive(c.targetTransform) ? c.targetTransform : null;

        private bool Has(int z) => Geo.Alive(_bone[z]) && (z == Head || Geo.Alive(_end[z]));

        // ---- where it can be hit

        public void Sample()
        {
            for (int z = 0; z < Zones.Length; z++)
            {
                if (!Has(z)) continue;
                _a[z] = _bone[z].position;
                if (z != Head) { _b[z] = _end[z].position; continue; }
                Vector3 up = Geo.Alive(_neck) ? Geo.Norm(Geo.Sub(_a[z], _neck.position)) : Geo.V(0f, 1f, 0f);
                _b[z] = Geo.Along(_a[z], up, _height * 0.07f);
            }
        }

        public bool Near(Vector3 point, float reach) => Geo.Alive(_bone[Pelvis]) && Geo.Dist(_bone[Pelvis].position, point) < reach * MathF.Max(1f, _height / 1.75f);

        public bool Raycast(Vector3 from, Vector3 dir, float length, out int zone, out float distance, out Vector3 point, out Vector3 normal)
        {
            zone = -1; distance = length; point = default; normal = default;
            for (int z = 0; z < Zones.Length; z++)
            {
                if (!Has(z) || !Geo.HitCapsule(from, dir, length, _a[z], _b[z], Zones[z].Radius * _height, out float d, out var p, out var n) || d >= distance) continue;
                zone = z; distance = d; point = p; normal = n;
            }
            return zone >= 0;
        }

        public bool Touch(Vector3 from, Vector3 to, float thickness, out int zone, out Vector3 point, out Vector3 normal)
        {
            zone = -1; point = default; normal = default; float best = 0f;
            for (int z = 0; z < Zones.Length; z++)
            {
                if (!Has(z)) continue;
                float radius = Zones[z].Radius * _height;
                float into = radius + thickness - Geo.SegmentSegment(from, to, _a[z], _b[z], out _, out var mine, out var bone);
                if (into <= best) continue;
                best = into; zone = z; normal = Geo.Norm(Geo.Sub(mine, bone)); point = Geo.Along(bone, normal, radius);
            }
            return zone >= 0;
        }

        // ---- getting hurt

        public void Take(int zone, Vector3 point, Vector3 dir, Vector3 normal, HitKind kind, float strength, bool remember, float power = 1f)
        {
            if (remember)
            {
                var b = _bone[zone];
                Stage.Remember(new Hit { Victim = Rec, Zone = zone, Kind = kind, Strength = strength, Power = power, LocalPoint = b.InverseTransformPoint(point), LocalDir = b.InverseTransformDirection(dir), LocalNormal = b.InverseTransformDirection(normal) });
            }
            Apply(zone, point, dir, normal, kind, strength, power, false, remember);
        }

        public void Replay(Hit h, bool quiet)
        {
            if (!Has(h.Zone)) return;
            var b = _bone[h.Zone];
            Sample();
            Apply(h.Zone, b.TransformPoint(h.LocalPoint), b.TransformDirection(h.LocalDir), b.TransformDirection(h.LocalNormal), h.Kind, h.Strength, h.Power, quiet, false);
        }

        private float Scale => _height / 1.75f;

        private void Apply(int zone, Vector3 point, Vector3 dir, Vector3 normal, HitKind kind, float strength, float power, bool quiet, bool live)
        {
            bool bleeds = kind != HitKind.Fist && (kind != HitKind.Blunt || zone == Head);
            bool through = kind == HitKind.Bullet || (kind == HitKind.Pellet && Effects.R(0f, 1f) < 0.35f);
            Vector3 exit = Exit(zone, point, dir);
            bool neck = Neck(zone, point, dir, out var throat) && bleeds;
            if (neck) { point = Geo.Along(throat, dir, -0.03f * _height); exit = Geo.Along(throat, dir, 0.03f * _height); normal = Geo.Mul(dir, -1f); }
            if (bleeds && Settings.Blood && !quiet)
            {
                Vector3 p = point, n = normal, e = exit;
                Stage.Soon("blood", () =>
                {
                    if (kind == HitKind.Blade || kind == HitKind.Blunt) Effects.Swing(p, n, dir, kind == HitKind.Blade);
                    else Effects.Hit(p, n, e, dir, (kind == HitKind.Pellet ? 0.55f : 1.53f) * MathF.Sqrt(Settings.Amount), through);
                });
            }
            Cost.Mark("blood");
            if (bleeds && quiet && Settings.Wounds) AddWound(zone, neck, point, exit, dir, normal, kind, through, true);
            if (bleeds && !quiet)
            {
                // A frame or two later the body has moved a bit, so the places are remembered on the bone.
                var on = neck ? _neck : _bone[zone]; int life = _life;
                Vector3 p = on.InverseTransformPoint(point), e = on.InverseTransformPoint(exit), d = on.InverseTransformDirection(dir), n = on.InverseTransformDirection(normal);
                Stage.Soon("wound", () =>
                {
                    if (life != _life || !StillThere || !Geo.Alive(on)) return;
                    Vector3 at = on.TransformPoint(p), outAt = on.TransformPoint(e), way = on.TransformDirection(d), up = on.TransformDirection(n);
                    if (Settings.Wounds) AddWound(zone, neck, at, outAt, way, up, kind, through, false);
                    if (Settings.Blood) Bleed(zone, neck, at, outAt, way, up, kind, through);
                });
            }

            Cost.Mark("wound");
            // Momentum in kg m/s. A pistol bullet has about 3, a rifle about 5: people drop, they don't fly.
            float damage = Zones[zone].Damage * strength, push = 6f * power;
            switch (kind)
            {
                case HitKind.Pellet: damage *= 0.45f; push = 3.5f; break;
                case HitKind.Blade: damage *= 0.8f; push = 7f; break;
                case HitKind.Blunt: damage *= 0.6f; push = 16f * strength; break;
                case HitKind.Fist: damage *= 0.25f; push = 11f * strength; break;
            }

            _health -= damage; _hurt = true;
            if (_replaying)
            {
                // What the recording did to this body is part of the fall already. Only something new changes it.
                if (live) { GoLive(); _ragdoll?.Push(zone, point, dir, push); }
                Cost.Mark("body");
                return;
            }
            if (!Dead && _health <= 0f && (live || !TooEarly)) { _live = live; _quiet = quiet; _killedAt = neck ? Chest : zone; _neckshot = neck; _killPoint = point; _killNormal = normal; Die(zone == Head && !neck); }
            if (Dead) { if (_ragdoll != null) _ragdoll.Push(zone, point, dir, push); else _push = _push is (int z, Vector3 p, Vector3 d, float m) ? (z, p, d, m + push) : (zone, point, dir, push); } // every pellet counts
            else if (!quiet) AddFlinch(zone, point, dir, kind == HitKind.Pellet ? 4f : MathF.Min(6f + push * 0.4f, 14f));
            Cost.Mark("body");
        }

        // Did it go through the throat? The neck lies between two zones, so it is looked at by itself.
        private bool Neck(int zone, Vector3 point, Vector3 dir, out Vector3 throat)
        {
            throat = default;
            if ((zone != Head && zone != Chest) || !Has(Head) || !Geo.Alive(_neck)) return false;
            Vector3 low = _neck.position, high = _a[Head];
            low = Geo.Along(low, Geo.Sub(high, low), 0.25f);
            return Geo.SegmentSegment(point, Geo.Along(point, dir, _height * 0.2f), low, high, out _, out _, out throat) < _height * 0.032f;
        }

        private void Bleed(int zone, bool neck, Vector3 point, Vector3 exit, Vector3 dir, Vector3 normal, HitKind kind, bool through)
        {
            bool vital = neck || zone <= Head;
            float much = kind == HitKind.Pellet ? 0.35f : kind == HitKind.Blunt ? 0.4f : kind == HitKind.Blade ? 0.85f : 1f;
            float rate = (zone == Head && !neck ? 72f : vital ? 63f : 25f) * much * Settings.Amount, seconds = vital ? 40f : 22f;
            var bone = neck ? _neck : _bone[zone];

            // The artery is at the side of the neck.
            Vector3 outward = neck ? Geo.Norm(Geo.Along(normal, Geo.AnyPerpendicular(dir), Effects.R(0f, 1f) < 0.5f ? 0.6f : -0.6f)) : normal;
            AddBleeding(bone, point, outward, rate, seconds, neck);
            if (through && !neck) AddBleeding(bone, exit, dir, rate * 0.8f, seconds, false);
        }

        private void AddBleeding(Transform bone, Vector3 at, Vector3 outward, float rate, float seconds, bool neck)
        {
            float now = Time.time;
            foreach (var b in _bleeding)
                if (b.Bone.Pointer == bone.Pointer && Geo.Dist(b.Bone.TransformPoint(b.At), at) < 0.05f * Scale) { b.More(rate, now); return; }
            if (_bleeding.Count >= 7) _bleeding.RemoveAt(0);
            _bleeding.Add(new Bleeding(bone, at, outward, rate, seconds, neck, now));
        }

        // Where a bullet comes out again.
        private Vector3 Exit(int zone, Vector3 point, Vector3 dir)
        {
            float r = Zones[zone].Radius * _height;
            return Geo.HitCapsule(Geo.Along(point, dir, r * 5f), Geo.Mul(dir, -1f), r * 5f, _a[zone], _b[zone], r, out _, out var p, out _) ? p : Geo.Along(point, dir, r);
        }

        private readonly float _seen = Time.time;
        // Gets one more piece ready for wounds. False when there was nothing to do.
        public bool Prepare(float now)
        {
            if (Dead || !Settings.Wounds || now < _seen + 0.4f || !WoundLayer.Usable || !Geo.Alive(_avatar)) return false;
            if (_skin == null) { _skin = new Skin(_avatar); return true; }
            if (_skin.Finished)
            {
                if (_rehearsed) return false;
                _rehearsed = true;
                var all = new Transform[_bone.Length + 1]; Array.Copy(_bone, all, _bone.Length); all[_bone.Length] = _neck;
                Mod.Try("rehearsing a wound", () => _skin.Rehearse(all));
                return true;
            }
            _skin.Prepare();
            return true;
        }

        private void AddWound(int zone, bool neck, Vector3 point, Vector3 exit, Vector3 dir, Vector3 normal, HitKind kind, bool through, bool quiet)
        {
            // The wound material can still be on its way when the first shot lands.
            if (_skin == null || (_skin.Finished && !_skin.Works && !_rebuilt && WoundLayer.Usable)) { _rebuilt = _skin != null; _skin = new Skin(_avatar); }
            while (!_skin.Finished) _skin.Prepare();
            var bone = neck ? _neck : _bone[zone];
            float more = neck ? 2f : zone <= Head ? 1.75f : 1.4f; // how far it soaks
            float s = Scale, deep = MathF.Max(0.1f * s, Zones[zone].Radius * _height * 1.6f), soak = quiet ? 0.01f : 16f;
            Vector3 up = Geo.V(0f, 1f, 0f), still = default;

            if (_skin.Works)
            {
                Vector3 inside = Geo.Mul(normal, -1f);
                switch (kind)
                {
                    case HitKind.Blade: // open along the way the blade went
                        _skin.Paint(bone, point, inside, dir, 0.022f * s, 0.095f * s, deep, 0.8f, soak * 0.3f, still, true);
                        _skin.Paint(bone, point, inside, dir, 0.045f * s * more, 0.115f * s * more, deep, 0.3f, soak, still, false);
                        break;
                    case HitKind.Blunt:
                        _skin.Paint(bone, point, inside, up, 0.05f * s, 0.045f * s, deep, 0.45f, soak * 0.6f, still, false);
                        break;
                    case HitKind.Pellet:
                        _skin.Paint(bone, point, dir, up, 0.036f * s, 0.038f * s, deep, 0.6f, soak, still, true);
                        break;
                    default:
                        _skin.Paint(bone, point, dir, up, 0.046f * s, 0.048f * s, deep, 0.8f, soak * 0.3f, still, true);
                        _skin.Paint(bone, point, dir, up, 0.085f * s * more, 0.1f * s * more, deep, 0.25f, soak, Geo.Mul(up, -0.02f * s), false);
                        break;
                }
                if (through && kind == HitKind.Bullet)
                {
                    _skin.Paint(bone, exit, Geo.Mul(dir, -1f), up, 0.078f * s, 0.082f * s, deep, 0.8f, soak * 0.3f, still, true);
                    _skin.Paint(bone, exit, Geo.Mul(dir, -1f), up, 0.125f * s * more, 0.145f * s * more, deep, 0.3f, soak, Geo.Mul(up, -0.03f * s), false);
                }

                // Blood running down, in the direction that is down right now.
                if (kind != HitKind.Pellet)
                    _skin.Paint(bone, Geo.Along(point, up, -0.03f * s), inside, up, 0.024f * s * more, 0.15f * s * more, deep, 0.2f, soak * 0.8f, Geo.Mul(up, -0.15f * s * more), false);
                return;
            }

            Patch(zone, point, normal, (kind == HitKind.Pellet ? 0.025f : 0.05f) * s);
            if (through) Patch(zone, exit, dir, 0.075f * s);
        }

        private void Patch(int zone, Vector3 point, Vector3 normal, float size)
        {
            Vector3 along = Geo.Norm(Geo.Sub(_b[zone], _a[zone]));
            Vector3 flat = Geo.Along(normal, along, -Geo.Dot(normal, along));
            if (Geo.Len(flat) > 0.2f) normal = Geo.Norm(flat); else along = Geo.AnyPerpendicular(normal);
            var (go, shape) = Effects.Patch(point, normal, along, Zones[zone].Radius * _height, size);
            if (go == null) return;
            go.transform.SetParent(_bone[zone], true);
            _wounds.Add(go); _woundShapes.Add(shape);
        }

        // ---- a hit that doesn't kill jerks the part that was hit

        private void AddFlinch(int zone, Vector3 point, Vector3 dir, float angle)
        {
            Jerk(zone, dir, angle);
            if (zone != Chest && zone != Pelvis) Jerk(Chest, dir, angle * 0.3f);
        }

        private void Jerk(int zone, Vector3 dir, float angle)
        {
            if (!Has(zone) || !Geo.Alive(_bone[zone].parent)) return;
            Vector3 axis = Geo.Cross(Geo.Norm(Geo.Sub(_b[zone], _a[zone])), dir);
            if (Geo.Len(axis) < 0.1f) return;
            var bone = _bone[zone];
            var f = new Flinch { Bone = bone, Start = Time.time, Angle = angle, Axis = Geo.Norm(bone.parent.InverseTransformDirection(Geo.Norm(axis))) };
            for (int i = _flinches.Count - 1; i >= 0; i--)
                if (_flinches[i].Bone.Pointer == bone.Pointer) { StopFlinch(_flinches[i]); _flinches.RemoveAt(i); }
            _flinches.Add(f);
        }

        // After Timeline posed the actor. When it left a bone alone since last time (paused), the jerk must not add up.
        public void LateTick(float now)
        {
            for (int i = _flinches.Count - 1; i >= 0; i--)
            {
                var f = _flinches[i];
                float t = now - f.Start;
                if (t > 0.45f || Dead || !Geo.Alive(f.Bone)) { StopFlinch(f); _flinches.RemoveAt(i); continue; }
                Quaternion seen = f.Bone.localRotation;
                if (!f.Touched || !Geo.Same(seen, f.Written)) f.Rest = seen;
                float k = t < 0.05f ? t / 0.05f : 1f - (t - 0.05f) / 0.4f;
                f.Written = Geo.Mul(Geo.Turn(f.Axis, f.Angle * k * k), f.Rest);
                f.Touched = true;
                f.Bone.localRotation = f.Written;
                _flinches[i] = f;
            }
        }

        private static void StopFlinch(Flinch f)
        {
            if (f.Touched && Geo.Alive(f.Bone) && Geo.Same(f.Bone.localRotation, f.Written)) f.Bone.localRotation = f.Rest;
        }

        // ---- dying

        // How it fell the first time this scene was played. Shots land a little differently every time, so a body that fell before
        // dies at the same moment as then and falls the same way, or actors would be aiming at an empty floor.
        private FallTape _tape; private bool _replaying, _taping, _hurt, _live, _quiet; private float _startHead, _clock, _nextFrame, _replayFrom;
        private Quaternion[] _now, _was; private Vector3 _wasAt;
        private const float Grace = 1f;

        private FallTape Known()
        {
            if (!Settings.Ragdolls) return null;
            var t = Falls.Get(Rec);
            return t != null && t.Count > 0 && (t.Done || t.End > 0.6f) && t.Health == Settings.Health && t.Parts == PartBits() && MathF.Abs(t.Height - _height) < 0.02f * _height ? t : null;
        }

        // Not hit by anything themselves, but they carry the parts that are.
        private static readonly HumanBodyBones[] Between = { HumanBodyBones.Spine, HumanBodyBones.UpperChest, HumanBodyBones.Neck, HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder };
        private Transform[] _links;

        private int PartBits() { int bits = 0; for (int z = 0; z < Zones.Length; z++) if (Has(z)) bits |= 1 << z; return bits; }

        private bool TooEarly => Known() is FallTape t && WorldPlayer.playHead < t.Start;

        private void DieLikeBefore()
        {
            if (Dead || !_hurt || Known() is not FallTape t) return;
            float late = WorldPlayer.playHead - t.Start;
            if (late < 0f || late > Grace || !Has(Pelvis) || Geo.Dist(_bone[Pelvis].position, t.First) > 2.5f * Scale) return;
            if (_killedAt < 0) _killedAt = Chest;
            _live = false; _quiet = false;
            Die(false);
        }

        private void ReadPose(out Vector3 pos)
        {
            _now ??= new Quaternion[Zones.Length + Between.Length];
            _links ??= Array.ConvertAll(Between, Bone);
            pos = _bone[Pelvis].position;
            for (int z = 0; z < Zones.Length; z++)
            {
                if (Has(z)) _now[z] = z == Pelvis ? _bone[z].rotation : _bone[z].localRotation;
                else { _now[z] = default; _now[z].w = 1f; }
            }
            for (int i = 0; i < _links.Length; i++)
            {
                Quaternion q = default; q.w = 1f;
                _now[Zones.Length + i] = Geo.Alive(_links[i]) ? _links[i].localRotation : q;
            }
        }

        private void WritePose(Vector3 pos)
        {
            _bone[Pelvis].SetPositionAndRotation(pos, _now[Pelvis]);
            for (int z = 1; z < Zones.Length; z++) if (Has(z)) _bone[z].localRotation = _now[z];
            for (int i = 0; i < _links.Length; i++) if (Geo.Alive(_links[i])) _links[i].localRotation = _now[Zones.Length + i];
        }

        private bool Replays()
        {
            if (_live || !Has(Pelvis) || Known() is not FallTape t) return false;
            float late = WorldPlayer.playHead - t.Start;
            if (!_quiet && (late > Grace + 0.2f || Geo.Dist(_bone[Pelvis].position, t.First) > 2.5f * Scale)) return false; // the scene was changed

            _tape = t; _replaying = true;
            _startHead = _quiet || late < 0.15f ? t.Start : WorldPlayer.playHead;
            _clock = _replayFrom = MathF.Max(0f, WorldPlayer.playHead - _startHead);
            ReadPose(out _wasAt); _was = (Quaternion[])_now.Clone();
            if (!_quiet) Mod.Log.Msg($"Falling like before: died at {t.Start:0.00} s, {t.End:0.0} s known{(t.Done ? "" : ", not to the end")}");
            return true;
        }

        private void ReplayTick()
        {
            if (!_tape.Done && _clock >= _tape.End) { GoLive(); return; }
            if (_nextFrame < 0f) return; // lies there already
            _tape.Read(_clock, out var pos, _now);
            float k = _quiet ? 1f : (_clock - _replayFrom) / 0.12f;
            if (k < 1f)
            {
                // From the pose it is in now, which can be a little different.
                pos = Geo.Along(_wasAt, Geo.Sub(pos, _wasAt), k);
                for (int z = 0; z < _now.Length; z++) _now[z] = FallTape.Blend(_was[z], _now[z], k);
            }
            WritePose(pos);
            if (_tape.Done && _clock > _tape.End && k >= 1f)
            {
                _nextFrame = -1f;
                if (!_quiet) Mod.Log.Msg($"Landed like before at {pos.x:0.00}, {pos.y:0.00}, {pos.z:0.00}");
            }
        }

        // From here on it is a real ragdoll again, because it is hit by something new or nobody has seen the rest yet.
        private void GoLive()
        {
            _replaying = false; _nextFrame = 0f;
            const float back = 0.05f;
            _tape.Read(MathF.Max(0f, _clock - back), out var pos, _now); WritePose(pos); Sample();
            _before = (Vector3[])_a.Clone();
            _tape.Read(_clock, out pos, _now); WritePose(pos); Sample();

            Stage.LimitRagdolls(this);
            _ragdoll = new Ragdoll(MakeParts(back), _height, 0.25f, _killedAt, null);
            _taping = Settings.KeepHits;
            if (_taping) { _tape.Cut(_clock); Falls.Touch(Rec); }
        }

        private void TapeTick(float now)
        {
            if (!_taping || _ragdoll == null || _tape.Full || !Has(Pelvis)) return;
            bool still = _ragdoll.Settled;
            if (still && _tape.Done) return;
            if (!still && _clock < _nextFrame) return;
            _nextFrame = _clock + FallTape.Every;
            ReadPose(out var pos);
            _tape.Add(_clock, pos, _now);
            _tape.Fell = MathF.Max(0f, _clock - (now - _ragdoll.FellAt));
            if (still && !_tape.Done) Mod.Log.Msg($"Remembered a fall: died at {_tape.Start:0.00} s, {_tape.End:0.0} s, {_tape.Count} poses, landed at {pos.x:0.00}, {pos.y:0.00}, {pos.z:0.00}");
            _tape.Done = still;
        }

        private void Die(bool headshot)
        {
            Dead = true;
            DiedAt = Time.time;
            _headshot = headshot;
            Rec.SetVoiceMuted(true);
            if (!Settings.Ragdolls) return;
            Rec.SetStopped(true); // its guns, their smoke and flashes, everything it would still have done

            _startHead = WorldPlayer.playHead; _clock = 0f; _nextFrame = 0f;
            bool replays = Replays();
            if (!replays) Stage.LimitRagdolls(this);
            HideExtras();
            Drop(HumanBodyBones.LeftHand);
            Drop(HumanBodyBones.RightHand);

            if (replays) { Suspend(); _push = null; return; }

            // The recording moves the body for one more frame, which tells how fast every part was going.
            Sample();
            _before = (Vector3[])_a.Clone();
            _falling = true; _diedFrame = Time.frameCount;
        }

        private void Suspend()
        {
            Rec.poseSuspended = true;
            foreach (var f in _flinches) StopFlinch(f);
            _flinches.Clear();
            var animator = _avatar.animator;
            if (Geo.Alive(animator)) animator.enabled = false;
        }

        private Ragdoll.Part[] MakeParts(float dt)
        {
            float total = _avatar.massTotal;
            float heavy = total > 25f && total < 400f ? total / 66f : MathF.Pow(Scale, 2f);
            var parts = new Ragdoll.Part[Zones.Length];
            for (int z = 0; z < parts.Length; z++)
            {
                parts[z].Parent = Zones[z].Parent;
                if (!Has(z)) continue;
                Vector3 speed = dt > 0.001f ? Geo.Mul(Geo.Sub(_a[z], _before[z]), 1f / dt) : default;
                float fast = Geo.Len(speed);
                if (fast > 25f) speed = default; // the recording jumped
                else if (fast > 6f) speed = Geo.Mul(speed, 6f / fast);
                parts[z] = new Ragdoll.Part { Bone = _bone[z], A = _a[z], B = _b[z], Speed = speed, Radius = Zones[z].Radius * _height, Mass = Zones[z].Mass * heavy, Parent = Zones[z].Parent, Exists = true, Tip = Tip(z) };
            }
            return parts;
        }

        private void Fall()
        {
            _falling = false;
            Suspend();
            Sample();
            var parts = MakeParts(Time.deltaTime);
            Death? death = null;
            if (Settings.Reactions && !Guard.Off(Guard.Reflexes) && Stage.MayReact(this))
                death = new Death { Zone = _headshot ? Head : _killedAt, Neck = _neckshot, Instant = _headshot, Point = _killPoint, Normal = _killNormal, Dir = _push?.dir ?? Geo.V(0f, 0f, 1f), Momentum = _push?.momentum ?? 0f, Height = _height, Seed = Environment.TickCount ^ (_killedAt * 7919) };
            _ragdoll = new Ragdoll(parts, _height, _headshot ? 0.12f : 1f, _killedAt, death);
            if (_push is (int zone, Vector3 at, Vector3 dir, float momentum) && Has(zone)) _ragdoll.Push(zone, at, dir, momentum);
            _push = null;

            // A hit that will not come back when the scene is played again doesn't count.
            _taping = !_live || Settings.KeepHits;
            if (!_taping) return;
            _tape = new FallTape { Start = _startHead, Health = Settings.Health, Height = _height, Parts = PartBits() };
            Falls.Set(Rec, _tape);
        }

        private Transform Tip(int z) => z switch
        {
            4 => Bone(HumanBodyBones.LeftHand), 6 => Bone(HumanBodyBones.RightHand),
            8 => Bone(HumanBodyBones.LeftToes) ?? Bone(HumanBodyBones.LeftFoot), 10 => Bone(HumanBodyBones.RightToes) ?? Bone(HumanBodyBones.RightFoot),
            _ => null
        };

        public void Settle() => _ragdoll?.Settle();
        public bool Reacting => _ragdoll != null && _ragdoll.Reacting;
        public void FixedTick(float dt) => _ragdoll?.FixedTick(dt);

        public void Tick(float now)
        {
            if (_hurt && !Dead) DieLikeBefore();
            if (Dead) _clock = MathF.Max(_clock + (_replaying && WorldPlayer.paused ? 0f : Time.deltaTime), WorldPlayer.playHead - _startHead);
            if (_falling && Time.frameCount != _diedFrame) Mod.Try("ragdoll", Fall);
            if (_replaying) Mod.Try("falling like before", ReplayTick);
            _ragdoll?.Tick(now);
            if (_taping) Mod.Try("remembering a fall", () => TapeTick(now));
            _skin?.Tick(now);

            if (!Settings.Blood) return;

            if (Dead && !_pooled && (_replaying ? _clock > _tape.Fell + 1.8f : _ragdoll != null && now > _ragdoll.FellAt + 1.8f) && Geo.Alive(_bone[Chest])) { _pooled = true; Effects.Pool(_bone[Chest].position, _height); }

            if (_bleeding.Count == 0) return;
            float dt = Time.deltaTime;
            for (int i = _bleeding.Count - 1; i >= 0; i--) if (!_bleeding[i].Tick(now, dt, Dead)) _bleeding.RemoveAt(i);
        }

        private void Drop(HumanBodyBones hand)
        {
            foreach (var pin in Rec.marrowEntityPinAssociators.ToArray())
            {
                var prop = pin.Item1;
                if (pin.Item2 != hand || prop.released || !Geo.Alive(prop.playbackEntity)) continue;
                prop.released = true;
                _dropped.Add(prop);
                prop.playbackEntity.transform.SetParent(null, true);
                SetPropKinematic(prop, false);
            }
        }

        private static void SetPropKinematic(MarrowEntityRecorder prop, bool kinematic)
        {
            foreach (var body in prop.playbackEntity.Bodies)
                if (Geo.Alive(body) && Geo.Alive(body._rigidbody)) body._rigidbody.isKinematic = kinematic;
        }

        private void HideExtras()
        {
            Mod.Try("hiding holsters", () =>
            {
                Rec.rigmanagerExtrasTracker.UpdateActiveHolstersAndPouch(false);
                Rec.rigmanagerExtrasTracker.UpdateActiveBodylog(false);
            });
        }

        // ---- back to normal

        // Gives control back to Timeline without touching anything in the level.
        public void LetGo()
        {
            Rec.poseSuspended = false;
            Rec.SetStopped(false);
            foreach (var p in _dropped) p.released = false;
        }

        public void Reset()
        {
            LetGo(); _life++;
            foreach (var p in _dropped) if (Geo.Alive(p.playbackEntity)) SetPropKinematic(p, true);
            foreach (var w in _wounds) Effects.Remove(w);
            foreach (var m in _woundShapes) Effects.Remove(m);
            foreach (var f in _flinches) StopFlinch(f);
            _skin?.Clean();

            _ragdoll?.RemoveAll();

            if (Dead) Rec.SetVoiceMuted(false);

            if (Geo.Alive(_avatar))
            {
                var animator = _avatar.animator;
                if ((_ragdoll != null || _replaying) && Geo.Alive(animator)) animator.enabled = true;
                if (Dead && Rec.initialized && !Rec.hidden) Mod.Try("showing holsters", Rec.rigmanagerExtrasTracker.SetVisibilityToSettingVisibility);
            }

            _ragdoll = null; _skin = null; _push = null; _killedAt = -1; _falling = false; _neckshot = false; Dead = false; _replaying = false; _taping = false; _hurt = false; _tape = null;
            _dropped.Clear(); _wounds.Clear(); _woundShapes.Clear(); _flinches.Clear(); _bleeding.Clear();
        }
    }
}
