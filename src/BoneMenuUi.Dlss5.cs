using System.Runtime.CompilerServices;
using BoneLib.BoneMenu;
using UnityEngine;

namespace QuestShade
{
    // The DLSS 5 page. Everything about it is optional, and it says in plain text that videos and photos leave the headset.
    internal static class DlssMenu
    {
        private static readonly Color Green = new Color(0.46f, 0.88f, 0.16f), Warn = new Color(1f, 0.55f, 0.2f), Soft = new Color(0.75f, 0.8f, 0.86f);
        private static Page _page, _more; private static Config _cfg;
        private static FunctionElement _status, _info, _kept; private static bool _redraw, _down; private static float _next, _ask;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Build(Page root, Config cfg)
        {
            _cfg = cfg;
            _page = root.CreatePage("DLSS 5 (new)", Green, 0, false);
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
            p.RemoveAll(); _status = _info = null;
            if (Bans.Online) { Text(Bans.Short, Warn); if (Bans.Why.Length > 0) Text("Reason: " + Bans.Why, Soft); return; }
            Text("Sends to a server, NOT LOCAL", Warn);
            Text("Fully optional. Off unless you turn it on", Soft);
            Text("When it's on, every new video and photo is sent by itself", Warn);
            Text("Picture, sound and 3D data go to our PC, then get deleted", Soft);
            _kept = Text(Kept(), Soft);
            p.CreateBool("Use DLSS 5", Green, cfg.Dlss, v => { Dlss5.Switch(v); _ask = 0; _redraw = true; });
            if (!cfg.Dlss) return;
            p.CreateBool("Send new ones by itself", Green, cfg.DlssAuto, v => { Dlss5.Auto(v); _redraw = true; });
            _down = Dlss5.Waits;
            _info = Text(Info(), _down ? Warn : Soft);
            if (_down) p.CreateFunction("Queue for later", Color.green, () => BoneMenuUi.Notify(Dlss5.QueueLater() ?? "Nothing to queue", 4f));
            if (!cfg.DlssAuto) SendButtons(p, "");
            _status = Text(Dlss5.Status, Color.white);
            p.CreateEnum("Look", Color.white, cfg.DlssLook, v =>
            {
                cfg.DlssLook = (Dlss5.Look)v; var n = Dlss5.Looks[(int)cfg.DlssLook];
                cfg.DlssStrength = n[0]; cfg.DlssLight = n[1]; cfg.DlssDetail = n[2]; cfg.DlssSkin = n[3];
                cfg.SaveMenuSettings(); _redraw = true;
            });
            p.CreateInt("Strength % (100 = normal)", Green, Mathf.RoundToInt(cfg.DlssStrength * 100f), 10, 0, 200, v => { cfg.DlssStrength = v / 100f; cfg.SaveMenuSettings(); });
            p.CreateBool("Don't reconstruct face lighting", Color.white, cfg.DlssKeepFaces, v => { cfg.DlssKeepFaces = v; cfg.SaveMenuSettings(); });
            Text("On = faces keep the game's own light, the rest still gets DLSS 5", Soft);
            p.CreateFunction("Stop sending", Color.white, () => Dlss5.Cancel());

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

        private static void SendButtons(Page p, string again)
        {
            p.CreateFunction("Send my last video" + again, Color.green, () => Send(false));
            p.CreateFunction("Send my last photo" + again, Color.green, () => Send(true));
        }
        private static void Send(bool photo) { var no = Dlss5.Send(photo); if (no != null) BoneMenuUi.Notify(no, 3f); }
        private static string Kept() => _cfg.DlssDeletePhoto ? "Normal videos are kept, normal photos get deleted when done" : "Your normal clip is kept, the DLSS 5 one comes back in 1080p";
        private static string Info() => string.IsNullOrEmpty(Dlss5.Info) ? "Checking the server" : Dlss5.Info;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Redraw() => _redraw = true;
        public static void Tick()
        {
            if (_page == null) return;
            if (_redraw) { _redraw = false; Draw(); return; }
            if (_status == null || Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 0.5f;
            if (Menu.CurrentPage != _page) return;
            if (Time.unscaledTime > _ask) { _ask = Time.unscaledTime + 20f; Dlss5.AskInfo(); }
            if (Dlss5.Waits != _down) { Draw(); return; }
            if (_info != null && _info.ElementName != Info()) _info.ElementName = Info();
            var s = Dlss5.Status;
            if (_status.ElementName != s) _status.ElementName = s;
        }
    }
}
