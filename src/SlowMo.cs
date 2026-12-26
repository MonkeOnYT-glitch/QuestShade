using UnityEngine;

namespace QuestShade
{
    internal static class SlowMo
    {
        // How slowed the game is right now: 0 = normal speed, 1 = full slow-mo. Turning it on and off is in QS Extras (or BONELAB's own button).
        public static float Intensity => Time.timeScale == 0f ? 0f : Mathf.Clamp01((1f - Time.timeScale) / 0.85f);
    }
}
