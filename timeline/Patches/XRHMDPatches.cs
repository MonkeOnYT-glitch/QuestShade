using HarmonyLib;
using Il2CppSLZ.Marrow.Input;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Timeline.WorldRecording;

namespace Timeline.Patches
{

    [HarmonyPatch(typeof(XRHMD), nameof(XRHMD.IsUserPresent), MethodType.Getter)]
    public class XRHMDUserPresentPatch
    {
        public static void Postfix(ref bool __result) {
            // QuestShade: only while a scene is running, everybody has this now and not only people who film.
            if (WorldPlayer.recording || WorldPlayer.playing) {
                __result = true;
            }
        }
    }
}
