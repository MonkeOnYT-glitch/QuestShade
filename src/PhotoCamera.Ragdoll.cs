using System;
using UnityEngine;

namespace QuestShade
{
    // Ragdolling (a ragdoll mod, or dying): body-mounted cameras stop following your headset and stay locked to the body bone they're
    // mounted on (head for first person / helmet, chest for chest / police / shoulder), rotation and all. See BodyLock.
    // The game says right away when the body is switched off. Your body's head being far from yours is only the second sign: in a real
    // ragdoll the headset's place falls along with the body, so for a long time (or always) it isn't far enough.
    internal sealed partial class PhotoCamera
    {
        public Func<bool, Transform> BodyBone;   // true = head, false = chest (the physics body, which goes limp)
        public Func<bool> PlayerDying, BodyLimp;
        private readonly BodyLock _bodyLock = new BodyLock(); private CamMode _lockMode; private bool _limpFailed;
        private bool _boneLocked => _bodyLock.Locked;

        private void RagdollLock(Transform hmd, float dt, ref Vector3 lp, ref Quaternion lr)
        {
            if (!BodyMode || BodyBone == null || _following || hmd == null) { _bodyLock.Reset(); return; }
            bool headMode = OnHead;
            if (Mode != _lockMode) { _lockMode = Mode; _bodyLock.Reset(); }
            Transform bone = null, head = null;
            try { bone = BodyBone(headMode); head = headMode ? bone : BodyBone(true); } catch { }
            if (bone == null || head == null) { _bodyLock.Reset(); return; }
            bool dying = false, limp = false; try { dying = PlayerDying != null && PlayerDying(); } catch { }
            if (BodyLimp != null && !_limpFailed) try { limp = BodyLimp(); } catch (Exception e) { _limpFailed = true; Mod.Log.Warning("Camera: can't tell if you're ragdolled: " + e.Message); }
            float sep = Vector3.Distance(head.position, hmd.position); var at = bone.position;
            if (dying || limp)
            {
                if (headMode) { var inv = Quaternion.Inverse(hmd.rotation); _bodyLock.Guess(inv * (lp - hmd.position), inv * lr); }     // the body's head looks the same way as yours
                else _bodyLock.Guess(new Vector3(0f, 0.05f, 0.18f), Quaternion.identity);
            }
            int said = _bodyLock.Tick(dying || limp, sep, at, bone.rotation, dt, ref lp, ref lr);
            if (said > 0) Mod.Log.Msg($"Camera: you went limp ({(dying ? "dying" : limp ? "ragdoll" : "far from your body")}, body {sep:0.00} m from your head), locked to your {(headMode ? "head" : "chest")}");
            else if (said < 0) Mod.Log.Msg("Camera: body back, following your head again");
            if (_bodyLock.Locked) lp = AvoidWalls(at, lp);      // face down on the floor, the lens must not look through it
        }
    }
}
