using System;
using System.Collections.Generic;
using UnityEngine;

namespace QuestShade
{
    public enum ShotKind { FreeCam, FirstPerson, ThirdPerson, Chest, TimelineCam }
    public enum ShotWay { Glide, Linear, Cut }

    // The camera half of the Timeline studio: camera keyframes pinned to exact moments of a Timeline recording.
    //  - Free cam: a place in the world. Several in a row become one move that passes every spot at exactly its own time.
    //  - First person / third person / chest: rides on one of the recorded people, from its time until the next keyframe, like a cut in an edit.
    internal static class Director
    {
        // Way: how a free cam keyframe gets to the next one. Actor: which recorded person (-1 = the one recorded last).
        public struct Shot { public float T; public ShotKind Kind; public Vector3 Pos; public Quaternion Rot; public float Fov; public ShotWay Way; public int Actor; }
        public static readonly List<Shot> Shots = new List<Shot>();
        public static int Version { get; private set; }

        public static Func<Transform> LiveHead;
        private static Quaternion _headFix = Quaternion.identity;
        private static float _nextLearn; private static int _learnId; private static string _learnName;
        // How the head bone of each avatar sits, by the avatar's name. Kept with the saved edit.
        public static readonly Dictionary<string, Quaternion> HeadFixes = new Dictionary<string, Quaternion>();

        public static readonly Color[] KindColor =
        {
            new Color(1f, 0.62f, 0.15f), new Color(0.35f, 0.85f, 1f), new Color(0.55f, 1f, 0.45f), new Color(1f, 0.45f, 0.6f), new Color(0.85f, 0.75f, 1f),
        };
        public static readonly string[] KindName = { "Free cam", "First person", "Third person", "Chest cam", "Timeline's camera" };

        // Learn which way your avatar's head bone faces relative to your eyes, so first person on the recorded you looks
        // where you looked (head bone axes differ between avatars). Learned during normal play.
        public static void LearnHeadFix(Transform hmd, bool ragdolled)
        {
            if (ragdolled || hmd == null || LiveHead == null || Time.unscaledTime < _nextLearn) return;
            _nextLearn = Time.unscaledTime + 1f;
            try
            {
                var h = LiveHead(); if (h == null) return;
                _headFix = Quaternion.Inverse(h.rotation) * hmd.rotation;
                var av = Shadows.Avatar != null ? Shadows.Avatar() : null; if (av == null) return;
                int id = av.GetInstanceID();
                if (id != _learnId) { _learnId = id; _learnName = AvatarName(av); }
                HeadFixes[_learnName] = _headFix;
            }
            catch { }
        }
        public static string AvatarName(Transform av) => av.gameObject.name.Replace("(Clone)", "").Trim();

        // Puts a keyframe in, in order of time. One at the same moment gets replaced. Returns where it ended up.
        public static int Add(Shot s)
        {
            s.T = Mathf.Max(0f, s.T);
            Shots.RemoveAll(x => Mathf.Abs(x.T - s.T) < 0.05f);
            int at = 0; while (at < Shots.Count && Shots[at].T < s.T) at++;
            Shots.Insert(at, s); Version++;
            return at;
        }
        // Jump cut: the camera stays with the keyframe before this one until its time, then it's here from one picture to the next.
        public static int AddCut(Shot s)
        {
            int at = Add(s);
            if (at > 0 && Shots[at - 1].Kind == ShotKind.FreeCam) { var before = Shots[at - 1]; before.Way = ShotWay.Cut; Shots[at - 1] = before; }
            return at;
        }
        public static int Change(int i, Shot s)
        {
            if (i < 0 || i >= Shots.Count) return -1;
            Shots.RemoveAt(i);
            return Add(s);
        }
        public static void RemoveAt(int i) { if (i >= 0 && i < Shots.Count) { Shots.RemoveAt(i); Version++; } }
        public static void Clear() { if (Shots.Count == 0) return; Shots.Clear(); Version++; }

