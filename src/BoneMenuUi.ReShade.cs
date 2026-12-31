using System.IO;
using System.Runtime.CompilerServices;
using BoneLib.BoneMenu;
using UnityEngine;

namespace QuestShade
{
    // PC: the real ReShade in the VR menu (RealShade.cs). Not to be mixed up with Presets > ReShade imports, which turns presets into QuestShade's own.
    internal static class ReShadeMenu
    {
        private static readonly Color Name = new Color(0.45f, 0.75f, 1f), Soft = new Color(0.75f, 0.8f, 0.86f);
        private static Page _page, _effects, _presets; private static Config _cfg; private static int _shown = -1; private static bool _was;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Build(Page root, Config cfg)
        {
            _cfg = cfg; _page = root.CreatePage("ReShade (the real one)", Name, 0, true);
            _effects = _page.CreatePage("Effects on / off", Color.white, 0, false); _presets = _page.CreatePage("Pick a preset", Color.white, 0, false);
            Draw();
        }
        private static void Text(string s, Page on = null) => (on ?? _page).CreateFunction(s, Soft, () => { }).SetProperty(ElementProperties.NoBorder);

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Tick() { if (_page != null && (_shown != RealShade.Version || _was != RealShade.Here)) Draw(); }

        private static void Draw()
        {
            _shown = RealShade.Version; _was = RealShade.Here; var p = _page; p.RemoveAll();
            if (!RealShade.Ready)
            {
                if (RealShade.Here && !RealShade.Refused) { Text("ReShade is starting..."); return; }
                Text(RealShade.Refused ? "Your ReShade is too old, get the newest one" : "ReShade isn't in your game yet. It's free");
                p.CreateFunction("Get it (opens reshade.me on your monitor)", Color.green, () => { RealShade.Get(); BoneMenuUi.Notify("Opened on your monitor. The game's path is copied: paste it in the installer.", 6f); });
                Text("1. Run its installer and pick BONELAB (the path is copied)");
                Text("2. Pick DirectX 10/11/12");
                Text("3. Tick OpenXR too to see it inside your headset");
                Text("4. Pick some effects, then restart BONELAB");
                Text("ReShade is made by crosire");
                return;
            }
            p.CreateBool("ReShade on", Name, RealShade.On, v => RealShade.Switch(v));
            p.CreatePageLink(_effects); p.CreatePageLink(_presets);
            p.CreateBool("In photos and videos too", Color.white, _cfg.ReShadeInVideos, v => { _cfg.ReShadeInVideos = v; _cfg.SaveMenuSettings(); });
            Text(RealShade.InHeadset ? "You see it in your headset and on your monitor" : "On your monitor. For your headset too, tick OpenXR in its installer");
            Text("The Home key on your keyboard opens all of ReShade");

            _effects.RemoveAll();
            if (RealShade.Effects.Count == 0) Text("No effects yet. Pick some in ReShade's installer", _effects);
            foreach (var e in RealShade.Effects) { var x = e; _effects.CreateBool(x.Name, Color.white, x.On, v => RealShade.Switch(x.File, x.Name, v)); }
            _presets.RemoveAll();
            foreach (var f in RealShade.Presets())
            {
                var x = f; bool now = string.Equals(Path.GetFileName(x), Path.GetFileName(RealShade.Preset), System.StringComparison.OrdinalIgnoreCase);
                _presets.CreateFunction((now ? "> " : "") + Path.GetFileNameWithoutExtension(x), now ? Color.green : Color.white, () => RealShade.Use(x));
            }
        }
    }
}
