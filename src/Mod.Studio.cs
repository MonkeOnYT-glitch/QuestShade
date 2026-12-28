using System;
using UnityEngine;

namespace QuestShade
{
    // The Timeline studio: plays a Timeline recording with your camera keyframes and effects on top, and renders it into a video.
    // Timeline records and plays the people (it comes with QuestShade, see TimelineHost); Director and Studio hold the edit.
    public sealed partial class Mod
    {
        // ---------- Timeline's own Play: QuestShade films it by itself (only if you switched that on) ----------
        private bool _tlFilming, _tlRec, _tlOpened;
        private void TimelineModTick()
        {
            // Only Timeline's own, unpaused playback, not ours. Timeline also plays your earlier characters while you act out the next
            // one: that is a take, not something to film.
            bool play = BetaOn && _cfg.TimelineFilm && _reel == Reel.Off && TimelineLink.Installed && TimelineLink.Playing && !TimelineLink.Paused && !TimelineLink.Recording;
            if (play && !_tlFilming)
            {
                _tlFilming = true;
                _tlOpened = !_cam.Open;
                if (!_cam.Open) _cam.Toggle(_cfg, _fx.BoundCamera);
                _cam.FollowCamera = TimelineLink.PlaybackCamera();
                if (_cfg.TimelineAutoRecord && !_cam.Recording && !Streaming) { ToggleRecording(); _tlRec = _cam.Recording; }
                Log.Msg($"Timeline support: playback started, {(_cam.FollowCamera != null ? "following Timeline's camera" : "no Timeline camera found")}{(_tlRec ? ", recording" : "")}");
                Notify(_tlRec ? "Timeline playing: QuestShade is filming it" : "Timeline playing", 1.8f);
            }
            else if (play && _cam.FollowCamera == null) _cam.FollowCamera = TimelineLink.PlaybackCamera();
            else if (!play && _tlFilming)
            {
                _tlFilming = false;
                _cam.FollowCamera = null;
                if (_tlRec) { _tlRec = false; if (_cam.Recording && !Streaming) ToggleRecording(); }
                // Put the camera away again if it only came out for this: an open camera costs fps.
                if (_tlOpened && _cam.Open && !_cam.Held && !_cam.Recording && !Streaming) _cam.Close();
                _tlOpened = false;
                Log.Msg("Timeline support: playback ended");
            }
        }

        // ---------- Playing and rendering the edit ----------
        // Loading: everybody gets put in place at the first moment. Rolling: it plays. Tail: the last picture stays for a few frames, so the
        // video really ends on it.
        private enum Reel { Off, Loading, Rolling, Tail }
        private Reel _reel; private bool _reelRender, _reelRec, _reelSelf; private float _reelFrom, _reelTo, _reelBack, _reelAt, _reelT; private int _reelGo;
        private object _tlWorld; private bool _tlSaves;
        private readonly float[] _fxNow = new float[Studio.Count];

        internal bool StudioPlaying => _reel != Reel.Off && !_reelRender;
        internal bool StudioRendering => _reel != Reel.Off && _reelRender;
        internal bool StudioFlying => FreeCam.On;
        internal float StudioTime => TimelineLink.Installed ? TimelineLink.PlayHead : 0f;
        internal float StudioLength => TimelineLink.Installed ? TimelineLink.Length : 0f;

        private bool TimelineReady(bool people = true)
        {
            if (!TimelineLink.Installed) { Notify(TimelineLink.Missing, 3f); return false; }
            if (!TimelineLink.CanDirect) { Notify("This Timeline version isn't supported (see the log)", 2.5f); return false; }
            if (TimelineLink.Recording) { Notify("Stop the take first", 2f); return false; }
            if (people && TimelineLink.Length <= 0f) { Notify("Nothing recorded yet: press Record people first", 2.5f); return false; }
            return true;
        }

        internal string StudioLine
        {
            get
            {
                if (!TimelineLink.Installed) return TimelineLink.Missing;
                if (TimelineLink.Recording) return "Timeline is recording a take";
                float len = TimelineLink.Length;
                if (len <= 0f) return "Nothing recorded yet";
                string state = _reel == Reel.Loading ? "Getting ready" : StudioRendering ? "Rendering" : _reel != Reel.Off || (TimelineLink.Playing && !TimelineLink.Paused) ? "Playing" : TimelineLink.PeopleShown ? "Paused" : "Ready";
                int n = TimelineLink.ActorCount;
                return $"{state}  {Director.Clock(TimelineLink.PlayHead)} of {Director.Clock(len)}   ({n} {(n == 1 ? "person" : "people")})";
            }
        }

        // Jump to a moment. Everybody is posed there, standing still.
        internal void StudioGoTo(float t)
        {
            if (StudioRendering || !TimelineReady()) return;
            if (_reel != Reel.Off) ReelEnd(false);
            TimelineLink.Scrub(Mathf.Clamp(t, 0.01f, TimelineLink.Length));
        }

        internal void StudioPlay()
        {
            if (_reel != Reel.Off) { ReelEnd(false); Notify("Paused", 1f); return; }
            if (!TimelineReady()) return;
            float len = TimelineLink.Length, t = TimelineLink.PlayHead;
            ReelStart(!TimelineLink.PeopleShown || t >= len - 0.1f ? 0.01f : t, len, -1f, false);
        }

        // Plays a second around a moment and comes back to it, to see one effect.
        internal void StudioPlayAround(float t, float length)
        {
            if (_reel != Reel.Off) { ReelEnd(false); return; }
            if (!TimelineReady()) return;
            ReelStart(Mathf.Max(0.01f, t - 1f), Mathf.Min(TimelineLink.Length, t + length + 0.7f), t, false);
        }

        internal void StudioRender()
        {
            if (_reel != Reel.Off) { ReelEnd(false); return; }
            if (!TimelineReady()) return;
            if (_cam.Recording || Streaming) { Notify(Streaming ? "Stop your livestream first" : "Stop your recording first", 2f); return; }
            float len = TimelineLink.Length;
            ReelStart(0.01f, len, -1f, true);
            if (_reel == Reel.Off) return;
            Log.Msg($"Studio: rendering {len:0.0} s with {Director.Shots.Count} camera and {Studio.KeyCount} effect keyframes, {TimelineLink.ActorCount} people");
            Notify($"Rendering {Director.Clock(len)}. It films the whole scene, so give it that long", 2.5f);
        }

        private void ReelStart(float from, float to, float back, bool render)
        {
            if (!_cam.Open) { _cam.Toggle(_cfg, _fx.BoundCamera); if (!_cam.Open) return; }
            _reel = Reel.Loading; _reelFrom = from; _reelTo = to; _reelBack = back; _reelRender = render; _reelRec = false; _reelGo = 0; _reelAt = Time.unscaledTime;
            TimelineLink.Scrub(from);
        }

        private void ReelTick()
        {
            if (_reel == Reel.Off) return;
            float now = Time.unscaledTime;
            if (!_cam.Open || TimelineLink.Recording) { ReelEnd(false); return; }
            if (_reel == Reel.Loading)
            {
                if (_reelGo == 0)
                {
                    // People get loaded one after the other. A video that starts before they are there would show them popping in.
                    float waited = now - _reelAt;
                    if (waited < (_reelRender ? 1f : 0f) || (!TimelineLink.EverybodyThere && waited < 8f)) return;
                    if (_reelRender)
                    {
                        // The voices are in the recording already. The microphone would only add what you say while you watch.
                        bool mic = _cfg.RecordMic, game = _cfg.RecordGameAudio;
                        _cfg.RecordMic = false; _cfg.RecordGameAudio = true;
                        try { if (!_cam.Recording) ToggleRecording(); } finally { _cfg.RecordMic = mic; _cfg.RecordGameAudio = game; }
                        if (!_cam.Recording) { _reelRender = false; ReelEnd(false); return; } // it said why already
                        _reelRec = true;
                    }
                    _reelGo = Time.frameCount + 3; // starting a video takes a moment, don't let the scene run during it
                    return;
                }
                if (Time.frameCount < _reelGo) return;
                _reelSelf = TimelineLink.PlaysItself; _reelT = _reelFrom;
                if (_reelSelf) TimelineLink.Resume(_reelFrom);
                _reel = Reel.Rolling;
                return;
            }
            if (_reel == Reel.Rolling)
            {
                bool end;
                if (_reelSelf)
                {
                    // Stopped from Timeline's own menu, or a long stutter took it past the end by itself.
                    if (!TimelineLink.Playing) { bool past = !TimelineLink.PeopleShown; if (past) TimelineLink.Scrub(_reelTo); ReelEnd(past); return; }
                    end = TimelineLink.PlayHead >= _reelTo - Mathf.Max(0.02f, Time.unscaledDeltaTime * 1.1f); // before Timeline gets there: it clears everybody away
                }
                else { _reelT += Time.unscaledDeltaTime; end = _reelT >= _reelTo; if (!end) TimelineLink.Scrub(_reelT); }
                if (!end) return;
                TimelineLink.Scrub(_reelTo); _reel = Reel.Tail; _reelGo = Time.frameCount + 4;
                return;
            }
            if (Time.frameCount >= _reelGo) ReelEnd(true);
        }

        private void ReelEnd(bool done)
        {
            if (_reel == Reel.Off) return;
            // Somebody can also stop the video by hand in the middle of it.
            bool render = _reelRender; float back = _reelBack; if (_reelRec && !_cam.Recording) done = false;
            _reel = Reel.Off; _reelRender = false;
            if (TimelineLink.Playing && !TimelineLink.Paused && !TimelineLink.Recording) TimelineLink.Scrub(TimelineLink.PlayHead); // stops it right here
            if (_reelRec) { _reelRec = false; if (_cam.Recording && !Streaming) ToggleRecording(); }
            if (back >= 0f && !TimelineLink.Recording) TimelineLink.Scrub(back);
            if (render) { Log.Msg(done ? "Studio: render finished" : "Studio: render stopped early"); Notify(done ? "Done! The video is in your gallery" : "Render stopped", 3f); }
        }

        // ---------- Flying ----------
        internal void StudioFly(bool on)
        {
            if (!on) { if (FreeCam.On) { FreeCam.Stop(); Notify("Landed. The sticks are yours again", 1.5f); } return; }
            if (!_cam.Open) _cam.Toggle(_cfg, _fx.BoundCamera);
            if (!_cam.Open || !_cam.LensPose(out var p, out var r)) return;
            FreeCam.Start(HarmonyInstance, p, r, _cam.LensFov); _flyFov = PlainFov;
            _cfg.DirectorPreview = false; // both want the camera
            Notify("Left stick = fly, right stick = look, press the left stick = faster. A = add a camera keyframe. You see it on your camera's screen", 6f);
        }
        private float _flyFov;
        private float PlainFov => _cam.UsesBodyFov ? _cfg.ChestFov : _cfg.Fov;

        private void FlyTick(bool edit)
        {
            if (!FreeCam.On) return;
            if (!_cam.Open || TimelineLink.Recording) { FreeCam.Stop(); return; }
            // The normal zoom slider and pinching both work while flying.
            if (Mathf.Abs(PlainFov - _flyFov) > 0.01f) { _flyFov = PlainFov; FreeCam.Fov = _flyFov; }
            FreeCam.Tick(_ctl.LeftStick, _ctl.RightStick, _ctl.LeftClick, _cfg.FlySpeed, Time.unscaledDeltaTime);
            if (_ctl.PressedA && !edit) StudioAddShot(ShotKind.FreeCam, -1);
            // Pressed while looking around = by accident.
            else if (_ctl.PressedRightStick && !edit && _ctl.RightStick.sqrMagnitude < 0.16f) StudioAddShot(ShotKind.FreeCam, -1, true);
        }

        internal void StudioShowEdit(bool on)
        {
            _cfg.DirectorPreview = on;
            if (!on) return;
            FreeCam.Stop();
            if (!_cam.Open) _cam.Toggle(_cfg, _fx.BoundCamera);
            if (_reel == Reel.Off && TimelineLink.Installed && TimelineLink.CanDirect && !TimelineLink.Recording && TimelineLink.Length > 0f && !TimelineLink.PeopleShown) TimelineLink.Scrub(0.01f);
        }

        // ---------- Camera keyframes ----------
        internal int StudioAddShot(ShotKind kind, int actor, bool cut = false)
        {
            if (_reel != Reel.Off) { Notify("Pause first, then add a keyframe", 2f); return -1; }
            if (!TimelineReady()) return -1;
            if (!_cam.Open) _cam.Toggle(_cfg, _fx.BoundCamera);
            if (!TimelineLink.PeopleShown) TimelineLink.Scrub(Mathf.Max(0.01f, TimelineLink.PlayHead)); // so the keyframe is made for the moment you see
            var s = new Director.Shot { T = TimelineLink.PlayHead, Kind = kind, Actor = actor, Rot = Quaternion.identity, Fov = _cam.LensFov };
            if (kind == ShotKind.FreeCam && !HereIs(ref s)) return -1;
            if (kind != ShotKind.FreeCam) s.Fov = kind == ShotKind.ThirdPerson ? 60f : _cfg.ChestFov;
            int at = cut ? Director.AddCut(s) : Director.Add(s);
            _ctl.Buzz(_cfg, false, 0.5f, 0.05f);
            Log.Msg($"Studio: {Director.KindName[(int)kind]} at {Director.Clock(s.T)}{(cut ? ", jump cut" : "")}");
            if (cut) { Notify(at > 0 ? $"Jump cut at {Director.Clock(s.T)}" : "This is the first keyframe, so there's nothing to cut from yet", 2f); return at; }
            Notify($"{Director.KindName[(int)kind]} at {Director.Clock(s.T)}. Now go to another time and add the next one", 2f);
            return at;
        }
        // Where the camera is right now: the flying one, or the one in your hand.
        private bool HereIs(ref Director.Shot s)
        {
            if (FreeCam.On) { s.Pos = FreeCam.Pos; s.Rot = FreeCam.Rot; s.Fov = FreeCam.Fov; return true; }
            if (_cam.ExternalLens != null) { Notify("The camera shows your edit right now. Fly it, or turn off Show my edit first", 3f); return false; }
            if (!_cam.LensPose(out var p, out var r)) { Notify("Open the camera and aim it first", 2f); return false; }
            s.Pos = p; s.Rot = r; s.Fov = _cam.LensFov;
            return true;
        }
        internal int StudioShotHere(int i)
        {
            if (i < 0 || i >= Director.Shots.Count) return -1;
            var s = Director.Shots[i];
            if (!HereIs(ref s)) return i;
            Notify("Moved to where the camera is now", 1.5f);
            return Director.Change(i, s);
        }

        // ---------- Every frame ----------
        // Runs right before the camera works out its picture, after Timeline has moved everybody.
        private bool DirectorLens(out Vector3 p, out Quaternion r, out float fov) => Director.Eval(TimelineLink.PlayHead, _cfg, TimelineLink.PlaybackCamera(), out p, out r, out fov);
        private static bool FlyLens(out Vector3 p, out Quaternion r, out float fov) { p = FreeCam.Pos; r = FreeCam.Rot; fov = FreeCam.Fov; return true; }
        private PhotoCamera.LensDriver _directorLens, _flyLens;

        private int _studioFails; private bool _studioMenuSaid; internal bool StudioFxOpen;
        private void StudioFrame()
        {
            if (_studioFails >= 5) return;
            try { StudioTick(); }
            catch (Exception e)
            {
                Log.Error($"Timeline studio failed{(++_studioFails >= 5 ? ", off until you restart" : "")}: {e}");
                bool rec = _reelRec; _reel = Reel.Off; _reelRender = _reelRec = false;
                try { StudioOff(); if (rec && _cam.Recording && !Streaming) ToggleRecording(); } catch { }
            }
        }

        private void StudioTick()
        {
            if (!BetaOn || !TimelineLink.Installed) { if (_cam.ExternalLens != null || _fxLive || FreeCam.On) StudioOff(); return; }
            WorldCheck();
            var head = _fx.BoundCamera;
            if (head == null) { StudioOff(); return; }
            Director.LearnHeadFix(head.transform, _dyingNow || _cam.RagdollLocked);
            ReelTick();

            bool shown = _cam.Open && TimelineLink.PeopleShown && !TimelineLink.Recording;
            bool rolling = shown && TimelineLink.Playing && !TimelineLink.Paused;
            // The edit shows while it plays (also with Timeline's own Play button), and while you look at it standing still.
            bool edit = shown && (rolling || _reel != Reel.Off || _cfg.DirectorPreview), shots = edit && Director.Shots.Count > 0;
            FlyTick(shots);
            _cam.ExternalLens = shots ? _directorLens ??= DirectorLens : FreeCam.On ? _flyLens ??= FlyLens : null;
            _cam.StudioLabel = FreeCam.On && !shots ? "<color=#ffa030>FLYING</color>   left stick = move, right stick = look\n<size=75%>A = add camera keyframe, press right stick = jump cut to here\npress left stick = faster</size>" : null;
            _cam.HideMe = Shadows.HideBody = _cfg.StudioHideMe && (_cam.ExternalLens != null || StudioRendering);
            _cam.HideMenus = _cam.ExternalLens != null || StudioRendering;
            _ctl.Flying = FreeCam.On;

            float t = TimelineLink.PlayHead;
            // Also while you are in the effects menu, so you see what you pick. Not while flying: nobody can aim through a black picture.
            _fxLive = (edit || (shown && StudioFxOpen && !FreeCam.On)) && Studio.Eval(t, _fxNow);
            _cam.StudioClock = t;
            _cam.StudioZoom = _fxLive ? _fxNow[(int)Fx.Zoom] : 0f; _cam.StudioShake = _fxLive ? _fxNow[(int)Fx.Shake] : 0f;

            // Voices come from where the camera hears them, not from where you happen to stand.
            if (rolling && shots && _cam.LensPose(out var lp, out var lr)) TimelineLink.HearFrom(head.transform, lp, lr);
        }

        // After the camera's turn: it finishes the picture of the last frame first, and that one belongs to the last frame's effects.
        private bool _fxLive;
        private void StudioAfter()
        {
            _fx.SetStudio(_fxLive ? _fxNow : null);
            _cam.StudioBlack = _fxLive ? _fxNow[(int)Fx.Fade] : 0f; _cam.StudioWhite = _fxLive ? _fxNow[(int)Fx.Flash] : 0f;
        }

        private void StudioOff()
        {
            FreeCam.Stop(); _fxLive = false; _ctl.Flying = false; Shadows.HideBody = false;
            _cam.ExternalLens = null; _cam.StudioLabel = null; _cam.HideMe = _cam.HideMenus = false;
            _cam.StudioZoom = _cam.StudioShake = 0f;
        }

        // Timeline starts over with every level: then the edit belongs to people who are gone.
        private void WorldCheck()
        {
            if (!_tlSaves) { _tlSaves = true; TimelineLink.OnSaves(Studio.Save, n => { Studio.Load(n); _tlWorld = TimelineLink.World; }); }
            var w = TimelineLink.World;
            if (w == null || ReferenceEquals(w, _tlWorld)) return;
            if (_tlWorld != null) { Director.Clear(); Studio.Clear(); }
            _tlWorld = w;
        }

        private void StudioLevel()
        {
            _reel = Reel.Off; _reelRender = _reelRec = false;
            FreeCam.OnLevel(); StudioOff();
        }

        internal void OpenTimelineSite()
        {
            try { Application.OpenURL(TimelineHost.Site); Notify("Opening the Timeline Overhaul site in the browser...", 3f); }
            catch (Exception e) { Log.Warning("Couldn't open the Timeline Overhaul site: " + e.Message); Notify("d3adlight.github.io/Timeline-Overhaul", 5f); }
        }
    }
}