        public static string Clock(float t)
        {
            int tenths = Mathf.RoundToInt(Mathf.Max(0f, t) * 10f);
            return $"{tenths / 600}:{tenths / 10 % 60:00}.{tenths % 10}";
        }

        private static int Active(float t)
        {
            int i = -1;
            for (int k = 0; k < Shots.Count; k++) { if (Shots[k].T <= t + 1e-4f) i = k; else break; }
            return i < 0 && Shots.Count > 0 ? 0 : i;
        }

        // Does the camera travel from this keyframe to the next one (instead of staying put until it)?
        public static bool Moves(int i) => i >= 0 && i + 1 < Shots.Count && Shots[i].Kind == ShotKind.FreeCam && Shots[i + 1].Kind == ShotKind.FreeCam && Shots[i].Way != ShotWay.Cut;
        private static bool Glides(int i) => Moves(i) && Shots[i].Way == ShotWay.Glide;

        // The camera at Timeline second t. False = no keyframe applies (the camera does whatever it normally does).
        public static bool Eval(float t, Config cfg, Camera timelineCam, out Vector3 pos, out Quaternion rot, out float fov)
        {
            pos = default; rot = Quaternion.identity; fov = 0f;
            int i = Active(t);
            if (i < 0) return false;
            var s = Shots[i];
            switch (s.Kind)
            {
                case ShotKind.FreeCam:
                    if (Moves(i) && t > s.T) Travel(i, t, out pos, out rot, out fov);
                    else { pos = s.Pos; rot = s.Rot; fov = s.Fov; }
                    return true;
                case ShotKind.TimelineCam:
                    if (timelineCam == null) return false;
                    try { var ct = timelineCam.transform; pos = ct.position; rot = ct.rotation; fov = timelineCam.fieldOfView; return true; }
                    catch { return false; }
                default: return OnActor(s, cfg, out pos, out rot, out fov);
            }
        }

        private static void Travel(int i, float t, out Vector3 pos, out Quaternion rot, out float fov)
        {
            Shot s = Shots[i], n = Shots[i + 1];
            float h = Mathf.Max(0.01f, n.T - s.T), u = Mathf.Clamp01((t - s.T) / h);
            if (s.Way == ShotWay.Linear) { pos = Vector3.Lerp(s.Pos, n.Pos, u); rot = Quaternion.Slerp(s.Rot, n.Rot, u); fov = Mathf.Lerp(s.Fov, n.Fov, u); return; }

            // One flowing move through all keyframes in a row: it speeds up at the first, slows down at the last, and passes the ones in
            // between without stopping. Each keyframe still gets reached at exactly its own time.
            bool from = Glides(i - 1), on = Glides(i + 1);
            Shot p = from ? Shots[i - 1] : s, q = on ? Shots[i + 2] : n;
            float hp = Mathf.Max(0.01f, s.T - p.T), hq = Mathf.Max(0.01f, q.T - n.T);
            pos = Hermite(s.Pos, from ? Slope(p.Pos, s.Pos, n.Pos, hp, h) : Vector3.zero, n.Pos, on ? Slope(s.Pos, n.Pos, q.Pos, h, hq) : Vector3.zero, h, u);
            Vector3 fs = new Vector3(s.Fov, 0f, 0f), fn = new Vector3(n.Fov, 0f, 0f);
            fov = Mathf.Clamp(Hermite(fs, from ? Slope(new Vector3(p.Fov, 0f, 0f), fs, fn, hp, h) : Vector3.zero, fn, on ? Slope(fs, fn, new Vector3(q.Fov, 0f, 0f), h, hq) : Vector3.zero, h, u).x, 5f, 150f);

            // Turning is worked out in left/right, up/down and roll, so the horizon stays level between two level keyframes. Looking almost
            // straight up or down has no left and right any more: there it takes the shortest turn instead.
            Vector3 es = Angles(s.Rot), en = Near(es, Angles(n.Rot));
            if (Mathf.Abs(es.x) > 80f || Mathf.Abs(en.x) > 80f) { rot = Quaternion.Slerp(s.Rot, n.Rot, u * u * (3f - 2f * u)); return; }
            Vector3 ep = from ? Near(es, Angles(p.Rot)) : es, eq = on ? Near(en, Angles(q.Rot)) : en;
            rot = Quaternion.Euler(Hermite(es, from ? Slope(ep, es, en, hp, h) : Vector3.zero, en, on ? Slope(es, en, eq, h, hq) : Vector3.zero, h, u));
        }

