#nullable disable
using System;
using UnityEngine;

namespace TimelineGore
{
    // What the reflexes know about a body and can do to it. The game has one version of this, the test on the PC another.
    internal interface IBody
    {
        bool Has(int z);
        Vector3 A(int z); Vector3 B(int z); // where a part starts and ends, B of a forearm is the hand and of a shin the foot
        Vector3 SpeedAt(int z, Vector3 at); Vector3 Spin(int z);
        Vector3 ToWorld(int z, Vector3 local); Vector3 ToLocal(int z, Vector3 world);
        float Mass(int z);
        void Push(int z, Vector3 force, Vector3 at); void Twist(int z, Vector3 torque);
        bool Floor(Vector3 from, float down, out float y);
    }

    internal struct Death { public int Zone, Seed; public bool Neck, Instant; public Vector3 Point, Normal, Dir; public float Momentum, Height; }

    // The last seconds of somebody who was hit: they stagger, take steps to stay up, press a hand on the wound, catch the fall
    // with their arms and curl up on the ground. All of it is done with limited forces on the ragdoll, so nothing is ever animated.
    // Forces between two parts of the body are always given to both, or a hand on a wound would drag the whole body along.
    internal sealed class Reflex
    {
        public const int Pelvis = 0, Chest = 1, Head = 2;
        private const float G = 9.81f;

        private readonly IBody _b; private readonly Death _d; private readonly System.Random _random;
        private readonly float _s, _life, _stand, _mass, _heavy, _phase;
        private readonly Vector3 _wound, _drift; private readonly int _hurtLeg = -1;
        private readonly float[] _reach = new float[2]; // how much each hand is on its way to the wound
        private readonly bool[] _clutch = new bool[2];

        private float _age, _down = -1f, _floor, _nextFloor, _hip0, _lost; private bool _hasFloor, _standing;
        private readonly Vector3[] _foot = new Vector3[2]; private readonly bool[] _planted = new bool[2];
        private int _swing = -1, _steps; private float _swingAt; private Vector3 _from, _to; private float _rest;

        public bool Standing => _standing;
        public int Steps => _steps;
        public float Age => _age;
        public float Life => _life;
        private bool _stopped;
        public string Why { get; private set; } = ""; // what ended the standing
        private void Fall(string why) { if (_standing) Why = why; _standing = false; }
        // Hit again on the way down: a bullet through the head ends it at once, anything else takes the legs away.
        public void Struck(int zone) { if (zone == Head) { _stopped = true; Fall("shot in the head"); } else if (_standing && _age > 0.15f) _age = MathF.Max(_age, _stand * 0.72f); }
        // Nothing left to do.
        public bool Over => _stopped || (_age > _life && !_standing);

        private static int ArmZone(int side) => side == 0 ? 3 : 5;
        private static int LegZone(int side) => side == 0 ? 7 : 9;

