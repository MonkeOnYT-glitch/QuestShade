using System;
using System.Collections.Generic;

namespace QuestShade
{
    // Picks the last crash out of Android's crash log. No game code in here, so it can be tested on a PC.
    internal static class CrashText
    {
        // The newest report: from its line of stars (or its "Fatal signal" / "FATAL EXCEPTION" line) to the end. Memory dumps are left out.
        public static List<string> Newest(string log, int max = 70)
        {
            var all = (log ?? "").Replace("\r", "").Split('\n');
            int from = -1;
            for (int i = 0; i < all.Length; i++) if (all[i].Contains("*** *** ***")) from = i;
            if (from < 0) for (int i = 0; i < all.Length; i++) if (all[i].Contains("FATAL EXCEPTION") || all[i].Contains("Fatal signal")) from = i;
            var o = new List<string>();
            if (from < 0) return o;
            for (int i = from; i < all.Length && o.Count < max; i++)
            {
                var l = all[i].TrimEnd();
                if (l.Length == 0 || l.Contains("*** *** ***") || l.StartsWith("---------")) continue;
                if (l.StartsWith("memory near") || l.StartsWith("stack:") || l.StartsWith("memory map")) break;
                o.Add(l.Length > 300 ? l.Substring(0, 300) : l);
            }
            return o;
        }
    }
}
