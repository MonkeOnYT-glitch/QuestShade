using System;
using System.Runtime.CompilerServices;
using BoneLib.BoneMenu;
using UnityEngine;

namespace QuestShade
{
    // The performance modes.
    internal static class MenuV2
    {
        private static readonly FunctionElement[] _perf = new FunctionElement[4];

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Performance(Page root, Mod mod, Config cfg)
        {
            var perf = root.CreatePage("Performance", Color.white, 0, true);
            string[] names = { "", "Max FPS", "Balanced", "Best looking" };
            for (int i = 1; i < 4; i++)
            {
                int m = i;
                _perf[i] = perf.CreateFunction(names[i], Color.white, () =>
                {
                    cfg.ApplyPerfMode((PerfMode)m); mod.RefreshCamera(); mod.ReapplyEffects(); Lighting.Reapply(); Mark(_perf, m);
                    BoneMenuUi.Notify(names[m] + " is on. Switches in the other pages may still show their old state until you restart.", 4f);
                });
            }
            Mark(_perf, (int)cfg.Perf);
            perf.CreateBool("Dynamic performance", Color.white, cfg.DynamicPerf, v => { cfg.DynamicPerf = v; cfg.SaveMenuSettings(); });
            if (Plat.Quest) perf.CreateBool("Smooth head turning (72 Hz when slow)", Color.white, cfg.SmoothTurning, v => { cfg.SmoothTurning = v; cfg.SaveMenuSettings(); });
        }

        // One switch for lobbies: a bit less detail in the distance, a lot less lag.
        // One page, two jobs: in a Fusion lobby it is about the lobby (on unless switched off), anywhere else an optional extra (off unless switched on).
        // Without Fusion it isn't there at all.
        private static Page _light; private static BoolElement _lightOn; private static FunctionElement _lightWhat; private static bool _lightLobby;
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Fusion(Page root, Config cfg)
        {
            _light = null; if (!FusionLink.Installed) return; _lightLobby = Plat.PC || FusionLink.InLobby;
            var p = root.CreatePage(LightName, new Color(0.35f, 0.8f, 1f), 0, true);
            _lightOn = p.CreateBool("Enable", Color.green, _lightLobby ? cfg.FusionLight : cfg.SoloLight, v =>
            {
                if (_lightLobby) cfg.FusionLight = v; else cfg.SoloLight = v; cfg.SaveMenuSettings();
                BoneMenuUi.Notify(v ? "On: a lot less lag. Things further away get simpler models, and the picture gets a little softer when the headset can't keep up." : "Off: full detail.", 4f);
            });
            _lightWhat = p.CreateFunction(LightWhat, Color.gray, () => { });
            p.CreateFunction("Softer picture only when it lags", Color.gray, () => { });
            _light = p;
        }
        private static string LightName => _lightLobby ? "Fusion Optimizations" : "Optional Performance Settings";
        private static string LightWhat => _lightLobby ? "Far away players look simpler" : "Far away things look simpler";
        public static void FusionTick(Config cfg)
        {
            if (_light == null || Plat.PC || FusionLink.InLobby == _lightLobby) return; _lightLobby = FusionLink.InLobby;
            _lightOn.Value = _lightLobby ? cfg.FusionLight : cfg.SoloLight; _lightWhat.ElementName = LightWhat; _light.Name = LightName;
        }

        private static void Mark(FunctionElement[] list, int on)
        {
            for (int i = 0; i < list.Length; i++) if (list[i] != null) list[i].ElementColor = i == on ? Color.green : Color.white;
        }
    }
}