        public Reflex(IBody body, Death d)
        {
            _b = body; _d = d; _random = new System.Random(d.Seed);
            _s = Math.Clamp(d.Height / 1.75f, 0.3f, 4f); _phase = R(0f, 6f);
            for (int z = 0; z < 11; z++) if (body.Has(z)) _mass += body.Mass(z);
            _heavy = _mass / 66f;

            bool leg = d.Zone >= 7, arm = d.Zone >= 3 && !leg;
            if (leg) _hurtLeg = d.Zone < 9 ? 0 : 1;
            _life = d.Instant ? 0f : d.Neck ? R(5f, 8f) : leg || arm ? R(6f, 9f) : R(3.5f, 7f);
            float stand = d.Instant ? 0f : leg ? R(0.7f, 1.2f) : d.Neck ? R(1.6f, 2.8f) : arm ? R(1.2f, 2f) : R(1f, 2.4f);
            _stand = stand * Math.Clamp(1.3f - d.Momentum / 45f, 0.35f, 1f);
            _standing = _stand > 0.05f; if (!_standing) Why = "headshot, dropped at once";

            Vector3 flat = Geo.V(d.Dir.x, 0f, d.Dir.z);
            _drift = Geo.Len(flat) > 0.05f ? Geo.Mul(Geo.Norm(flat), _s * MathF.Min(0.45f + d.Momentum * 0.05f, 1.7f)) : default;

            if (body.Has(d.Zone)) { _wound = body.ToLocal(d.Zone, Geo.Along(d.Point, d.Normal, 0.035f * _s)); }

            // The hand that gets there first, both for the neck and the belly. A hurt arm is held by the other one.
            if (!d.Instant && !(leg && R(0f, 1f) < 0.35f))
            {
                int near = -1; float best = 1e9f;
                for (int i = 0; i < 2; i++)
                {
                    int z = ArmZone(i);
                    if (!body.Has(z) || !body.Has(z + 1) || d.Zone == z || d.Zone == z + 1) continue;
                    float far = Geo.Dist(body.B(z + 1), d.Point);
                    if (far < best) { best = far; near = i; }
                }
                if (near >= 0)
                {
                    _clutch[near] = true; int other = 1 - near, oz = ArmZone(other);
                    bool both = d.Neck || (d.Zone == Pelvis ? R(0f, 1f) < 0.75f : d.Zone == Chest && R(0f, 1f) < 0.4f);
                    if (both && body.Has(oz) && body.Has(oz + 1)) _clutch[other] = true;
                }
            }
        }

        private float R(float a, float b) => a + (b - a) * (float)_random.NextDouble();
        private static float Smooth(float t) { t = Math.Clamp(t, 0f, 1f); return t * t * (3f - 2f * t); }
        private static Vector3 Flat(Vector3 v) => Geo.V(v.x, 0f, v.z);
        private static Vector3 Limit(Vector3 v, float most) { float l = Geo.Len(v); return l > most ? Geo.Mul(v, most / l) : v; }

        // How awake they still are, 1 to 0.
        private float Awake => _life <= 0f ? 0f : Smooth((_life - _age) / MathF.Max(1f, _life * 0.45f));

        // How tense a joint is, times what it would normally be. Limbs that are doing something must not fight their old pose.
        public float Tense(int z)
        {
            if (Over) return 1f;
            if (z >= 3 && z < 7) { int i = z < 5 ? 0 : 1; return 1f - 0.85f * _reach[i]; }
            if (z >= 7) { int i = z < 9 ? 0 : 1; return _standing ? (i == _hurtLeg ? 0.12f : 0.5f) : 0.7f; }
            return 1f;
        }
        // Muscles hold on at least this much while somebody is awake, so a body on the ground is never a rag.
        public float AtLeast(int z) => Over ? 0f : (_standing ? (z == Chest ? 0.8f : 0.5f) : 0.36f) * Awake;

        public void Tick(float dt)
        {
            if (Over || dt <= 0f || !_b.Has(Pelvis) || !_b.Has(Chest)) { Fall("body incomplete"); return; }
            _age += dt;
            Vector3 hip = _b.A(Pelvis);
            if (_age >= _nextFloor) { _nextFloor = _age + 0.1f; _hasFloor = _b.Floor(Geo.V(hip.x, hip.y + 0.1f * _s, hip.z), 3f * _s, out _floor); }

            if (_standing) Stand(hip, dt);
            if (!_standing && _down < 0f) _down = _age;
            Hands(hip, dt);
            if (!_standing) Ground(hip);
        }

        // ---- on the feet

