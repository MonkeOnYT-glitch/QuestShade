#nullable disable
using System;
using System.Collections.Generic;
using UnityEngine;

namespace TimelineGore
{
    // A body that gives way: joints that bend the way real ones do, muscles that let go over about a second instead of at once,
    // and the movement the actor had when it died.
    internal sealed class Ragdoll : IBody
    {
        internal struct Part
        {
            public Transform Bone, Tip; public Vector3 A, B, Speed; // Tip is the toes or the hand
            public float Radius, Mass; public int Parent; public bool Exists;
        }

        private const int Chest = 1, FirstLeg = 7;
        private static bool _checked;

        private readonly Part[] _parts;
        private readonly Rigidbody[] _bodies; private readonly GameObject[] _colliders; private readonly ConfigurableJoint[] _joints;
        private readonly float _born, _limpAfter, _tone; private readonly int _hurt; private float _nextTone, _settleAt;
        private Vector3 _kneeAxis; private bool _kneeKnown;

        public bool Settled { get; private set; }

        private static bool Hinge(int z) => Muscles.Hinge(z);

        private Reflex _reflex; private bool _down, _skip; private float _gain = 1f; public bool Quiet;
        private Vector3[] _pos, _speed, _spin, _end, _middle; private Quaternion[] _turn; private readonly float[] _mass;
        public float FellAt { get; private set; } // when it stopped standing
        public bool Reacting => _reflex != null && !_reflex.Over && !Settled;

        public Ragdoll(Part[] parts, float height, float tone, int hurt, Death? death)
        {
            _parts = parts; int n = parts.Length;
            _mass = new float[n]; FellAt = Time.time; _bodies = new Rigidbody[n]; _colliders = new GameObject[n]; _joints = new ConfigurableJoint[n];
            _born = Time.time; _limpAfter = Muscles.Limp(tone); _tone = tone; _hurt = hurt; _settleAt = _born + 4.5f;

            int layer = Effects.RagdollLayer;
            for (int z = 0; z < n; z++) if (parts[z].Exists) AddBody(z, layer, height);

            Vector3 up = Geo.V(0f, 1f, 0f), right = Geo.V(1f, 0f, 0f);
            if (parts[7].Exists && parts[9].Exists) right = Geo.Norm(Geo.Sub(parts[9].A, parts[7].A));
            else if (parts[3].Exists && parts[5].Exists) right = Geo.Norm(Geo.Sub(parts[5].A, parts[3].A));
            if (parts[0].Exists) up = Geo.Norm(Geo.Sub(parts[0].B, parts[0].A));
            Vector3 forward = Geo.Norm(Geo.Cross(right, up));

            for (int z = 1; z < n; z++) if (parts[z].Exists) AddJoint(z, forward, up, right);
            if (death is Death d)
            {
                _pos = new Vector3[n]; _speed = new Vector3[n]; _spin = new Vector3[n]; _end = new Vector3[n]; _middle = new Vector3[n]; _turn = new Quaternion[n];
                for (int z = 0; z < n; z++)
                {
                    if (!parts[z].Exists) continue;
                    // The bone and its body turn together, so what is known at the start stays true.
                    _pos[z] = parts[z].Bone.position; _turn[z] = parts[z].Bone.rotation;
                    _end[z] = ToLocal(z, parts[z].B); _middle[z] = ToLocal(z, _bodies[z].worldCenterOfMass);
                }
                _reflex = new Reflex(this, d);
                _settleAt = MathF.Max(_settleAt, _born + _reflex.Life + 1f);
            }
            Tone(0f);
        }

        // ---- what the reflexes need: read once per step, because every question to the game takes time

