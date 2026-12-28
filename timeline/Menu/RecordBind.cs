using BoneLib;
using Il2CppSLZ.Marrow;
using Timeline.Settings;
using Timeline.WorldRecording.Utils;
using UnityEngine;

namespace Timeline.Menu
{
    // The controller button that starts a take, cancels its countdown and stops it.
    public static class RecordBind
    {
        const float holdTime = 0.5f;
        const float doubleTapTime = 0.4f;

        static bool wasDown = false;
        static bool usedThisPress = false;
        static float downSince = 0f;
        static float lastTap = -1f;

        public static void Update() {
            if (GlobalSettings.recordButton == RecordButton.Off) {
                return;
            }

            BaseController left = Player.LeftController;
            BaseController right = Player.RightController;

            if (!left || !right) {
                wasDown = false;
                return;
            }

            if (Pressed(IsDown(left, right), Time.unscaledTime)) {
                RecordingUtils.ToggleTake();
            }
        }

        static bool IsDown(BaseController left, BaseController right) {
            switch (GlobalSettings.recordButton) {
                case RecordButton.LeftStick: return left.GetThumbStick();
                case RecordButton.RightStick: return right.GetThumbStick();
                case RecordButton.BothSticks: return left.GetThumbStick() && right.GetThumbStick();
                case RecordButton.X: return left.GetAButton();
                case RecordButton.Y: return left.GetBButton();
                case RecordButton.A: return right.GetAButton();
                case RecordButton.B: return right.GetBButton();
                default: return false;
            }
        }

        // True once per press, hold or double tap.
        static bool Pressed(bool down, float now) {
            bool justDown = down && !wasDown;
            wasDown = down;

            if (justDown) {
                downSince = now;
                usedThisPress = false;
            }

            switch (GlobalSettings.recordPress) {
                case RecordPress.Press:
                    return justDown;

                case RecordPress.DoubleTap:
                    if (!justDown) {
                        return false;
                    }

                    if (lastTap >= 0f && now - lastTap <= doubleTapTime) {
                        lastTap = -1f;
                        return true;
                    }

                    lastTap = now;
                    return false;

                default:
                    if (!down || usedThisPress || now - downSince < holdTime) {
                        return false;
                    }

                    usedThisPress = true;
                    return true;
            }
        }

        public static string Describe() {
            string button = GlobalSettings.recordButton switch {
                RecordButton.LeftStick => "the left stick",
                RecordButton.RightStick => "the right stick",
                RecordButton.BothSticks => "both sticks",
                _ => GlobalSettings.recordButton.ToString()
            };

            if (GlobalSettings.recordButton == RecordButton.Off) {
                return "No button set";
            }

            return GlobalSettings.recordPress switch {
                RecordPress.Press => "Press " + button,
                RecordPress.DoubleTap => "Double tap " + button,
                _ => "Hold " + button
            };
        }
    }
}
