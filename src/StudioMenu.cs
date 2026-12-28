using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using BoneLib.BoneMenu;
using UnityEngine;

namespace QuestShade
{
    // The Timeline page: go to a moment, put camera and effect keyframes there, play it, render it.
    // Pages that change (a keyframe, an effect) are filled in right before they open, so the menu never redraws under your finger.
    internal static class StudioMenu
    {
        private static readonly Color Gold = new Color(1f, 0.62f, 0.15f), Soft = new Color(0.75f, 0.8f, 0.86f), Blue = new Color(0.45f, 0.9f, 1f), Pink = new Color(1f, 0.45f, 0.75f), Bad = new Color(1f, 0.5f, 0.5f);
        private static Mod _mod; private static Config _cfg;
        private static Page _page, _cams, _shotPage, _fxs, _trackPage, _keyPage;
        private static FunctionElement _status, _counts, _play, _render, _trackNow; private static BoolElement _fly, _edit;
        private static FloatElement _time, _timeFine, _camTime, _trackTime, _fadeLen;
        private static readonly FunctionElement[] _fxRows = new FunctionElement[Studio.Count];
        private static readonly Rows _shotRows = new Rows(), _keyRows = new Rows();
        private static int _shotVer = -1, _fxVer = -1, _shot, _key; private static Studio.Track _track; private static float _fade = 1.5f;
        private static readonly float[] _amount = new float[Studio.Count], _length = new float[Studio.Count];

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Build(Page root, Mod mod, Config cfg)
        {
            _mod = mod; _cfg = cfg;
            _page = root.CreatePage("Timeline", Gold, 0, true);
            if (TimelineLink.Installed) Studios(); else Text(_page, TimelineLink.Missing, Bad);
            Credits(_page);
            Overhaul();
        }

        // ---------- The first page ----------
        private static void Studios()
        {
            foreach (var t in Studio.Tracks) { _amount[(int)t.Id] = t.Hit; _length[(int)t.Id] = t.Length; }
            var p = _page; var mod = _mod;
            _status = Text(p, "Ready", Color.white);
            _counts = Text(p, "No keyframes yet", Soft);
            p.CreateFunction("1. Record people", new Color(1f, 0.4f, 0.4f), RecordPeople);
            _time = p.CreateFloat("2. Go to a time (seconds)", Color.white, 0f, 0.5f, 0f, 1f, mod.StudioGoTo);
            _timeFine = p.CreateFloat("Time, small steps", Soft, 0f, 0.1f, 0f, 1f, mod.StudioGoTo);
            _fly = p.CreateBool("3. Fly the camera with the sticks", Blue, false, mod.StudioFly);
            p.CreateFunction("Add camera keyframe here", Gold, () => mod.StudioAddShot(ShotKind.FreeCam, -1));
            p.CreateFunction("Jump cut to here", Gold, () => mod.StudioAddShot(ShotKind.FreeCam, -1, true));
            _cams = p.CreatePage("Camera keyframes", Gold, 0, false); p.CreatePageLink(_cams);
            _fxs = p.CreatePage("Effects", Pink, 0, false); p.CreatePageLink(_fxs);
            _play = p.CreateFunction("Play", Color.green, () => mod.StudioPlay());
            _edit = p.CreateBool("Show my edit while paused", Color.white, _cfg.DirectorPreview, mod.StudioShowEdit);
            _render = p.CreateFunction("4. RENDER THE VIDEO", Color.red, () => mod.StudioRender());
            p.CreateFunction("How it works", new Color(0.6f, 0.75f, 1f), () => BoneMenuUi.Notify(
                "Record people: act, stop, act again. Everybody plays together.  Then go to a time, fly the camera there and press A (or the button) for a camera keyframe. Go to a later time and add the next one: the camera glides between them. Jump cut (or press the right stick) jumps there instead.  Effects work the same way: pick one, add keyframes or a quick hit.  Play shows it, Render saves the video.", 14f));
            Text(p, TimelineLink.SavesEdits ? "Saving the scene in Timeline saves your keyframes too" : "Keyframes are only saved with the built-in Timeline", Soft);
            if (TimelineHost.OwnVersion != null)
            {
                Text(p, $"This is your own Timeline mod ({TimelineHost.OwnVersion})", Soft);
                p.CreateFunction("Switch to the built-in Timeline", Color.white, () => BoneMenuUi.Notify(TimelineHost.UseBuiltIn(), 8f));
            }
            _shotPage = _cams.CreatePage("Camera keyframe", Gold, 0, false);
            _trackPage = _fxs.CreatePage("Effect", Pink, 0, false);
            _keyPage = _trackPage.CreatePage("Effect keyframe", Pink, 0, false);
            CameraPage(); EffectsPage();
        }

