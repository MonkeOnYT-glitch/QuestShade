using BoneLib;
using Il2CppSLZ.Marrow;
using Il2CppSLZ.Marrow.Audio;
using Il2CppSLZ.Marrow.Data;
using Il2CppSLZ.Marrow.Interaction;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Timeline.Audio;
using Timeline.Logging;
using Timeline.Menu;
using Timeline.Settings;
using Timeline.Utils;
using Timeline.WorldRecording.Components;
using Timeline.WorldRecording.Recorders;
using UnityEngine;

namespace Timeline.WorldRecording.Utils
{
    public class RecordingUtils
    {

        public static MarrowEntity GetEntityFromObject(GameObject gameObject) {
            
            return gameObject.GetComponentInParent<MarrowEntity>(true);
        }

        public static T GetMarrowEntityRecorderFromGameObject<T>(GameObject gameObject, bool createIfNonExistant = false) where T : MarrowEntityRecorder {
            MarrowEntity marrowEntity = GetEntityFromObject(gameObject);

            if (marrowEntity) {
                MarrowEntityRecorder marrowEntityRecorder = MarrowEntityRecorder.TryGetRecorderFromCache(marrowEntity);

                if (marrowEntityRecorder != null)
                {
                    return (T) marrowEntityRecorder;
                }
                else {
                    if (createIfNonExistant) {
                        Type properRecorderType = GetProperRecorderTypeForEntity(marrowEntity);

                        if (properRecorderType == null) {
                            return null;
                        }

                        MarrowEntityRecorder recorderCreated = (MarrowEntityRecorder) Activator.CreateInstance(properRecorderType);
                        recorderCreated.useWorldEntity = GlobalSettings.useWorldObject;
                        
                        recorderCreated.scale = marrowEntity.transform.localScale;
                        recorderCreated.OnInitializedRecording(marrowEntity);

                        // Capture the first frame it was ever marked as recorded because otherwise it might be slightly late due to the timestep recording process
                        recorderCreated.recording = true;
                        recorderCreated.ForceCapture(0);

                        TryAddRecorderComponentsToBodies(marrowEntity);

                        if (ShouldHaveInitTime(marrowEntity)) {
                            // Create entity recorder with initialization time of the current playhead time.
                            // This allows for people to pull out mags without them already being in the scene
                            recorderCreated.initTime = WorldPlayer.playHead;
                        }
                        
                        // Was created
                        TimelineMainClass.timelineHolder.worldPlayer.AddRecorderToRecord(recorderCreated);

                        return (T) recorderCreated;
                    }
                }
            }

            return null;
        }

        public static void TryAddRecorderComponentsToBodies(MarrowEntity root) {
            foreach (var body in root.Bodies) {
                if (body.GetComponent<CollisionRecorder>()) {
                    continue;
                }

                body.gameObject.AddComponent<CollisionRecorder>();
            }
        }

        // Is it a mag or bullet casing/shell
        internal static bool ShouldHaveInitTime(MarrowEntity marrowEntity) {
            if (marrowEntity.GetComponentInChildren<CartridgeData>() || marrowEntity.GetComponentInChildren<FirearmCartridge>()) {
                return true;
            }

            if (marrowEntity.GetComponentInChildren<Magazine>())
            {
                return true;
            }

            return false;
        }

        private static Type GetProperRecorderTypeForEntity(MarrowEntity marrowEntity) {

            // We certainly do NOT want to spawn an entire rig.
            if (marrowEntity.GetComponentInChildren<PhysicsRig>())
            {
                return null;
            }

            if (marrowEntity.GetComponentInChildren<Gun>()) {
                return typeof(GunRecorder);
            }

            if (marrowEntity.GetComponentInChildren<Atv>())
            {
                return typeof(ATVRecorder);
            }

            return typeof(MarrowEntityRecorder);
        }

        // Three beeps, then the take starts. The actors of older takes get loaded in the meantime.
        const float firstBeep = 0.1f;
        const float secondBeep = 1f;
        const float takeStart = 2f;

        public static bool Counting { get; private set; }

        private static float countdown = 0f;
        private static int beeps = 0;
        private static float slowestFrame = 0f;

        public static void ToggleTake() {
            if (Counting || WorldPlayer.recording) {
                StopTake();
            }
            else {
                AttemptBeginRecordingSequence();
            }
        }

        public static void StopTake() {
            if (TimelineMainClass.timelineHolder == null) {
                return;
            }

            WorldPlayer player = TimelineMainClass.timelineHolder.worldPlayer;

            if (Counting) {
                Counting = false;
                player.CancelRecording();
                TimelineAudioManager.CloseMicrophone();
                Beep(0.7f);
                return;
            }

            bool wasRecording = WorldPlayer.recording;
            float length = WorldPlayer.playHead;

            player.Stop();

            if (wasRecording) {
                Beep(0.7f);
                BonemenuHandler.Notify("Take saved to the scene", BonemenuHandler.TimeText(length) + ", " + BonemenuHandler.ActorsText());
            }
        }

