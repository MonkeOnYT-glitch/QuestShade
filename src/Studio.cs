using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace QuestShade
{
    // Everything a keyframe can animate, next to the camera itself.
    internal enum Fx { Fringe, Saturation, Brightness, Zoom, Shake, Fade, Flash, Vignette, Glow, Glitch, Static, Grain, OldTv, ScanLines, Bulge, RedPulse, Blocky }

    // The effects half of the Timeline studio: every effect has its own track of keyframes, and its strength glides from one to the next.
    // Everything is added on top of the preset, so 0 always means "just the preset".
    internal static class Studio
    {
        // Hold: stay at this value until the next keyframe, then jump (instead of gliding there).
        public struct Key { public float T, V; public bool Hold; }

        public sealed class Track
        {
            public readonly Fx Id; public readonly string Name, Tip; public readonly Color Color;
            public readonly float Min, Max, Hit, Length;
            public readonly List<Key> Keys = new List<Key>();
            public Track(Fx id, string name, Color color, float min, float max, float hit, float length, string tip) { Id = id; Name = name; Color = color; Min = min; Max = max; Hit = hit; Length = length; Tip = tip; }
        }

        public const int Count = 17;
        public static readonly Track[] Tracks =
        {
            new Track(Fx.Fringe, "Colour fringe", new Color(1f, 0.4f, 0.75f), 0f, 1f, 0.7f, 0.5f, "Red and blue pull apart towards the edges."),
            new Track(Fx.Saturation, "Saturation", new Color(1f, 0.55f, 0.25f), -1f, 2f, 1f, 0.6f, "Below 0 drains the colour (-1 = black and white), above 0 makes it pop."),
            new Track(Fx.Brightness, "Brightness", new Color(1f, 0.9f, 0.45f), -1f, 1f, 0.6f, 0.4f, "Below 0 = darker, above 0 = brighter."),
            new Track(Fx.Zoom, "Zoom punch", new Color(0.45f, 0.9f, 1f), -1f, 1f, 0.35f, 0.4f, "Above 0 zooms in, below 0 zooms out. Works on every camera keyframe."),
            new Track(Fx.Shake, "Camera shake", new Color(0.7f, 0.85f, 1f), 0f, 1f, 0.6f, 0.6f, "Shakes the camera."),
            new Track(Fx.Fade, "Fade to black", new Color(0.65f, 0.65f, 0.7f), 0f, 1f, 1f, 0.6f, "1 = completely black."),
            new Track(Fx.Flash, "White flash", Color.white, 0f, 1f, 1f, 0.35f, "1 = completely white."),
            new Track(Fx.Vignette, "Dark edges", new Color(0.7f, 0.6f, 1f), 0f, 1f, 0.6f, 0.8f, "Darkens the edges of the picture."),
            new Track(Fx.Glow, "Glow", new Color(1f, 0.85f, 0.5f), 0f, 1f, 0.8f, 0.5f, "More glow around bright things."),
            new Track(Fx.Glitch, "Glitch", new Color(0.4f, 1f, 0.8f), 0f, 1f, 0.8f, 0.4f, "Rows of the picture jump sideways."),
            new Track(Fx.Static, "TV static", new Color(0.8f, 0.8f, 0.8f), 0f, 1f, 0.7f, 0.4f, "Heavy noise."),
            new Track(Fx.Grain, "Film grain", new Color(0.85f, 0.8f, 0.7f), 0f, 1f, 0.6f, 1f, "Fine grain, like old film."),
            new Track(Fx.OldTv, "Old TV curve", new Color(0.55f, 0.8f, 0.6f), 0f, 1f, 0.6f, 1f, "Bends the picture like an old TV."),
            new Track(Fx.ScanLines, "TV lines", new Color(0.5f, 0.9f, 0.65f), 0f, 1f, 0.7f, 1f, "Lines across the picture, with a bar rolling through."),
            new Track(Fx.Bulge, "Bulge / pinch", new Color(0.6f, 0.75f, 1f), -1f, 1f, 0.8f, 0.35f, "Above 0 bulges out, below 0 pinches in."),
            new Track(Fx.RedPulse, "Red pulse", new Color(1f, 0.3f, 0.3f), 0f, 1f, 0.8f, 0.7f, "Red, blurry edges, like getting hurt."),
            new Track(Fx.Blocky, "Fewer colours", new Color(0.95f, 0.6f, 1f), 0f, 1f, 0.8f, 0.5f, "Steps instead of smooth colours."),
        };
        public static Track Of(Fx f) => Tracks[(int)f];

        public static int Version { get; private set; }
        public static int KeyCount { get { int n = 0; foreach (var t in Tracks) n += t.Keys.Count; return n; } }

        public static float At(Track track, float t)
        {
            var k = track.Keys; int n = k.Count;
            if (n == 0) return 0f;
            if (t <= k[0].T) return k[0].V;
            if (t >= k[n - 1].T) return k[n - 1].V;
            int i = 0; while (i + 1 < n && k[i + 1].T <= t) i++;
            Key a = k[i], b = k[i + 1];
            if (a.Hold) return a.V;
            float u = Mathf.Clamp01((t - a.T) / Mathf.Max(0.001f, b.T - a.T));
            return Mathf.Lerp(a.V, b.V, u * u * (3f - 2f * u));
        }

        // All effects at this moment. False = nothing going on, the picture is just the preset.
        public static bool Eval(float t, float[] into)
        {
            bool any = false;
            for (int i = 0; i < Tracks.Length; i++) { float v = At(Tracks[i], t); into[i] = v; any |= v > 0.0005f || v < -0.0005f; }
            return any;
        }

        private const float Same = 0.03f; // closer together than this is the same moment
        public static int Set(Track track, float t, float v, bool hold = false)
        {
            t = Mathf.Max(0f, t);
            var k = track.Keys;
            k.RemoveAll(x => Mathf.Abs(x.T - t) < Same);
            int at = 0; while (at < k.Count && k[at].T < t) at++;
            k.Insert(at, new Key { T = t, V = Mathf.Clamp(v, track.Min, track.Max), Hold = hold }); Version++;
            return at;
        }
        public static int Change(Track track, int i, float t, float v, bool hold)
        {
            if (i < 0 || i >= track.Keys.Count) return -1;
            track.Keys.RemoveAt(i);
            return Set(track, t, v, hold);
        }
        public static void RemoveAt(Track track, int i) { if (i >= 0 && i < track.Keys.Count) { track.Keys.RemoveAt(i); Version++; } }
        public static void Clear(Track track) { if (track.Keys.Count == 0) return; track.Keys.Clear(); Version++; }
        public static void Clear() { foreach (var t in Tracks) Clear(t); }

        // A quick hit: jumps to the strength at t and glides back to what it would have been anyway.
        public static void Hit(Track track, float t, float v, float length)
        {
            const float Up = 0.05f;
            length = Mathf.Max(0.1f, length); t = Mathf.Max(0f, t);
            float before = At(track, t - Up), after = At(track, t + length);
            track.Keys.RemoveAll(x => x.T > t - Up - Same && x.T < t + length + Same);
            if (t >= Up) Set(track, t - Up, before);
            Set(track, t, v); Set(track, t + length, after);
        }

        // ---- One small text file per saved Timeline scene, next to QuestShade's other settings.
        private static string FileOf(string scene)
        {
            var sb = new StringBuilder();
            foreach (char c in scene) sb.Append(Array.IndexOf(Path.GetInvalidFileNameChars(), c) >= 0 || c == '/' || c == '\\' ? '_' : c);
            return Path.Combine(Config.Root, "Timeline edits", sb + ".txt");
        }
        private static string F(float v) => v.ToString("0.#####", CultureInfo.InvariantCulture);

        internal static string Write()
        {
            var sb = new StringBuilder("QuestShade edit 1\n");
            foreach (var s in Director.Shots)
                sb.Append($"camera {F(s.T)} {s.Kind} {s.Way} {s.Actor} {F(s.Pos.x)} {F(s.Pos.y)} {F(s.Pos.z)} {F(s.Rot.x)} {F(s.Rot.y)} {F(s.Rot.z)} {F(s.Rot.w)} {F(s.Fov)}\n");
            foreach (var t in Tracks) foreach (var k in t.Keys) sb.Append($"effect {t.Id} {F(k.T)} {F(k.V)} {(k.Hold ? "hold" : "glide")}\n");
            foreach (var h in Director.HeadFixes) sb.Append($"head {F(h.Value.x)} {F(h.Value.y)} {F(h.Value.z)} {F(h.Value.w)} {h.Key}\n");
            return sb.ToString();
        }

        // Lines it doesn't know (from a newer version) are skipped.
        internal static void Read(string text)
        {
            Director.Clear(); Clear();
            foreach (var raw in text.Split('\n'))
            {
                var p = raw.Trim().Split(' ');
                float N(int i) => float.Parse(p[i], NumberStyles.Float, CultureInfo.InvariantCulture);
                try
                {
                    if (p[0] == "camera" && p.Length >= 13)
                    {
                        var q = new Quaternion(N(8), N(9), N(10), N(11));
                        if (Mathf.Abs(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w - 1f) > 0.1f) q = Quaternion.identity;
                        Director.Add(new Director.Shot { T = N(1), Kind = Enum.Parse<ShotKind>(p[2]), Way = Enum.Parse<ShotWay>(p[3]), Actor = int.Parse(p[4], CultureInfo.InvariantCulture), Pos = new Vector3(N(5), N(6), N(7)), Rot = q.normalized, Fov = Mathf.Clamp(N(12), 5f, 150f) });
                    }
                    else if (p[0] == "effect" && p.Length >= 5) Set(Of(Enum.Parse<Fx>(p[1])), N(2), N(3), p[4] == "hold");
                    else if (p[0] == "head" && p.Length >= 6) Director.HeadFixes[string.Join(" ", p, 5, p.Length - 5)] = new Quaternion(N(1), N(2), N(3), N(4)).normalized;
                }
                catch (Exception e) { Mod.Log.Warning($"Studio: skipped a line of the saved edit ({raw.Trim()}): {e.Message}"); }
            }
        }

        public static void Save(string scene)
        {
            try
            {
                var f = FileOf(scene); Directory.CreateDirectory(Path.GetDirectoryName(f));
                File.WriteAllText(f + ".new", Write()); File.Copy(f + ".new", f, true); File.Delete(f + ".new");
                Mod.Log.Msg($"Studio: edit saved with '{scene}' ({Director.Shots.Count} camera, {KeyCount} effect keyframes)");
            }
            catch (Exception e) { Mod.Log.Warning("Studio: couldn't save the edit: " + e.Message); }
        }
        public static void Load(string scene)
        {
            try
            {
                var f = FileOf(scene);
                if (File.Exists(f)) Read(File.ReadAllText(f)); else { Director.Clear(); Clear(); }
                Mod.Log.Msg($"Studio: '{scene}' loaded with {Director.Shots.Count} camera and {KeyCount} effect keyframes");
            }
            catch (Exception e) { Mod.Log.Warning("Studio: couldn't load the edit: " + e.Message); }
        }
    }
}
