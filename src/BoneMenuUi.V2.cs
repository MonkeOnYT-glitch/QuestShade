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
            perf.CreateBool("Smooth head turning (72 Hz when slow)", Color.white, cfg.SmoothTurning, v => { cfg.SmoothTurning = v; cfg.SaveMenuSettings(); });
        }

        private static void Mark(FunctionElement[] list, int on)
        {
            for (int i = 0; i < list.Length; i++) if (list[i] != null) list[i].ElementColor = i == on ? Color.green : Color.white;
        }
    }
}
