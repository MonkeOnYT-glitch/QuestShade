using System.Runtime.CompilerServices;
using UnityEngine;

namespace QuestShadeExtras
{
    // Only called with BoneLib there.
    internal static class Hands
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static GameObject Held(int hand)
        {
            var h = hand == 1 ? BoneLib.Player.LeftHand : BoneLib.Player.RightHand;
            return h != null ? h.m_CurrentAttachedGO : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static Transform Item(GameObject go)
        {
            var e = go != null ? go.GetComponentInParent<Il2CppSLZ.Marrow.Interaction.MarrowEntity>() : null;
            return e != null ? e.transform : null;
        }
    }
}
