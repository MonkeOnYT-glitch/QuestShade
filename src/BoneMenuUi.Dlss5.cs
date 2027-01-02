using System.Runtime.CompilerServices;
using BoneLib.BoneMenu;
using UnityEngine;

namespace QuestShade
{
    // The DLSS 5 page. On Quest it's about the player's own PC (PcLink.cs): the 12 digits to type in there, and if it's connected. On PC that is where it's set up.
    internal static class DlssMenu
    {
        private static readonly Color Green = new Color(0.46f, 0.88f, 0.16f), Warn = new Color(1f, 0.55f, 0.2f), Soft = new Color(0.75f, 0.8f, 0.86f);
        private static Page _page, _more; private static Config _cfg;
        private static FunctionElement _status, _info, _kept, _live; private static bool _redraw; private static float _next, _sure; private static int _seen;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Build(Page root, Config cfg)
        {
            _cfg = cfg;
            _page = root.CreatePage(Dlss5.Remote ? "DLSS 5 (needs a PC)" : "DLSS 5 (new)", Green, 0, false);
            root.CreatePageLink(_page);
            _more = _page.CreatePage("More DLSS 5 settings", Color.gray, 0, false);
            Draw();
        }

        // Plain text, not a button.
        private static FunctionElement Text(string s, Color c, Page on = null)
        {
            var e = (on ?? _page).CreateFunction(s, c, () => { });
            e.SetProperty(ElementProperties.NoBorder);
            return e;
        }

        private static void Draw()
        {
            var cfg = _cfg; var p = _page;
            p.RemoveAll(); _status = _info = _live = null;
            if (Bans.Online) { Text(Bans.Short, Warn); if (Bans.Why.Length > 0) Text("Reason: " + Bans.Why, Soft); return; }
            if (!Dlss5.Remote) { DrawPc(); return; }
            _seen = PcLink.Changed; bool on = cfg.Dlss, paired = on && PcLink.Paired;
            if (paired) _info = Text(Info(), PcLink.Ready ? Color.green : Warn); else Text("Needs your own PC with an NVIDIA RTX card", Warn);
            p.CreateBool("Use DLSS 5 with my PC", Green, on, v => { Dlss5.Switch(v); _redraw = true; });
            if (on && !paired)
            {
                Text("1. Get the app for your PC here:", Color.white);
                Text("<size=76%><nobr>monkeonyt-glitch.github.io/QuestShade</nobr></size>", Color.green);
                Text("2. In the app, press Install DLSS 5 package", Color.white);
                Text("3. Type this code in the app:", Color.white);
                Text("<size=180%><nobr>" + PcLink.Code + "</nobr></size>", Color.green);
                p.CreateFunction("New code", Color.white, () => { PcLink.NewCode(); _redraw = true; });
                if (PcLink.Address.Length > 0) Text("The app can't find your Quest? Type " + PcLink.Address + " in there too", Soft);
                return;
            }
            if (!on) Text("Clips go straight to your PC at home, never online", Soft);
            _kept = Text(Kept(), Soft);
            if (!on) return;
            p.CreateBool("Do new ones by itself", Green, cfg.DlssAuto, v => { Dlss5.Auto(v); _redraw = true; });
            if (!cfg.DlssAuto) SendButtons(p, "");
            _status = Text(Dlss5.Status, Color.white);
            Settings(p, cfg);
            bool sure = _sure > Time.unscaledTime;
            p.CreateFunction(sure ? "Really forget my PC? Press again" : "Forget my PC", sure ? Warn : Color.gray, () => { if (_sure > Time.unscaledTime) { _sure = 0f; PcLink.Forget(); } else _sure = Time.unscaledTime + 6f; _redraw = true; });
        }

        private static void Settings(Page p, Config cfg)
        {
            p.CreateEnum("Look", Color.white, cfg.DlssLook, v =>
            {
                cfg.DlssLook = (Dlss5.Look)v; var n = Dlss5.Looks[(int)cfg.DlssLook];
                cfg.DlssStrength = n[0]; cfg.DlssLight = n[1]; cfg.DlssDetail = n[2]; cfg.DlssSkin = n[3];
                cfg.SaveMenuSettings(); _redraw = true;
            });
            p.CreateInt("Strength % (100 = normal)", Green, Mathf.RoundToInt(cfg.DlssStrength * 100f), 10, 0, 200, v => { cfg.DlssStrength = v / 100f; cfg.SaveMenuSettings(); });
            p.CreateBool("Don't reconstruct face lighting", Color.white, cfg.DlssKeepFaces, v => { cfg.DlssKeepFaces = v; cfg.SaveMenuSettings(); });
            Text("On = faces keep the game's own light, the rest still gets DLSS 5", Soft);
            p.CreateFunction("Stop", Color.white, () => Dlss5.Cancel());

            var m = _more; m.RemoveAll();
            if (cfg.DlssAuto) SendButtons(m, " again");
            m.CreateBool("Lossless (5x bigger, much slower)", Color.white, cfg.DlssLossless, v => { cfg.DlssLossless = v; cfg.SaveMenuSettings(); });
            m.CreateBool("Delete normal photo when done", Color.white, cfg.DlssDeletePhoto, v => { cfg.DlssDeletePhoto = v; cfg.SaveMenuSettings(); _kept.ElementName = Kept(); });
            Text("Only once the DLSS 5 photo is saved. Videos keep both", Soft, m);
            m.CreateFloat("Keep my colours", Color.white, cfg.DlssColours, 0.1f, 0f, 1f, v => { cfg.DlssColours = v; cfg.SaveMenuSettings(); });
            m.CreateInt("Passes (more = stronger)", Color.white, cfg.DlssPasses, 1, 1, 3, v => { cfg.DlssPasses = v; cfg.SaveMenuSettings(); });
            m.CreateFloat("Light", Color.white, cfg.DlssLight, 0.1f, 0f, 3f, v => { cfg.DlssLight = v; cfg.SaveMenuSettings(); });
            m.CreateFloat("Detail", Color.white, cfg.DlssDetail, 0.1f, 0f, 3f, v => { cfg.DlssDetail = v; cfg.SaveMenuSettings(); });
            m.CreateFloat("Skin (Realistic, Strong, Extreme)", Color.white, cfg.DlssSkin, 0.1f, 0f, 3f, v => { cfg.DlssSkin = v; cfg.SaveMenuSettings(); });
            p.CreatePageLink(m);
        }

