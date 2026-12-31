using System;
using System.Collections;
using System.Reflection;
using UnityEngine;

namespace QuestShade
{
    // The "Finger Physics" mod gives everybody in the game 30 jointed finger parts and moves them for every picture, other players in a Fusion lobby too.
    // That is more than 1 ms per person. With the lobby settings on, the others get the game's own finger poses back; your own hands stay exactly as they are.
    // Its list of hands is public: other people's are only taken off that list here, nothing in the mod itself is changed.
    internal static class OthersFingers
    {
        private sealed class Hands { public object Key, Entry; public MonoBehaviour L, R; }
        private static readonly System.Collections.Generic.List<Hands> _off = new System.Collections.Generic.List<Hands>(), _new = new System.Collections.Generic.List<Hands>();
        private static IDictionary _all; private static FieldInfo _left, _right, _avatar; private static float _at; private static int _tries, _told; private static bool _dead;
        public static bool Off; // tests

        public static void Tick(bool on)
        {
            if (_dead || Time.unscaledTime < _at) return; _at = Time.unscaledTime + 1f; on &= !Off;
            try
            {
                if (_all == null) { if (!on || _tries++ > 30 || !Find()) return; }
                for (int i = _off.Count - 1; i >= 0; i--) { var h = _off[i]; if (h.L == null || h.R == null) { _off.RemoveAt(i); continue; } if (!on) { Back(h); _off.RemoveAt(i); } }
                if (!on) return;
                _new.Clear();
                foreach (DictionaryEntry e in _all)
                {
                    if (e.Value == null || !(_left.GetValue(e.Value) is MonoBehaviour l) || !(_right.GetValue(e.Value) is MonoBehaviour r) || l == null || r == null) continue;
                    if (BoneMenuUi.PlayerRoot() == null || FarModels.Mine == null || FarModels.Mine(l.transform)) continue;
                    _new.Add(new Hands { Key = e.Key, Entry = e.Value, L = l, R = r });
                }
                foreach (var h in _new) { _all.Remove(h.Key); h.L.gameObject.SetActive(false); h.R.gameObject.SetActive(false); _off.Add(h); if (_told++ < 5) Mod.Log.Msg("Finger Physics: only for your own hands now (lobby settings)"); }
            }
            catch (Exception e) { _dead = true; Mod.Log.Warning("Finger Physics: left alone (" + e.Message + ")"); }
        }

        private static void Back(Hands h)
        {
            h.L.gameObject.SetActive(true); h.R.gameObject.SetActive(true); if (!_all.Contains(h.Key)) _all.Add(h.Key, h.Entry);
            try // they may be wearing another avatar by now
            {
                var rig = h.L.GetComponentInParent<Il2CppSLZ.Marrow.RigManager>(); if (rig == null || rig.avatar == null) return; _avatar.SetValue(h.Entry, rig.avatar);
                foreach (var c in new[] { h.L, h.R }) c.GetType().GetMethod("OnAvatarSwapped")?.Invoke(c, new object[] { rig.avatar });
            }
            catch { }
        }

        private static bool Find()
        {
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (a.GetName().Name != "FingerPhysics") continue;
                var all = a.GetType("FingerPhysics.ArtOutputUpdatePatch")?.GetField("artRigToUsefulReferences", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as IDictionary; var t = a.GetType("FingerPhysics.BitsAndBobs");
                _left = t?.GetField("leftHandFingers"); _right = t?.GetField("rightHandFingers"); _avatar = t?.GetField("lastSetAvatar");
                if (all == null || _left == null || _right == null || _avatar == null) { _dead = true; Mod.Log.Msg("Finger Physics: another version than I know, left alone"); return false; }
                _all = all; return true;
            }
            return false;
        }
    }
}