        private void Stand(Vector3 hip, float dt)
        {
            float fade = _age / _stand;
            if (_hip0 == 0f)
            {
                _hip0 = hip.y - _floor;
                float leg = 0f; for (int i = 0; i < 2; i++) { int z = LegZone(i); if (_b.Has(z) && _b.Has(z + 1)) leg = MathF.Max(leg, Geo.Dist(_b.A(z), _b.B(z)) + Geo.Dist(_b.A(z + 1), _b.B(z + 1))); }
                // In the air, sitting, lying or without legs: nothing to stand on.
                if (!_hasFloor || leg < 0.1f || _hip0 > leg * 1.3f + 0.12f * _s || _hip0 < leg * 0.5f) { Fall(!_hasFloor ? "no floor found" : $"not standing, hips {_hip0:0.00} m up on {leg:0.00} m legs"); return; }
                float low = 1e9f;
                for (int i = 0; i < 2; i++) { int z = LegZone(i) + 1; if (!_b.Has(z)) continue; _foot[i] = _b.B(z); low = MathF.Min(low, _foot[i].y); }
                // The lower foot always counts, however high the avatar stands. The other one when it is about as low.
                for (int i = 0; i < 2; i++) _planted[i] = _b.Has(LegZone(i) + 1) && low - _floor < 0.45f * _s && _foot[i].y < MathF.Max(low + 0.12f * _s, _floor + 0.25f * _s);
            }
            if (fade >= 1f) { Fall("strength ran out"); return; }
            if (!_hasFloor || hip.y - _floor < _hip0 * 0.5f) { Fall("sank down"); return; }

            Vector3 speed = _b.SpeedAt(Pelvis, hip), chest = _b.B(Chest);
            // A foot that was in the air stands again once it comes down.
            for (int i = 0; i < 2; i++)
            {
                int z = LegZone(i) + 1;
                if (_planted[i] || i == _swing || !_b.Has(z)) continue;
                Vector3 at = _b.B(z);
                if (at.y - _floor < 0.2f * _s) { _planted[i] = true; _foot[i] = at; }
            }
            Vector3 middle = default; int feet = 0;
            for (int i = 0; i < 2; i++) if (_planted[i] && i != _swing && _b.Has(LegZone(i) + 1)) { middle = Geo.Add(middle, _foot[i]); feet++; }
            if (feet == 0) { _lost += dt; if (_lost > 0.3f) Fall("no foot on the floor"); return; }
            middle = Geo.Mul(middle, 1f / feet);

            // Where the body is going to be, compared to the feet it rests on.
            Vector3 mass = Geo.Along(hip, Geo.Sub(chest, hip), 0.35f), ahead = Geo.Along(Flat(mass), Flat(speed), 0.28f);
            Vector3 off = Geo.Sub(ahead, Flat(middle)); float over = Geo.Len(off) / _s;
            float hold = Math.Clamp((0.62f - over) / 0.3f, 0f, 1f);
            if (hold <= 0f) { _lost += dt; if (_lost > 0.1f) { Fall("lost balance"); return; } } else _lost = 0f;

            float strong = 1f - fade * fade * fade;
            float legs = _hurtLeg >= 0 && _hurtLeg != _swing ? 0.72f : 1f;

            // The legs carry the body, a little lower all the time.
            float want = _hip0 * (0.97f - 0.3f * fade * fade - (_hurtLeg >= 0 ? 0.28f * Smooth(_age / 0.5f) : 0f));
            float lift = Math.Clamp(0.86f + (want - (hip.y - _floor)) / _s * 7f - speed.y / _s * 1.1f, 0f, 1.5f) * _mass * G * strong * hold * legs;
            _b.Push(Pelvis, Geo.V(0f, lift * 0.55f, 0f), hip);
            _b.Push(Chest, Geo.V(0f, lift * 0.45f, 0f), chest);

            // They get carried along by the hit at first and slow down again.
            Vector3 go = Geo.Mul(_drift, MathF.Exp(-_age * 0.8f));
            Vector3 brake = Limit(Geo.Mul(Geo.Sub(go, Flat(speed)), 5f * _mass), 2.6f * _mass);
            brake = Geo.Add(brake, Geo.Mul(off, -2.2f * _mass / _s));
            _b.Push(Pelvis, Geo.Mul(brake, strong * hold), hip);

            // The back stays up, but folds towards a wound in the front and sways.
            Vector3 lean = Geo.Mul(_d.Dir, -(_d.Zone == Pelvis ? 0.75f : _d.Zone == Chest ? 0.35f : 0.15f) * Smooth(_age / 0.6f));
            lean = Geo.Add(Flat(lean), Geo.V(0.24f * MathF.Sin(_age * 3.3f + _phase), 1f, 0.24f * MathF.Cos(_age * 2.5f + _phase)));
            if (_hurtLeg >= 0) lean = Geo.Add(lean, Geo.Mul(Geo.Norm(Flat(Geo.Sub(_b.A(LegZone(_hurtLeg)), _b.A(LegZone(1 - _hurtLeg))))), 0.3f));
            Upright(Chest, Geo.Norm(Geo.Sub(chest, _b.A(Chest))), Geo.Norm(lean), 190f * strong * hold);
            Upright(Pelvis, Geo.Norm(Geo.Sub(_b.B(Pelvis), hip)), Geo.Norm(Geo.V(lean.x * 0.4f, 1f, lean.z * 0.4f)), 210f * strong * hold);

            Feet(hip, off, over, speed, strong, dt);
        }

