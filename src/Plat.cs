using UnityEngine;

namespace QuestShade
{
    // One DLL for both: everything that differs between Quest and PC asks here. What only one of them has goes into its own [NoInlining] method,
    // so the other one never even looks for it (a missing class only hurts when the method using it gets compiled).
    internal static class Plat
    {
        private static int _is;
        public static bool Quest { get { if (_is == 0) _is = Application.platform == RuntimePlatform.Android ? 1 : 2; return _is == 1; } }
        public static bool PC => !Quest;
    }
}