        private static void Credits(Page p)
        {
            Text(p, "Timeline Overhaul by d3adlight", Soft);
            Text(p, "Based on Timeline by notnotnotswipez", Soft);
            p.CreateFunction("Full Timeline Overhaul Mod", new Color(0.72f, 0.5f, 1f), () => _mod.OpenTimelineSite());
        }

        // Timeline has its own page in the menu, for recording. The way back to the studio is at the bottom of it.
        private static Page _people;
        private static void Overhaul()
        {
            if (!TimelineLink.Installed || !Page.Root.TryGetChildPage("Timeline", out _people) || _people == null) return;
            _people.CreateFunction("Camera, effects and render", Gold, () => Menu.OpenPage(_page));
            if (TimelineHost.BuiltIn) Credits(_people);
        }
        private static void RecordPeople()
        {
            if (_people == null) Overhaul(); // your own Timeline mod can start after QuestShade
            if (_people != null) Menu.OpenPage(_people);
            else BoneMenuUi.Notify("Use your Timeline mod's own menu to record, then come back here", 4f);
        }

        // ---------- Camera ----------
        private static void CameraPage()
        {
            var p = _cams; var mod = _mod; var cfg = _cfg;
            Text(p, "Each one counts from its time until the next", Soft);
            _camTime = p.CreateFloat("Time (seconds)", Color.white, 0f, 0.1f, 0f, 1f, mod.StudioGoTo);
            void Add(string name, ShotKind kind) => p.CreateFunction(name, Director.KindColor[(int)kind], () => mod.StudioAddShot(kind, -1));
            Add("Add: where the camera is now", ShotKind.FreeCam);
            Add("Add: through a person's eyes", ShotKind.FirstPerson);
            Add("Add: behind a person", ShotKind.ThirdPerson);
            Add("Add: on a person's chest", ShotKind.Chest);
            Add("Add: Timeline's own camera", ShotKind.TimelineCam);
            p.CreateFloat("Flying speed", Color.white, cfg.FlySpeed, 0.5f, 0.5f, 15f, v => { cfg.FlySpeed = v; cfg.SaveMenuSettings(); });
            p.CreateBool("Keep me out of the picture", Color.white, cfg.StudioHideMe, v => { cfg.StudioHideMe = v; cfg.SaveMenuSettings(); });
            p.CreateBool("Film Timeline's own Play by itself", Color.white, cfg.TimelineFilm && cfg.TimelineAutoRecord, v => { cfg.TimelineFilm = cfg.TimelineAutoRecord = v; cfg.SaveMenuSettings(); });
            p.CreateFunction("Delete all camera keyframes", Bad, () => Sure("camera keyframes", Director.Shots.Count, Director.Clear));
            _shotRows.On(p);
        }

        private static void ShotList()
        {
            var rows = new List<(string, Color, Action)>();
            for (int i = 0; i < Director.Shots.Count; i++)
            {
                int at = i; var s = Director.Shots[i];
                string more = OnPerson(s.Kind) ? TimelineLink.ActorName(s.Actor) : Director.Moves(i) ? s.Way == ShotWay.Glide ? "glides on" : "straight on" : i + 1 < Director.Shots.Count ? "then a cut" : "";
                rows.Add(($"{Director.Clock(s.T)}  {Director.KindName[(int)s.Kind]}{(more == "" ? "" : ", " + more)}", Director.KindColor[(int)s.Kind], () => { DrawShot(at); Menu.OpenPage(_shotPage); }));
            }
            _shotRows.Show(rows);
        }
        private static bool OnPerson(ShotKind k) => k == ShotKind.FirstPerson || k == ShotKind.ThirdPerson || k == ShotKind.Chest;