        // How fast the camera goes through the middle one of three keyframes. Coming from or going to a slow stretch it takes that one easy,
        // or it would shoot far past the keyframe.
        internal static Vector3 Slope(Vector3 a, Vector3 b, Vector3 c, float hab, float hbc)
        {
            Vector3 v0 = (b - a) / hab, v1 = (c - b) / hbc;
            var m = (v0 * hbc + v1 * hab) / (hab + hbc);
            float most = 3f * Mathf.Min(v0.magnitude, v1.magnitude), len = m.magnitude;
            return len > most ? m * (len > 1e-6f ? most / len : 0f) : m;
        }
        internal static Vector3 Hermite(Vector3 a, Vector3 ma, Vector3 b, Vector3 mb, float h, float u)
        {
            float u2 = u * u, u3 = u2 * u;
            return a * (2f * u3 - 3f * u2 + 1f) + ma * (h * (u3 - 2f * u2 + u)) + b * (3f * u2 - 2f * u3) + mb * (h * (u3 - u2));
        }
        private static Vector3 Angles(Quaternion q)
        {
            var e = q.eulerAngles;
            return new Vector3(Mathf.DeltaAngle(0f, e.x), Mathf.DeltaAngle(0f, e.y), Mathf.DeltaAngle(0f, e.z));
        }
        // The same angles, written so that they lie the short way round from a.
        private static Vector3 Near(Vector3 a, Vector3 b) => new Vector3(a.x + Mathf.DeltaAngle(a.x, b.x), a.y + Mathf.DeltaAngle(a.y, b.y), a.z + Mathf.DeltaAngle(a.z, b.z));

        private static bool OnActor(Shot s, Config cfg, out Vector3 pos, out Quaternion rot, out float fov)
        {
            pos = default; rot = Quaternion.identity; fov = s.Fov;
            var head = TimelineLink.PlaybackBone(TimelineLink.Head, s.Actor);
            if (head == null) return false; // nobody to film yet
            var name = TimelineLink.AvatarOf(s.Actor);
            var hr = head.rotation * (name != null && HeadFixes.TryGetValue(name, out var fix) ? fix : _headFix);
            var fwd = Vector3.ProjectOnPlane(hr * Vector3.forward, Vector3.up);
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            var right = Vector3.Cross(Vector3.up, fwd);
            if (s.Kind == ShotKind.FirstPerson)
            {
                pos = head.position + hr * new Vector3(0f, 0.03f, 0.09f);
                rot = hr;
            }
            else if (s.Kind == ShotKind.ThirdPerson)
            {
                pos = head.position - fwd * cfg.ThirdPersonDistance + Vector3.up * cfg.ThirdPersonHeight + right * cfg.ThirdPersonSide;
                rot = Quaternion.LookRotation(head.position + fwd * 1.5f - pos, Vector3.up);
            }
            else
            {
                var chest = TimelineLink.PlaybackBone(TimelineLink.Chest, s.Actor);
                var c = chest != null ? chest.position : head.position - Vector3.up * 0.35f;
                pos = c + fwd * 0.2f + Vector3.up * 0.05f;
                rot = Quaternion.LookRotation(fwd, Vector3.up) * Quaternion.Euler(5f, 0f, 0f);
            }
            return true;
        }
    }
}