        public static void ForgetCountdown() {
            Counting = false;
        }

        private static void Beep(float pitch) {
            Audio3dManager.Play2dOneShot(TimelineAssets.singularBeep, Audio3dManager.hardInteraction, new Il2CppSystem.Nullable<float>(1f), new Il2CppSystem.Nullable<float>(pitch));
        }

        public static void AttemptBeginRecordingSequence()
        {
            if (WorldPlayer.recording || Counting || TimelineMainClass.timelineHolder == null || Timeline.Serialization.SaveManager.Loading)
            {
                return;
            }

            var timer = System.Diagnostics.Stopwatch.StartNew();
            WorldPlayer player = TimelineMainClass.timelineHolder.worldPlayer;

            player.Stop();

            // Playhead at 0, no callback call. Its like it never happened....
            player.Play(0, false);

            // Pre record to allow for people to pickup props to use during the (Ding ding ding) thing.
            WorldPlayer.recording = true;

            player.BeginPreparing(takeStart - 0.4f);

            if (GlobalSettings.recordAvatar && GlobalSettings.recordMicrophoneClip) {
                TimelineAudioManager.OpenMicrophone();
            }

            countdown = 0f;
            beeps = 0;
            slowestFrame = 0f;
            Counting = true;

            TimelineLogger.Msg($"Countdown started in {timer.ElapsedMilliseconds} ms");
        }

        public static void Update() {
            if (!Counting) {
                return;
            }

            // Something else stopped it, like Play in the menu.
            if (!WorldPlayer.recording) {
                Counting = false;
                TimelineAudioManager.CloseMicrophone();
                return;
            }

            // The frame of the button press itself is in the first one.
            slowestFrame = Mathf.Max(slowestFrame, Time.unscaledDeltaTime);

            // Loading an actor can take a moment, that should not eat the countdown.
            countdown += Mathf.Min(TimelineMainClass.lastDeltaTime, 0.05f);

            if (beeps == 0 && countdown >= firstBeep) {
                beeps = 1;
                Beep(1f);
            }

            if (beeps == 1 && countdown >= secondBeep) {
                beeps = 2;
                Beep(1f);
            }

            if (countdown < takeStart) {
                return;
            }

            Counting = false;

            try {
                StartTake();
            }
            catch (Exception ex) {
                TimelineLogger.Error("The take could not start: " + ex);
                TimelineMainClass.timelineHolder.worldPlayer.Stop();
                TimelineAudioManager.CloseMicrophone();
            }
        }

        private static void StartTake() {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            WorldPlayer player = TimelineMainClass.timelineHolder.worldPlayer;

            player.FinishPreparing();
            Beep(2f);

            if (GlobalSettings.recordAvatar)
            {
                RigmanagerRecorder recorder = new RigmanagerRecorder();
                recorder.OnInitializedRecording(Player.RigManager);

                TimelineMainClass.timelineHolder.worldPlayer.AddRecorderToRecord(recorder);

                if (Player.LeftHand.HasAttachedObject()) {
                    MarrowEntityRecorder marrowEntityRecorder = RecordingUtils.GetMarrowEntityRecorderFromGameObject<MarrowEntityRecorder>(Player.LeftHand.m_CurrentAttachedGO, true);

                    if (marrowEntityRecorder != null) {
                        marrowEntityRecorder.PinToAvailableActorBone(recorder, HumanBodyBones.LeftHand);
                    }
                    
                }

                if (Player.RightHand.HasAttachedObject())
                {
                    MarrowEntityRecorder marrowEntityRecorder = RecordingUtils.GetMarrowEntityRecorderFromGameObject<MarrowEntityRecorder>(Player.RightHand.m_CurrentAttachedGO, true);
                    if (marrowEntityRecorder != null)
                    {
                        marrowEntityRecorder.PinToAvailableActorBone(recorder, HumanBodyBones.RightHand);
                    }
                }

                WorldPlayer.currentRigmanagerRecorder = recorder;
            }

            AudioClip referenceTrack = null;

            if (GlobalSettings.referenceTrackName != "None") {
                referenceTrack = TimelineAudioManager.AttemptLoad(GlobalSettings.referenceTrackName);
            }

            player.StartRecording(true, referenceTrack);
            WorldPlayer.playHead = 0f;

            TimelineLogger.Msg($"Take started in {timer.ElapsedMilliseconds} ms, the slowest frame of the countdown was {slowestFrame * 1000f:0} ms");
        }
    }
}