        private static void DrawShot(int at)
        {
            _shot = at; var p = _shotPage; p.RemoveAll();
            if (!Here(out var s)) return;
            FunctionElement title = null; string Title(Director.Shot x) => $"{Director.KindName[(int)x.Kind]} at {Director.Clock(x.T)}";
            title = Text(p, Title(s), Director.KindColor[(int)s.Kind]);
            void Change(Func<Director.Shot, Director.Shot> how) { if (Here(out var x)) { _shot = Director.Change(_shot, how(x)); if (Here(out x)) title.ElementName = Title(x); } }
            p.CreateFunction("Go to this moment", Color.white, () => { if (Here(out var x)) _mod.StudioGoTo(x.T); });
            p.CreateFunction("Move it to the time now", Color.white, () => Change(x => { x.T = _mod.StudioTime; return x; }));
            if (s.Kind == ShotKind.FreeCam)
            {
                p.CreateFunction("Move it to where the camera is now", Color.white, () => { if (Here(out _)) _shot = _mod.StudioShotHere(_shot); });
                p.CreateEnum("Way to the next one", Blue, s.Way, v => Change(x => { x.Way = (ShotWay)v; return x; }));
                Text(p, "Glide = one smooth move, Linear = same speed, Cut = jump", Soft);
            }
            if (OnPerson(s.Kind))
            {
                FunctionElement who = null;
                who = p.CreateFunction("Person: " + TimelineLink.ActorName(s.Actor), Blue, () =>
                {
                    Change(x => { x.Actor = x.Actor + 1 >= TimelineLink.ActorCount ? -1 : x.Actor + 1; return x; });
                    if (Here(out var y)) who.ElementName = "Person: " + TimelineLink.ActorName(y.Actor);
                });
            }
            if (s.Kind != ShotKind.TimelineCam) p.CreateFloat("Zoom (smaller = closer)", Color.white, Mathf.Round(s.Fov), 2f, 10f, 130f, v => Change(x => { x.Fov = v; return x; }));
            p.CreateFunction("Delete it", Bad, () => { Director.RemoveAt(_shot); _shot = -1; ShotList(); _shotVer = Director.Version; Menu.OpenPage(_cams); });
        }
        private static bool Here(out Director.Shot s) { bool ok = _shot >= 0 && _shot < Director.Shots.Count; s = ok ? Director.Shots[_shot] : default; return ok; }

        // ---------- Effects ----------
        private static void EffectsPage()
        {
            var p = _fxs;
            Text(p, "Pick an effect. They go on top of your preset", Soft);
            for (int i = 0; i < Studio.Count; i++) { var t = Studio.Tracks[i]; _fxRows[i] = p.CreateFunction(t.Name, t.Color, () => { DrawTrack(t); Menu.OpenPage(_trackPage); }); }
            p.CreateFunction("Fade in at the start", Color.white, () => Fade(true));
            p.CreateFunction("Fade out at the end", Color.white, () => Fade(false));
            _fadeLen = p.CreateFloat("Fade length (seconds)", Soft, _fade, 0.5f, 0.5f, 10f, v => _fade = v);
            p.CreateFunction("Delete all effect keyframes", Bad, () => Sure("effect keyframes", Studio.KeyCount, Studio.Clear));
        }
        private static void Fade(bool start)
        {
            float len = _mod.StudioLength; if (len <= 0f) { BoneMenuUi.Notify("Nothing recorded yet: press Record people first", 2.5f); return; }
            var t = Studio.Of(Fx.Fade); float n = Mathf.Min(_fade, len * 0.5f);
            // Whatever was in that stretch before would fight with it.
            t.Keys.RemoveAll(k => start ? k.T <= n + 0.03f : k.T >= len - n - 0.03f);
            if (start) { Studio.Set(t, 0f, 1f); Studio.Set(t, n, 0f); } else { Studio.Set(t, len - n, 0f); Studio.Set(t, len, 1f); }
            BoneMenuUi.Notify(start ? $"Fades in over the first {n:0.#} s" : $"Fades out over the last {n:0.#} s", 2f);
        }