        // PC: no server. This PC does it, and what that takes has to be set up once.
        private static void DrawPc()
        {
            var cfg = _cfg; var p = _page;
            Text("STRONG PC REQUIRED.", Warn);
            Text("Runs on this PC only, nothing is ever sent", Soft);
            Text("NVIDIA RTX card needed. Your fps drops while it works", Soft);
            _kept = Text(Kept(), Soft);
            p.CreateBool("Use DLSS 5", Green, cfg.Dlss, v => { if (!v) Live.Switch(cfg, false); Dlss5.Switch(v); _redraw = true; });
            if (!cfg.Dlss) return;
            DlssLocal.LookOnce();
            _info = Text(Info(), DlssLocal.Ready ? Soft : Warn);
            if (!DlssLocal.Ready)
            {
                if (DlssLocal.Working) return;
                if (!DlssLocal.HasKit)
                {
                    p.CreateFunction($"Get the DLSS 5 kit ({DlssLocal.KitMB} MB, from our GitHub)", Color.green, DlssLocal.GetKit);
                    Text($"Plus up to {NvidiaFiles.MB} MB straight from NVIDIA's GitHub", Soft); return;
                }
                Text("Only NVIDIA may hand out its own file", Soft);
                p.CreateFunction($"Get it from NVIDIA's GitHub (up to {NvidiaFiles.MB} MB)", Color.green, DlssLocal.GetNvidias);
                return;
            }
            // Never on by itself: it's switched on again after every start of the game.
            p.CreateBool("Live in Headset (EXPERIMENTAL)", Warn, Live.On, v => { var no = Live.Switch(cfg, v); if (no != null) BoneMenuUi.Notify(no, 4f); _redraw = true; });
            if (Live.On)
            {
                _live = Text(Live.Status, Soft); Text("Costs a lot of fps. Only what you see, not your videos", Soft);
                p.CreateEnum("Live detail (higher = slower)", Color.white, Live.Detail, v => { Live.Detail = (Live.Size)v; Live.Switch(cfg, true); _redraw = true; });
            }
            p.CreateBool("Do new ones by itself", Green, cfg.DlssAuto, v => { Dlss5.Auto(v); _redraw = true; });
            if (!cfg.DlssAuto) SendButtons(p, "");
            _status = Text(Dlss5.Status, Color.white);
            Settings(p, cfg);
        }

        private static void SendButtons(Page p, string again)
        {
            p.CreateFunction("Do my last video" + again, Color.green, () => Send(false));
            p.CreateFunction("Do my last photo" + again, Color.green, () => Send(true));
        }
        private static void Send(bool photo) { var no = Dlss5.Send(photo); if (no != null) BoneMenuUi.Notify(no, 3f); }
        private static string Kept() => _cfg.DlssDeletePhoto ? "Normal videos are kept, normal photos get deleted when done" : "Your normal clip is kept, the DLSS 5 one is saved next to it";
        private static string Info() => Dlss5.Info;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Redraw() => _redraw = true;
        public static void Tick()
        {
            if (_page == null) return;
            if (_redraw) { _redraw = false; Draw(); return; }
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 0.5f;
            if (Dlss5.Remote && _cfg.Dlss && (PcLink.Changed != _seen || (_sure > 0f && Time.unscaledTime > _sure))) { if (Time.unscaledTime > _sure) _sure = 0f; Draw(); return; }     // another code, or the PC came or went
            if ((_status == null && _info == null) || Menu.CurrentPage != _page) return;
            if (_info != null && _info.ElementName != Info()) _info.ElementName = Info();
            if (_live != null && _live.ElementName != Live.Status) _live.ElementName = Live.Status;
            if (_status == null) return;
            var s = Dlss5.Status;
            if (_status.ElementName != s) _status.ElementName = s;
        }
    }
}