        public bool Has(int z) => _parts[z].Exists && _bodies[z] != null;
        public Vector3 A(int z) => _pos[z];
        public Vector3 B(int z) => ToWorld(z, _end[z]);
        public Vector3 ToWorld(int z, Vector3 local) => Geo.Add(_pos[z], Geo.Rotate(_turn[z], local));
        public Vector3 ToLocal(int z, Vector3 world) { Quaternion q = _turn[z]; q.x = -q.x; q.y = -q.y; q.z = -q.z; return Geo.Rotate(q, Geo.Sub(world, _pos[z])); }
        public Vector3 Spin(int z) => _spin[z];
        public Vector3 SpeedAt(int z, Vector3 at) => Geo.Add(_speed[z], Geo.Cross(_spin[z], Geo.Sub(at, ToWorld(z, _middle[z]))));
        public float Mass(int z) => _mass[z];
        public void Push(int z, Vector3 force, Vector3 at) => _bodies[z].AddForceAtPosition(_gain == 1f ? force : Geo.Mul(force, _gain), at, ForceMode.Force);
        public void Twist(int z, Vector3 torque) => _bodies[z].AddTorque(_gain == 1f ? torque : Geo.Mul(torque, _gain), ForceMode.Force);
        public bool Floor(Vector3 from, float down, out float y)
        {
            bool hit = Physics.Raycast(from, Geo.V(0f, -1f, 0f), out var floor, down, Effects.StainMask, QueryTriggerInteraction.Ignore);
            y = hit ? floor.point.y : 0f;
            return hit;
        }

        public void FixedTick(float dt)
        {
            if (_reflex == null || Settled) return;
            // On fast headsets every second step, twice as strong: the same push for half the time.
            if (dt < 0.0125f && !_reflex.Over) { _skip = !_skip; if (_skip) return; dt *= 2f; _gain = 2f; } else _gain = 1f;
            if (!_reflex.Over)
            {
                Guard.Step(Guard.Reflexes, "moving a body");
                for (int z = 0; z < _bodies.Length; z++)
                {
                    var b = _bodies[z];
                    if (!Has(z)) continue;
                    if (!Geo.Alive(b)) { _reflex = null; return; }
                    _pos[z] = b.position; _turn[z] = b.rotation; _speed[z] = b.velocity; _spin[z] = b.angularVelocity;
                }
                _reflex.Tick(dt);
                Guard.Done(Guard.Reflexes);
            }
            if (!_down && !_reflex.Standing)
            {
                _down = true; FellAt = Time.time;
                if (!Quiet) Mod.Log.Msg($"Fell after {_reflex.Age:0.0} s and {_reflex.Steps} steps: {_reflex.Why} (hit in zone {_hurt})");
            }
        }

        private void AddBody(int z, int layer, float height)
        {
            ref var p = ref _parts[z];
            var body = p.Bone.gameObject.GetComponent<Rigidbody>();
            if (!Geo.Alive(body)) body = p.Bone.gameObject.AddComponent<Rigidbody>();
            _bodies[z] = body;
            body.isKinematic = false; body.useGravity = true;
            body.mass = p.Mass; _mass[z] = p.Mass; body.drag = 0.02f; body.angularDrag = 0.5f;
            body.maxDepenetrationVelocity = 0.6f; // parts that start inside each other ease apart instead of popping
            body.solverIterations = 14; body.solverVelocityIterations = 4;

            // A child of its own, so the capsule can lie along the bone whichever way the bone points, and undo its scale.
            var holder = new GameObject("GoreCollider") { layer = layer };
            _colliders[z] = holder;
            holder.transform.SetParent(p.Bone, false);
            Vector3 s = p.Bone.lossyScale;
            holder.transform.localScale = Geo.V(1f / Safe(s.x), 1f / Safe(s.y), 1f / Safe(s.z));
            float radius = p.Radius * 0.85f;
            Lay(holder, p.A, p.B, radius, z <= Chest ? radius : radius * 1.2f);

            // Feet and hands move with the shin and forearm, but they do touch the floor.
            if (Geo.Alive(p.Tip) && Hinge(z))
            {
                var end = new GameObject("GoreCollider") { layer = layer };
                end.transform.SetParent(holder.transform, false);
                Vector3 tip = p.Tip.position;
                if (Geo.Dist(tip, p.B) < 0.01f) tip = Geo.Along(p.B, Geo.Norm(Geo.Sub(p.B, p.A)), height * 0.05f);
                Lay(end, p.B, tip, height * 0.02f, height * 0.04f);
            }

            body.velocity = p.Speed;
        }