        private static void DrawTrack(Studio.Track t)
        {
            _track = t; int id = (int)t.Id; var p = _trackPage; p.RemoveAll();
            Text(p, t.Name, t.Color); Text(p, t.Tip, Soft);
            _trackNow = Text(p, Now(), Color.white);
            _trackTime = p.CreateFloat("Time (seconds)", Color.white, Mathf.Round(_mod.StudioTime * 10f) / 10f, 0.1f, 0f, Mathf.Max(0.1f, _mod.StudioLength), _mod.StudioGoTo);
            p.CreateFloat("Strength", t.Color, _amount[id], 0.1f, t.Min, t.Max, v => _amount[id] = Mathf.Round(v * 100f) / 100f);
            p.CreateFunction("Add keyframe here", Color.green, () => { if (Can()) { Studio.Set(t, _mod.StudioTime, _amount[id]); Keys(); } });
            p.CreateFunction("Quick hit here", Gold, () => { if (Can()) { Studio.Hit(t, _mod.StudioTime, _amount[id], _length[id]); Keys(); } });
            p.CreateFloat("Hit length (seconds)", Soft, _length[id], 0.1f, 0.1f, 5f, v => _length[id] = v);
            p.CreateFunction("Play this moment", Color.green, () => _mod.StudioPlayAround(_mod.StudioTime, _length[id]));
            p.CreateFunction("Delete all of these", Bad, () => Sure(t.Name + " keyframes", t.Keys.Count, () => { Studio.Clear(t); Keys(); }));
            _keyRows.On(p); Keys();
        }
        private static bool Can()
        {
            if (_mod.StudioLength > 0f) return true;
            BoneMenuUi.Notify("Nothing recorded yet: press Record people first", 2.5f); return false;
        }
        private static string Now() => _track == null ? "" : $"At {Director.Clock(_mod.StudioTime)} it is {Studio.At(_track, _mod.StudioTime):0.00}";
        private static void Keys()
        {
            var rows = new List<(string, Color, Action)>(); var t = _track; if (t == null) return;
            for (int i = 0; i < t.Keys.Count; i++)
            {
                int at = i; var k = t.Keys[i];
                rows.Add(($"{Clock2(k.T)}  strength {k.V:0.00}{(k.Hold ? ", holds" : "")}", Color.white, () => { DrawKey(at); Menu.OpenPage(_keyPage); }));
            }
            _keyRows.Show(rows);
        }
        // Keyframes of a quick hit are closer together than a tenth of a second.
        private static string Clock2(float t) { int c = Mathf.RoundToInt(Mathf.Max(0f, t) * 100f); return $"{c / 6000}:{c / 100 % 60:00}.{c % 100:00}"; }

        private static void DrawKey(int at)
        {
            _key = at; var t = _track; var p = _keyPage; p.RemoveAll();
            bool Ok(out Studio.Key k) { bool ok = t != null && _key >= 0 && _key < t.Keys.Count; k = ok ? t.Keys[_key] : default; return ok; }
            if (!Ok(out var now)) return;
            FunctionElement title = null; string Title(Studio.Key k) => $"{t.Name} at {Clock2(k.T)}";
            title = Text(p, Title(now), t.Color);
            void Change(float time, float v, bool hold) { _key = Studio.Change(t, _key, time, v, hold); if (Ok(out var k)) title.ElementName = Title(k); Keys(); }
            p.CreateFunction("Go to this moment", Color.white, () => { if (Ok(out var k)) _mod.StudioGoTo(k.T); });
            p.CreateFloat("Strength", t.Color, now.V, 0.1f, t.Min, t.Max, v => { if (Ok(out var k)) Change(k.T, Mathf.Round(v * 100f) / 100f, k.Hold); });
            p.CreateBool("Stay until the next one, then jump", Color.white, now.Hold, v => { if (Ok(out var k)) Change(k.T, k.V, v); });
            p.CreateFunction("Move it to the time now", Color.white, () => { if (Ok(out var k)) Change(_mod.StudioTime, k.V, k.Hold); });
            p.CreateFunction("Delete it", Bad, () => { Studio.RemoveAt(t, _key); _key = -1; Keys(); Menu.OpenPage(_trackPage); });
        }