        private void Upright(int z, Vector3 now, Vector3 want, float most)
        {
            Vector3 t = Geo.Sub(Geo.Mul(Geo.Cross(now, want), 420f * _heavy * _s), Geo.Mul(_b.Spin(z), 26f * _heavy * _s));
            _b.Twist(z, Limit(t, most * _heavy * _s));
        }

        private void Feet(Vector3 hip, Vector3 off, float over, Vector3 speed, float strong, float dt)
        {
            _rest -= dt;
            if (_swing < 0 && _rest <= 0f && over > 0.13f && _steps < 7)
            {
                // The foot that is furthest behind goes, never the one that was shot.
                Vector3 dir = Geo.Norm(off); int pick = -1; float back = 1e9f;
                for (int i = 0; i < 2; i++)
                {
                    if (i == _hurtLeg || !_planted[i] || !_b.Has(LegZone(i) + 1)) continue;
                    float along = Geo.Dot(Flat(Geo.Sub(_foot[i], hip)), dir);
                    if (along < back) { back = along; pick = i; }
                }
                if (pick >= 0 && _planted[1 - pick])
                {
                    _swing = pick; _swingAt = _age; _from = _b.B(LegZone(pick) + 1); _steps++;
                    Vector3 side = Flat(Geo.Sub(_b.A(LegZone(pick)), _b.A(LegZone(1 - pick)))); side = Geo.Len(side) > 0.01f ? Geo.Norm(side) : default;
                    Vector3 at = Geo.Along(Geo.Along(Flat(hip), Flat(speed), 0.34f), side, 0.12f * _s);
                    at = Geo.Along(at, dir, R(0.08f, 0.2f) * _s); at = Geo.Along(at, side, R(-0.05f, 0.09f) * _s);
                    Vector3 reach = Limit(Geo.Sub(at, Flat(hip)), 0.55f * _s);
                    _to = Geo.Add(Flat(hip), reach); _to.y = _from.y;
                    if (_planted[pick]) _to.y = MathF.Min(_foot[pick].y, _floor + 0.12f * _s);
                }
            }

            for (int i = 0; i < 2; i++)
            {
                int z = LegZone(i) + 1;
                if (!_b.Has(z) || i == _hurtLeg) continue;
                Vector3 at = _b.B(z), v = _b.SpeedAt(z, at);
                if (i == _swing)
                {
                    float t = (_age - _swingAt) / 0.27f;
                    Vector3 path = Geo.Along(_from, Geo.Sub(_to, _from), Smooth(t)); path.y += MathF.Sin(MathF.PI * Math.Clamp(t, 0f, 1f)) * 0.13f * _s;
                    Pull(z, at, v, path, 1500f, 75f, 330f * strong, Pelvis, hip);
                    if (t >= 1.05f) { _planted[i] = at.y - _floor < 0.28f * _s; _foot[i] = at; _swing = -1; _rest = 0.05f; }
                }
                else if (_planted[i])
                {
                    if (Geo.Dist(Flat(at), Flat(_foot[i])) > 0.25f * _s) _foot[i] = at; // slipped
                    Vector3 hold = _foot[i]; hold.y = at.y;
                    // The floor holds a standing foot, so this one has no counterpart.
                    _b.Push(z, Limit(Geo.Sub(Geo.Mul(Geo.Sub(hold, at), 1400f * _heavy), Geo.Mul(Flat(v), 70f * _heavy)), 260f * _heavy * strong), at);
                }
            }
        }