        private static void Lay(GameObject go, Vector3 a, Vector3 b, float radius, float extra)
        {
            go.transform.rotation = Quaternion.LookRotation(Geo.Norm(Geo.Sub(b, a)));
            go.transform.position = Geo.Mul(Geo.Add(a, b), 0.5f);
            var c = go.AddComponent<CapsuleCollider>();
            c.direction = 2; c.radius = radius; c.height = Geo.Dist(a, b) + extra;
            c.sharedMaterial = Art.SkinPhysics;
        }

        private void AddJoint(int z, Vector3 forward, Vector3 up, Vector3 right)
        {
            int parent = _parts[z].Parent;
            while (parent > 0 && _bodies[parent] == null) parent = _parts[parent].Parent;
            if (parent < 0 || _bodies[parent] == null) return;

            var bone = _parts[z].Bone;
            var j = bone.gameObject.AddComponent<ConfigurableJoint>();
            _joints[z] = j;
            j.connectedBody = _bodies[parent];
            j.anchor = default;
            j.xMotion = j.yMotion = j.zMotion = ConfigurableJointMotion.Locked;
            j.angularXMotion = j.angularYMotion = j.angularZMotion = ConfigurableJointMotion.Limited;
            j.rotationDriveMode = RotationDriveMode.Slerp;

            Vector3 along = Geo.Norm(Geo.Sub(_parts[z].B, _parts[z].A));
            if (Hinge(z) && parent == _parts[z].Parent)
            {
                // Knees fold backward, elbows forward, and neither goes past straight.
                bool knee = z >= FirstLeg;
                Vector3 upper = Geo.Norm(Geo.Sub(_parts[parent].B, _parts[parent].A));
                Vector3 axis = Bend(upper, along, forward, up, right, knee, out float bent);
                float most = knee ? 140f : 145f;
                j.axis = bone.InverseTransformDirection(axis);
                j.secondaryAxis = bone.InverseTransformDirection(Geo.AnyPerpendicular(axis));
                j.lowAngularXLimit = Limit(-Math.Clamp(most - bent, 0f, 170f)); // joints count the other way around
                j.highAngularXLimit = Limit(Math.Clamp(bent, 0f, 170f));
                j.angularYLimit = Limit(4f); j.angularZLimit = Limit(4f);
                if (z == 8) { _kneeAxis = _parts[parent].Bone.InverseTransformDirection(axis); _kneeKnown = true; }
            }
            else
            {
                float swing = Muscles.Swing(z), twist = Muscles.Twist(z);
                j.axis = bone.InverseTransformDirection(along);
                j.secondaryAxis = bone.InverseTransformDirection(Geo.AnyPerpendicular(along));
                j.lowAngularXLimit = Limit(-twist); j.highAngularXLimit = Limit(twist);
                j.angularYLimit = Limit(swing); j.angularZLimit = Limit(swing);
            }

            j.enablePreprocessing = false;
            j.projectionMode = JointProjectionMode.PositionAndRotation;
            j.projectionDistance = 0.04f; j.projectionAngle = 12f;
        }

        // The axis a knee or elbow turns around when it bends further, and how far it is bent already.
        internal static Vector3 Bend(Vector3 upper, Vector3 lower, Vector3 forward, Vector3 up, Vector3 right, bool knee, out float bent)
        {
            Vector3 toward = knee ? Geo.V(-forward.x - up.x * 0.3f, -forward.y - up.y * 0.3f, -forward.z - up.z * 0.3f) : Geo.V(forward.x + up.x * 0.3f, forward.y + up.y * 0.3f, forward.z + up.z * 0.3f);
            Vector3 usual = Geo.Cross(upper, toward);
            usual = Geo.Len(usual) > 0.05f ? Geo.Norm(usual) : Geo.Mul(right, knee ? 1f : -1f);

            Vector3 now = Geo.Cross(upper, lower);
            bent = MathF.Acos(Math.Clamp(Geo.Dot(upper, lower), -1f, 1f)) * 57.29578f;
            if (bent < 12f) { bent = MathF.Max(0f, bent); return usual; }
            now = Geo.Norm(now);
            // Bent the wrong way already: the recording's tracking was off. Keep the real direction and let it straighten.
            if (knee && Geo.Dot(now, usual) < -0.2f) { bent = 0f; return usual; }
            return now;
        }

