using System;
using System.Collections.Generic;
using System.Reflection;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using UnityEngine;

namespace QuestShade
{
    // The wire to Timeline, which records people, props and voices and plays them back. It comes with QuestShade (see TimelineHost), but your own
    // Timeline mod works too: everything goes through reflection, so any version is fine and QuestShade also runs without one.
    internal static class TimelineLink
    {
        private static bool _searched, _found, _camWarned;
        private static FieldInfo _playing, _recording, _paused;
        private static Type _ccType; private static FieldInfo _ccCamera;
        private static MethodInfo _tryCast;
        private static Camera _cam; private static float _nextCamFind;

        public static bool Installed => Find();
        public static string Missing => TimelineHost.Why ?? "Timeline isn't running (see the log)";

        private static bool Find()
        {
            if (_searched) return _found;
            _searched = true;
            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (asm.GetName().Name != "Timeline") continue;
                    const BindingFlags S = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                    const BindingFlags I = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                    var wp = asm.GetType("Timeline.WorldRecording.WorldPlayer");
                    _playing = wp?.GetField("playing", S); _recording = wp?.GetField("recording", S); _paused = wp?.GetField("paused", S);
                    _ccType = asm.GetType("Timeline.CameraRelated.CameraController");
                    _ccCamera = _ccType?.GetField("camera", I);
                    // Studio controls: play / pause / go to a moment, the length, and the recorded people.
                    _playHead = wp?.GetField("playHead", S); _instance = wp?.GetField("Instance", S);
                    _length = wp?.GetField("totalSceneLength", I);
                    _play = wp?.GetMethod("Play", I); _pause = wp?.GetMethod("Pause", I); _updateScene = wp?.GetMethod("UpdateScene", I);
                    _recorders = wp?.GetField("playbackRecorders", I);
                    _playsItself = wp?.GetMethod("BeginPreparing", I) != null; // Timeline Overhaul 0.6 or newer
                    _rigType = asm.GetType("Timeline.WorldRecording.Recorders.RigmanagerRecorder");
                    _getBone = _rigType?.GetMethod("GetBoneTransform", I);
                    _playbackAvatar = _rigType?.GetField("currentPlaybackAvatar", I);
                    _voice = _rigType?.GetField("voiceSource", I); _getName = _rigType?.GetMethod("GetName", I, null, Type.EmptyTypes, null);
                    _track = asm.GetType("Timeline.Settings.GlobalSettings")?.GetField("referenceTrackName", S);
                    _loadTrack = asm.GetType("Timeline.Audio.TimelineAudioManager")?.GetMethod("AttemptLoad", S);
                    var save = asm.GetType("Timeline.Serialization.SaveManager");
                    _onSaved = save?.GetField("Saved", S); _onLoaded = save?.GetField("Loaded", S); // only in the built-in one
                    _holder = asm.GetType("Timeline.TimelineMainClass")?.GetField("timelineHolder", S); _shut = asm.GetType("Timeline.TimelineHolder")?.GetField("isHiddenCompletely", I);
                    _found = _playing != null;
                    break;
                }
                if (_ccType != null) _tryCast = typeof(Il2CppObjectBase).GetMethod("TryCast")?.MakeGenericMethod(_ccType);
            }
            catch (Exception e) { Mod.Log.Warning("Timeline support: couldn't read Timeline: " + e.Message); _found = false; }
            Mod.Log.Msg(_found ? $"Timeline support: Timeline found{(CanDirect ? "" : ", but not everything the studio needs")}{(_playsItself ? "" : " (older version: no voices while the studio plays)")}" : "Timeline support: no Timeline");
            return _found;
        }

        private static FieldInfo _playHead, _instance, _length, _playbackAvatar, _recorders, _voice, _track, _onSaved, _onLoaded;
        private static MethodInfo _play, _pause, _updateScene, _getBone, _getName, _loadTrack;
        private static FieldInfo _holder, _shut;
        // PC: the Timeline's own screen is open in the game's window (F4).
        public static bool OnMonitor { get { try { if (!Find() || _holder == null || _shut == null) return false; var h = _holder.GetValue(null); return h != null && !(bool)_shut.GetValue(h); } catch { return false; } } }
        private static Type _rigType; private static bool _playsItself;
        private static object Instance { get { try { return _instance?.GetValue(null); } catch { return null; } } }

        public static bool CanDirect => _playHead != null && _play != null && _pause != null && _updateScene != null;
        // The scene everything is recorded in. A new one with every level.
        public static object World => Instance;

        public static float PlayHead
        {
            get { try { return _playHead != null ? (float)_playHead.GetValue(null) : 0f; } catch { return 0f; } }
        }

        public static float Length
        {
            get { try { var w = Instance; return w != null && _length != null ? (float)_length.GetValue(w) : 0f; } catch { return 0f; } }
        }

        // The recorded people only exist while playback is set up; Scrub does that, standing still.
        public static bool PeopleShown => Playing || Paused;

        // Timeline Overhaul can start in the middle, with voices and music, without loading everybody again. Older versions can't: with
        // those the studio moves the time along itself.
        public static bool PlaysItself => CanDirect && _playsItself;
        public static void Resume(float t)
        {
            try
            {
                var w = Instance; if (w == null) return;
                _playHead.SetValue(null, t); // Play keeps the time it was paused at
                _play.Invoke(w, new object[] { t, true, Music() });
            }
            catch (Exception e) { Mod.Log.Warning("Timeline support: play failed: " + Inner(e)); }
        }
        // The song picked in Timeline's settings.
        private static AudioClip Music()
        {
            try
            {
                if (_track?.GetValue(null) is not string name || name.Length == 0 || name == "None" || _loadTrack == null) return null;
                return _loadTrack.Invoke(null, new object[] { name, false }) as AudioClip;
            }
            catch (Exception e) { Mod.Log.Warning("Timeline support: couldn't load the music: " + Inner(e)); return null; }
        }

        // Jump to a moment: the recorded people and objects pose themselves there (paused).
        public static void Scrub(float t)
        {
            try
            {
                var w = Instance; if (w == null) return;
                t = Mathf.Clamp(t, 0f, Mathf.Max(0f, Length));
                if (!PeopleShown) { _play.Invoke(w, new object[] { t, true, null }); _pause.Invoke(w, null); }
                else if (Playing && !Paused) _pause.Invoke(w, null);
                _playHead.SetValue(null, t);
                _updateScene.Invoke(w, new object[] { t });
            }
            catch (Exception e) { Mod.Log.Warning("Timeline support: going to a moment failed: " + Inner(e)); }
        }

        // ---- The recorded people, in the order they were recorded.
        private static readonly List<object> _actors = new List<object>(); private static int _actorsAt = -1;
        private static List<object> Actors()
        {
            if (_actorsAt == Time.frameCount) return _actors;
            _actorsAt = Time.frameCount; _actors.Clear();
            try
            {
                var w = Instance;
                if (w != null && _rigType != null && _recorders?.GetValue(w) is System.Collections.IEnumerable list)
                    foreach (var r in list) if (r != null && _rigType.IsInstanceOfType(r)) _actors.Add(r);
            }
            catch { }
            return _actors;
        }
        public static int ActorCount => Actors().Count;
        public static string ActorName(int i)
        {
            var a = Actors(); if (i < 0) return "Newest take"; if (i >= a.Count) return "Person " + (i + 1);
            string n = null; try { n = _getName?.Invoke(a[i], null) as string; } catch { }
            return $"{i + 1}. {(string.IsNullOrEmpty(n) || n == "NO_CRATE" ? "Person" : n)}";
        }
        private static Component AvatarOf(object rec)
        {
            try { return _playbackAvatar?.GetValue(rec) is Component c && c != null ? c : null; } catch { return null; }
        }
        // -1 (or somebody who was deleted): the newest one who is there.
        private static object Actor(int i)
        {
            var a = Actors();
            if (i >= 0 && i < a.Count) return a[i];
            for (int k = a.Count - 1; k >= 0; k--) if (AvatarOf(a[k]) != null) return a[k];
            return null;
        }
        public static string AvatarOf(int actor) { var r = Actor(actor); var av = r != null ? AvatarOf(r) : null; return av != null ? Director.AvatarName(av.transform) : null; }
        public static bool EverybodyThere { get { foreach (var a in Actors()) if (AvatarOf(a) == null) return false; return true; } }

        public const int Head = 10, Chest = 8; // Unity HumanBodyBones values
        private static readonly object[] _boneArg = new object[1]; private static Type _boneEnum;
        private static Transform Bone(object rec, int bone)
        {
            if (rec == null || _getBone == null || AvatarOf(rec) == null) return null;
            try
            {
                if (_boneEnum == null) { var p = _getBone.GetParameters(); _boneEnum = p.Length == 1 && p[0].ParameterType.IsEnum ? p[0].ParameterType : typeof(int); }
                _boneArg[0] = _boneEnum.IsEnum ? Enum.ToObject(_boneEnum, bone) : bone;
                return _getBone.Invoke(rec, _boneArg) as Transform;
            }
            catch { return null; }
        }
        // A bone of a recorded person, or null if they aren't there right now.
        public static Transform PlaybackBone(int bone, int actor) => Bone(Actor(actor), bone);

        // Every recorded character Timeline is showing right now: its avatar and chest (for shadows).
        public static void Recorded(List<(Transform chest, Transform avatar)> into)
        {
            into.Clear();
            try
            {
                if (!Find() || _playbackAvatar == null || _getBone == null) return;
                foreach (var r in Actors())
                {
                    var av = AvatarOf(r);
                    if (av == null || !av.gameObject.activeInHierarchy) continue;
                    var chest = Bone(r, Chest);
                    into.Add((chest != null ? chest : av.transform, av.transform));
                    if (into.Count >= 8) break;
                }
            }
            catch { }
        }

        // Sound is recorded where your head is, but the picture is taken where the camera is. So every voice gets put next to your head the way
        // its owner stands next to the camera. Timeline puts them back at the mouths every frame.
        public static void HearFrom(Transform ear, Vector3 lens, Quaternion lensRot)
        {
            if (_voice == null || ear == null) return;
            try
            {
                Vector3 at = ear.position; var turn = ear.rotation * Quaternion.Inverse(lensRot);
                foreach (var a in Actors())
                {
                    if (_voice.GetValue(a) is not AudioSource v || v == null) continue;
                    var h = Bone(a, Head);
                    if (h != null) v.transform.position = at + turn * (h.position - lens);
                }
            }
            catch { }
        }

        // The built-in Timeline tells us when a scene gets saved or loaded, so the edit goes with it.
        public static bool SavesEdits => _onSaved != null && _onLoaded != null;
        public static void OnSaves(Action<string> saved, Action<string> loaded)
        {
            if (!SavesEdits) return;
            try { _onSaved.SetValue(null, saved); _onLoaded.SetValue(null, loaded); } catch (Exception e) { Mod.Log.Warning("Timeline support: edits won't be saved: " + e.Message); }
        }

        private static string Inner(Exception e) => (e.InnerException ?? e).Message;

        private static bool Flag(FieldInfo f) { try { return f != null && (bool)f.GetValue(null); } catch { return false; } }
        public static bool Playing => Find() && Flag(_playing);
        public static bool Recording => Find() && Flag(_recording);
        public static bool Paused => Find() && Flag(_paused);

        // Timeline's keyframed playback camera (null if Timeline has none in this scene).
        public static Camera PlaybackCamera()
        {
            if (!Find() || _ccType == null || _ccCamera == null) return null;
            bool alive; try { alive = _cam != null && _cam.gameObject != null; } catch { alive = false; }
            if (alive) return _cam;
            float now = Time.unscaledTime;
            if (now < _nextCamFind) return null;
            _nextCamFind = now + 2f;
            try
            {
                var objs = UnityEngine.Object.FindObjectsOfType(Il2CppType.From(_ccType));
                foreach (var o in objs)
                {
                    if (o == null) continue;
                    object inst = _tryCast != null ? _tryCast.Invoke(o, null) : null;
                    if (inst == null) continue;
                    if (_ccCamera.GetValue(inst) is Camera c && c != null) { _cam = c; Mod.Log.Msg($"Timeline support: following Timeline's camera '{c.gameObject.name}'"); return c; }
                }
            }
            catch (Exception e) { if (!_camWarned) { _camWarned = true; Mod.Log.Warning("Timeline support: couldn't find Timeline's camera: " + e.Message); } }
            return null;
        }
    }
}