        // Pulls the end of a limb somewhere, pushing off from another part of the body.
        private void Pull(int z, Vector3 at, Vector3 speed, Vector3 to, float spring, float damp, float most, int from, Vector3 anchor)
        {
            Vector3 f = Limit(Geo.Sub(Geo.Mul(Geo.Sub(to, at), spring * _heavy / _s), Geo.Mul(speed, damp * _heavy)), most * _heavy);
            _b.Push(z, f, at); _b.Push(from, Geo.Mul(f, -1f), anchor);
        }

        // ---- the hands

        private void Hands(Vector3 hip, float dt)
        {
            float awake = Awake;
            Vector3 top = _b.B(Chest), fall = _b.SpeedAt(Chest, top);
            bool falling = !_standing && _hasFloor && top.y - _floor > 0.38f * _s && fall.y < -0.7f;

            for (int i = 0; i < 2; i++)
            {
                int up = ArmZone(i), z = up + 1;
                if (!_b.Has(up) || !_b.Has(z) || awake <= 0f) { _reach[i] = 0f; continue; }
                bool hurt = _d.Zone == up || _d.Zone == z;
                Vector3 hand = _b.B(z), v = _b.SpeedAt(z, hand), shoulder = _b.A(up);

                // Catching the fall comes before everything else, except with a hand that is busy with the neck.
                if (falling && !hurt && !(_clutch[i] && (_d.Neck || i == 0)))
                {
                    _reach[i] = MathF.Min(1f, _reach[i] + dt * 9f);
                    Vector3 at = Geo.Along(shoulder, Flat(fall), 0.22f); at.y = MathF.Max(_floor + 0.03f, shoulder.y - 0.6f * _s);
                    at = Geo.Along(at, Geo.Norm(Flat(Geo.Sub(shoulder, _b.A(ArmZone(1 - i))))), 0.12f * _s);
                    Pull(z, hand, v, at, 420f, 26f, 95f * awake, Chest, shoulder);
                    continue;
                }

                if (!_clutch[i] || !_b.Has(_d.Zone)) { _reach[i] = MathF.Max(0f, _reach[i] - dt * 2f); continue; }
                float start = i == 0 ? 0.12f : 0.2f;
                _reach[i] = MathF.Min(1f, MathF.Max(0f, _reach[i] + (_age > start ? dt * 4.5f : 0f)));
                Vector3 wound = _b.ToWorld(_d.Zone, _wound);
                if (_clutch[0] && _clutch[1]) wound = Geo.Along(wound, Geo.Norm(Geo.Sub(shoulder, _b.A(ArmZone(1 - i)))), 0.035f * _s); // next to each other
                Vector3 on = _b.SpeedAt(_d.Zone, wound);
                // Too far to reach, like a foot: bend towards it instead of tearing at the arm.
                Vector3 way = Geo.Sub(wound, shoulder); float arm = Geo.Dist(shoulder, _b.B(up)) + Geo.Dist(_b.A(z), hand), far = Geo.Len(way);
                if (far > arm * 0.96f)
                {
                    wound = Geo.Along(shoulder, way, arm * 0.96f / far);
                    if (_d.Zone >= 7) { Vector3 bend = Geo.Mul(Geo.Norm(way), 60f * _heavy * awake); _b.Push(Chest, bend, top); _b.Push(Pelvis, Geo.Mul(bend, -1f), hip); }
                }
                Pull(z, hand, Geo.Sub(v, on), wound, 520f * _reach[i], 24f * _reach[i], (_standing ? 120f : 85f) * MathF.Sqrt(awake), _d.Zone, wound);
            }
        }