        private static float Safe(float s) => MathF.Abs(s) < 0.0001f ? 0.0001f : s;
        private static SoftJointLimit Limit(float degrees) { SoftJointLimit l = default; l.m_Limit = degrees; return l; }

        private void Tone(float age)
        {
            for (int z = 1; z < _joints.Length; z++)
            {
                if (!Geo.Alive(_joints[z])) continue;
                float tone = Muscles.Hold(z, _hurt, age, _limpAfter, _tone, _reflex);
                JointDrive d = default;
                d.m_PositionSpring = Muscles.Strength(z) * tone; d.m_PositionDamper = Muscles.Damping(z) * (1f + tone); d.m_MaximumForce = 100000f;
                _joints[z].slerpDrive = d;
            }
        }

        public void Tick(float now)
        {
            if (Settled) return;
            if (_nextTone >= 0f && now >= _nextTone)
            {
                _nextTone = now + 0.08f;
                float age = now - _born;
                if (age > _limpAfter * 1.25f && (_reflex == null || _reflex.Over)) _nextTone = -1f;
                Tone(age);
            }

            if (!_checked && _kneeKnown && now > _born + 2f)
            {
                _checked = true;
                if (_bodies[7] != null && _bodies[8] != null)
                {
                    Vector3 hip = _parts[7].Bone.position, knee = _parts[8].Bone.position, foot = _parts[8].Tip != null && Geo.Alive(_parts[8].Tip.parent) ? _parts[8].Tip.parent.position : knee;
                    Vector3 u = Geo.Norm(Geo.Sub(knee, hip)), l = Geo.Norm(Geo.Sub(foot, knee));
                    float bent = MathF.Acos(Math.Clamp(Geo.Dot(u, l), -1f, 1f)) * 57.29578f * MathF.Sign(Geo.Dot(Geo.Cross(u, l), _parts[7].Bone.TransformDirection(_kneeAxis)));
                    Mod.Log.Msg($"Knee check: bent {bent:0} degrees (should be about 0 to 140)");
                }
            }

            if (now < _settleAt) return;
            // Freeze only what already lies still, or it would hang in the air.
            _settleAt = now + 0.5f;
            if (now < _born + 20f)
                foreach (var b in _bodies) if (Geo.Alive(b) && Geo.Len(b.velocity) > 0.12f) return;
            Settle();
        }

        // Still bodies cost nothing.
        public void Settle() => Move(false);

        private void Move(bool moving)
        {
            Settled = !moving;
            foreach (var b in _bodies) if (Geo.Alive(b)) b.isKinematic = !moving;
        }

        public void Push(int zone, Vector3 point, Vector3 dir, float momentum)
        {
            var b = _bodies[zone];
            if (!Geo.Alive(b)) return;
            if (Time.time > _born + 0.1f) _reflex?.Struck(zone);
            if (Settled) Move(true);
            _settleAt = MathF.Max(_settleAt, Time.time + 3f);
            b.AddForceAtPosition(Geo.Mul(dir, momentum), point, ForceMode.Impulse);
        }

        public void Remove(int z)
        {
            if (Geo.Alive(_joints[z])) UnityEngine.Object.DestroyImmediate(_joints[z]);
            if (Geo.Alive(_colliders[z])) UnityEngine.Object.DestroyImmediate(_colliders[z]);
            if (Geo.Alive(_bodies[z])) UnityEngine.Object.DestroyImmediate(_bodies[z]);
            _joints[z] = null; _colliders[z] = null; _bodies[z] = null; _parts[z].Exists = false;
        }

        public void RemoveAll() { for (int z = _parts.Length - 1; z >= 0; z--) Remove(z); Settled = true; }
    }
}
