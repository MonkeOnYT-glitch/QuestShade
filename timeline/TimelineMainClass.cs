using System;
using System.Linq;
using BoneLib;
using BoneLib.BoneMenu;
using HarmonyLib;
using Il2CppSLZ.Bonelab;
using Il2CppSLZ.Marrow;
using Il2CppSLZ.Marrow.Audio;
using MelonLoader;
using Timeline.Audio;
using Timeline.CameraRelated;
using Timeline.Logging;
using Timeline.Menu;
using Timeline.Serialization;
using Timeline.Serialization.Binary;
using Timeline.Serialization.Registry;
using Timeline.Settings;
using Timeline.Utils;
using Timeline.WorldRecording;
using Timeline.WorldRecording.Extras.Impl;
using Timeline.WorldRecording.Extras.Visual;
using Timeline.WorldRecording.Recorders;
using Timeline.WorldRecording.StateCapturers;
using Timeline.WorldRecording.Utils;
using UnityEngine;
using static MelonLoader.MelonLogger;

namespace Timeline
{
    public static class TimelineModInfo {
        public const string VERSION = "0.7.2";
    }
    public class TimelineMainClass : MelonMod
    {
        public static TimelineHolder timelineHolder;
        public static UIRig uiRig;
        public static bool waitingForInit = false;
        public static float initTime = 2f;

        public static float lastDeltaTime = 0f;
        
        // QuestShade: the copy inside QuestShade starts late, QuestShade calls this itself then. MelonLoader may do it as well.
        private static bool started = false;

        public override void OnInitializeMelon()
        {
            if (started) {
                return;
            }
            started = true;

            TimelineLogger.SetLoggerInstance(LoggerInstance);

            GlobalSettings.Initialize();

            SaveManager.ValidateDirectories();
            TimelineAudioManager.ValidateDirectories();

            AssetBundle uiBundle = null;
            if (!HelperMethods.IsAndroid())
            {
                uiBundle = AssetBundle.LoadFromMemory(EmbeddedResourceHelper.GetResourceBytes("timeline.assets"));
            }
            else
            {
                uiBundle = AssetBundle.LoadFromMemory(EmbeddedResourceHelper.GetResourceBytes("timeline.quest.assets"));
            }

            TimelineAssets.LoadAssets(uiBundle);

            // QuestShade: the updater is left out, QuestShade updates this copy.
            BonemenuHandler.Initialize();
            

            SerializableRegistry.RegisterAll();

            try {
                TimelineGore.Mod.Start(BonemenuHandler.gorePage);
            }
            catch (Exception ex) {
                TimelineLogger.Error("Gore could not start: " + ex);
            }
        }

        public override void OnUpdate()
        {
            // Gore comes after the actors have moved.
            try {
                UpdateTimeline();
            }
            finally {
                TimelineGore.Mod.Update();
            }
        }

        public override void OnFixedUpdate()
        {
            TimelineGore.Mod.FixedUpdate();
        }

        public override void OnLateUpdate()
        {
            Patches.Rigmanager.PlayerArtPatch.LateUpdate();
            TimelineGore.Mod.LateUpdate();
        }
        
        // We need it early
        [HarmonyPatch(typeof(UIRig), "Awake")]
        public class RigManagerAwakePatch
        {
            public static void Prefix(UIRig __instance)
            {
                TimelineMainClass.waitingForInit = true;
                TimelineMainClass.initTime = 2f;
                TimelineMainClass.uiRig = __instance;

                TimelineLogger.Debug("UI Rig awake!");
            }
        }

        private void InitializeTimeline() {
            RuntimeCapturedAssets.CaptureAssets();
            BoneMover.Prepare();

            // TODO: Move this somewhere else
            AudioSourceComponentManager.cachedAudioSources.Clear();

            if (!HelperMethods.IsAndroid())
            {

                GameObject spectatorCamera = uiRig.transform.parent.Find("Spectator Camera").gameObject;
                GameObject dupedCamera = GameObject.Instantiate(spectatorCamera);
                CameraController controller = dupedCamera.AddComponent<CameraController>();
                Camera camera = dupedCamera.GetComponentInChildren<Camera>(true);
                controller.camera = camera;
                camera.gameObject.SetActive(true);
                camera.depth = 100;
                timelineHolder = new TimelineHolder(controller);
            }
            else {
                timelineHolder = new TimelineHolder();
            }
           
            timelineHolder.StartUI();
            TimelineLogger.Debug("UI Started!");
        }

        private void UpdateTimeline()
        {
            // QuestShade: the game limits deltaTime to 1/30 s, so below 30 fps scenes ran too slowly and drifted away from the voices.
            lastDeltaTime = Mathf.Min(Time.unscaledDeltaTime, 0.25f) * Time.timeScale;

            TimelineAudioManager.UpdateMicrophone();
            SaveManager.Update();

            if (waitingForInit) {
                initTime -= lastDeltaTime;
                if (initTime <= 0) {
                    InitializeTimeline();
                    waitingForInit = false;
                }
            }

            if (timelineHolder != null)
            {
                TimerManager.Update();
                RecordBind.Update();
                RecordingUtils.Update();
                BonemenuHandler.Update();

                if (!HelperMethods.IsAndroid()) {
                    bool ignoreUI = timelineHolder.IgnoreUIInputs();

                    if (!ignoreUI)
                    {

                        if (Input.GetKeyDown(KeyCode.F4))
                        {
                            timelineHolder.HideAll(!timelineHolder.isHiddenCompletely);
                        }

                        if (Input.GetKeyDown(KeyCode.Space) && !timelineHolder.isHiddenCompletely)
                        {
                            if (timelineHolder.playing)
                            {
                                timelineHolder.Pause();
                            }
                            else
                            {
                                timelineHolder.Play();
                            }
                        }

                        if (!timelineHolder.isHiddenCompletely)
                        {
                            if (Input.GetKeyDown(KeyCode.H))
                            {
                                timelineHolder.HideUI(!timelineHolder.isUiHidden);
                            }
                        }
                    }
                }

                timelineHolder.worldPlayer.Update();

                if (!HelperMethods.IsAndroid()) {
                    timelineHolder.Update();
                }

                if (WorldPlayer.recording && GlobalSettings.stopRecordingBind)
                {
                    if (Player.LeftController.GetMenuTap() && !Player.LeftHand.HasAttachedObject())
                    {
                        RecordingUtils.StopTake();
                    }
                }
            }
        }
    }
}