        // ---------- Keeping it in step, four times a second ----------
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Tick()
        {
            if (_status == null) return;
            if (Director.Version != _shotVer)
            {
                bool mine = Menu.CurrentPage == _shotPage; _shotVer = Director.Version; ShotList();
                if (mine && !Here(out _)) Menu.OpenPage(_cams); // it's gone: another level, or another scene loaded
            }
            if (Studio.Version != _fxVer)
            {
                _fxVer = Studio.Version;
                for (int i = 0; i < Studio.Count; i++) { int n = Studio.Tracks[i].Keys.Count; Name(_fxRows[i], n == 0 ? Studio.Tracks[i].Name : $"{Studio.Tracks[i].Name}  ({n})"); }
                Keys();
                if (Menu.CurrentPage == _keyPage && (_track == null || _key < 0 || _key >= _track.Keys.Count)) Menu.OpenPage(_trackPage);
            }
            var cur = Menu.CurrentPage;
            _mod.StudioFxOpen = cur == _fxs || cur == _trackPage || cur == _keyPage;
            float t = _mod.StudioTime, len = _mod.StudioLength;
            if (cur == _page)
            {
                Name(_status, _mod.StudioLine);
                int c = Director.Shots.Count, f = Studio.KeyCount;
                Name(_counts, c + f == 0 ? "No keyframes yet" : $"{c} camera and {f} effect keyframe{(f == 1 ? "" : "s")}");
                Name(_play, _mod.StudioPlaying ? "Pause" : "Play", _mod.StudioPlaying ? Color.yellow : Color.green);
                Name(_render, _mod.StudioRendering ? "Stop rendering" : "4. RENDER THE VIDEO", _mod.StudioRendering ? Color.yellow : Color.red);
                Follow(_time, t, len, 2f); Follow(_timeFine, t, len, 10f);
                if (_fly.Value != _mod.StudioFlying) _fly.Value = _mod.StudioFlying;
                if (_edit.Value != _cfg.DirectorPreview) _edit.Value = _cfg.DirectorPreview;
            }
            else if (cur == _cams) Follow(_camTime, t, len, 10f);
            else if (cur == _trackPage) { Follow(_trackTime, t, len, 10f); Name(_trackNow, Now()); }
        }
        private static void Follow(FloatElement e, float t, float len, float steps)
        {
            if (e == null) return;
            len = Mathf.Max(0.1f, len);
            if (Mathf.Abs(e.MaxValue - len) > 0.001f) e.MaxValue = len;
            t = Mathf.Min(len, Mathf.Round(t * steps) / steps);
            if (Mathf.Abs(e.Value - t) > 0.01f) e.Value = t;
        }
        private static void Name(FunctionElement e, string name, Color? c = null)
        {
            if (e == null) return;
            if (e.ElementName != name) e.ElementName = name;
            if (c is Color x && e.ElementColor != x) e.ElementColor = x;
        }

        private static void Sure(string what, int n, Action delete)
        {
            if (n == 0) { BoneMenuUi.Notify("There are none", 1.5f); return; }
            Menu.DisplayDialog("DELETE THEM ALL?", $"This deletes {n} {what}. The people stay.", null, () => { delete(); }, () => { });
        }

        // Plain text, not a button.
        private static FunctionElement Text(Page p, string s, Color c)
        {
            var e = p.CreateFunction(s, c, () => { });
            e.SetProperty(ElementProperties.NoBorder);
            return e;
        }

        // A list at the end of a page. Rows get reused, so a change only touches the rows it changes.
        private sealed class Rows
        {
            private Page _on; private readonly List<FunctionElement> _els = new List<FunctionElement>(); private readonly List<Action> _do = new List<Action>();
            public void On(Page p) { _on = p; _els.Clear(); _do.Clear(); }
            public void Show(List<(string name, Color color, Action press)> rows)
            {
                if (_on == null) return;
                for (int i = 0; i < rows.Count; i++)
                {
                    var r = rows[i];
                    if (i < _els.Count) { Name(_els[i], r.name, r.color); _do[i] = r.press; continue; }
                    int at = i; _do.Add(r.press); _els.Add(_on.CreateFunction(r.name, r.color, () => { if (at < _do.Count) _do[at](); }));
                }
                while (_els.Count > rows.Count) { int l = _els.Count - 1; _on.Remove(_els[l]); _els.RemoveAt(l); _do.RemoveAt(l); }
            }
        }
    }
}