        // ---- on the ground: curling up around the pain, in waves, weaker every time

        private void Ground(Vector3 hip)
        {
            if (!_hasFloor || hip.y - _floor > 0.45f * _s) return;
            float awake = Awake, since = _age - _down;
            if (awake <= 0f || since < 0.35f) return;
            float wave = 0.45f + 0.55f * MathF.Sin(since * 2.1f + _phase), hard = awake * Smooth((since - 0.35f) / 0.6f);

            for (int i = 0; i < 2; i++)
            {
                int z = LegZone(i) + 1;
                if (i == _hurtLeg || !_b.Has(z - 1) || !_b.Has(z)) continue;
                // One leg does more than the other, and they are not in time with each other.
                float mine = (i == (_d.Seed & 1) ? 1f : 0.45f) * MathF.Max(0f, 0.45f + 0.55f * MathF.Sin(since * (1.7f + 0.5f * i) + _phase + i * 1.9f));
                Vector3 foot = _b.B(z), f = Geo.Mul(Geo.Norm(Geo.Sub(hip, foot)), 135f * _heavy * hard * mine);
                f = Geo.Sub(f, Geo.Mul(_b.SpeedAt(z, foot), 9f * _heavy));
                _b.Push(z, f, foot); _b.Push(Pelvis, Geo.Mul(f, -1f), hip);
            }

            // Shoulders towards the knees, and the head off the floor now and then.
            if (_b.Has(7) && _b.Has(9))
            {
                Vector3 knees = Geo.Mul(Geo.Add(_b.B(7), _b.B(9)), 0.5f), top = _b.B(Chest);
                Vector3 f = Geo.Mul(Geo.Norm(Geo.Sub(knees, top)), 130f * _heavy * hard * MathF.Max(0f, wave));
                _b.Push(Chest, f, top); _b.Push(Pelvis, Geo.Mul(f, -1f), hip);
            }
        }
    }

    // How strong every joint is. Shared with the test on the PC.
    internal static class Muscles
    {
        public const float Rest = 0.12f; // muscles never let go completely, or a body looks like cloth
        public static bool Hinge(int z) => z == 4 || z == 6 || z == 8 || z == 10;
        public static bool Arm(int z) => z >= 3 && z < 7;
        // How hard the muscles hold on, per joint.
        public static float Strength(int z) => z == 1 ? 330f : z == 2 ? 40f : z == 3 || z == 5 ? 46f : Arm(z) ? 29f : z == 7 || z == 9 ? 280f : 215f;
        // How far a joint gives, in degrees.
        public static float Swing(int z) => z == 1 ? 17f : z == 2 ? 31f : Arm(z) ? 70f : 50f;
        public static float Twist(int z) => z == 1 ? 11f : z == 2 ? 34f : Arm(z) ? 34f : 16f;
        // Seconds until the muscles have let go.
        public static float Limp(float tone) => 0.22f + 1.75f * tone;
        // What stays once they are gone: bodies are heavy and stiff, not loose.
        public static float Damping(int z) => z == 1 ? 19f : z == 2 ? 3.6f : Arm(z) ? 2.5f : 11f;

        // The legs give out first, then the back and neck, the arms last. A limb that was shot has nothing left at once.
        public static float Hold(int z, int hurt, float age, float limpAfter, float tone, Reflex reflex)
        {
            float time = limpAfter * (z >= 7 ? 0.45f : z == 1 ? 0.9f : z == 2 ? 1f : 1.25f), left = MathF.Max(0f, 1f - age / time);
            bool shot = hurt >= 3 && (z == hurt || (Hinge(z) && z - 1 == hurt));
            float hold = left * left * tone;
            if (reflex != null) hold = MathF.Max(hold, reflex.AtLeast(z)) * reflex.Tense(z);
            return MathF.Max(Rest, hold * (shot ? 0.1f : 1f));
        }
    }
}
