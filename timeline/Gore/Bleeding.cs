#nullable disable
using System;
using UnityEngine;

namespace TimelineGore
{
    // One wound that keeps bleeding. Limbs drip, the body and head pour, and only the neck spurts, with every heartbeat.
    internal sealed class Bleeding
    {
        public readonly Transform Bone;
        public readonly Vector3 At; // on the bone
        private readonly Vector3 _out;
        private readonly bool _neck;
        private readonly float _long;
        private float _start, _rate, _owed, _beat, _died = -1f;

        public Bleeding(Transform bone, Vector3 at, Vector3 outward, float rate, float seconds, bool neck, float now)
        {
            Bone = bone; At = bone.InverseTransformPoint(at); _out = bone.InverseTransformDirection(outward);
            _rate = rate; _long = seconds; _neck = neck; _start = now;
        }

        // Hit in the same place again.
        public void More(float rate, float now) { _rate = MathF.Min(_rate + rate * 0.5f, 98f * MathF.Max(1f, Settings.Amount)); _start = now; }

        // How many drops per second come out now: flowing, and in a spurt.
        internal static (float flow, float spurt, float push) Now(float age, float full, float rate, bool neck, float sinceDeath, float beat)
        {
            float left = Math.Clamp(1f - age / full, 0f, 1f), flow = rate * left, spurt = 0f, push = 0f;
            if (sinceDeath >= 0f) flow *= MathF.Max(0.5f, 1f - sinceDeath / 14f); // the heart stops, the rest runs out
            if (neck)
            {
                float pressure = left * (sinceDeath >= 0f ? MathF.Max(0f, 1f - sinceDeath / 5f) : 1f), at = beat - MathF.Floor(beat);
                if (pressure > 0.05f && at < 0.32f) { push = MathF.Sin(at / 0.32f * MathF.PI) * pressure; spurt = push * 290f * Settings.Amount; }
            }
            return (flow, spurt, push);
        }

        public bool Tick(float now, float dt, bool dead)
        {
            float age = now - _start;
            if (age > _long || !Geo.Alive(Bone)) return false;
            dt = MathF.Min(dt, 0.05f);
            if (dead && _died < 0f) _died = now;
            var (flow, spurt, push) = Now(age, _long, _rate, _neck, dead ? now - _died : -1f, _beat);
            if (_neck) _beat += dt * (1.1f + 0.5f * (1f - age / _long)); // slower as it gets less

            float room = Drops.Room, bigger = MathF.Min(1.5f, MathF.Pow(room, -0.3f));
            _owed += (flow + spurt) * dt * room;
            int n = Math.Min((int)_owed, 24);
            if (n == 0) return true;
            _owed -= (int)_owed;

            Vector3 at = Bone.TransformPoint(At), outward = Bone.TransformDirection(_out);
            for (int i = 0; i < n; i++)
            {
                if (Effects.R(0f, flow + spurt) < spurt)
                {
                    Vector3 dir = Effects.Around(Geo.Norm(Geo.V(outward.x, outward.y + 0.35f, outward.z)), 0.06f);
                    Drops.Add(at, Geo.Mul(dir, (1f + 2.6f * push) * Effects.R(0.88f, 1.08f)), Effects.R(0.0022f, 0.0052f) * bigger, Effects.R(0f, 1f) < 0.6f);
                }
                else Drops.Add(at, Geo.Mul(Effects.Around(outward, 0.5f), Effects.R(0.08f, 0.45f)), Effects.R(0.0026f, 0.0052f) * bigger, Effects.R(0f, 1f) < 0.75f);
            }
            return true;
        }
    }
}
