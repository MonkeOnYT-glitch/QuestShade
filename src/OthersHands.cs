using System;
using Il2CppSLZ.Marrow;
using UnityEngine;

namespace QuestShade
{
    // The hands of everybody in a lobby look for things to grab in every picture. What other players really grab is decided on their own headset and
    // sent over, so with the lobby settings on their hands don't search here. Your own hands are never touched.
    internal static class OthersHands
    {
        private static float _at; private static bool _dead, _on;
        public static bool Off = true; // not tried on a headset yet

        public static void Tick(bool on)
        {
            on &= !Off; if (_dead || (!on && !_on) || Time.unscaledTime < _at) return; _at = Time.unscaledTime + 1f; var me = BoneMenuUi.PlayerRoot(); if (me == null) return;
            try
            {
                foreach (var ph in UnityEngine.Object.FindObjectsOfType<PhysicsRig>()) if (ph != null && !ph.transform.IsChildOf(me)) { Rest(ph.leftHand, on); Rest(ph.rightHand, on); }
                _on = on;
            }
            catch (Exception e) { _dead = true; Mod.Log.Warning("Other players' hands: left alone (" + e.Message + ")"); }
        }

        private static void Rest(Hand h, bool rest)
        {
            if (h == null || h.hoverLocked == rest || h.AttachedReceiver != null) return; // holding something: Fusion looks after that
            if (rest) { h.HoveringReceiver = null; h.farHoveringReciever = null; h.HoverLock(); } else h.HoverUnlock();
        }
    }
}
