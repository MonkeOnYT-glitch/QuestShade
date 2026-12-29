using BoneLib.BoneMenu;
using BoneLib.Notifications;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Timeline.Audio;
using Timeline.Logging;
using Timeline.Serialization;
using Timeline.Settings;
using Timeline.WorldRecording;
using Timeline.WorldRecording.Recorders;
using Timeline.WorldRecording.Utils;
using UnityEngine;

namespace Timeline.Menu
{
    public class BonemenuHandler
    {
        static Page mainPage;
        static Page takesPage;
        static Page musicPage;
        static Page voicePage;
        static Page devicesPage;
        static Page savingPage;
        public static Page gorePage;

        static FunctionElement status;
        static FunctionElement record;
        static FunctionElement bindStatus;


        static string takesShown = null;
        static float refreshIn = 0f;

        // The menu keeps showing this name after a level change, so it is remembered here and not in the scene.
        static string saveName = "default";

        public static void Initialize() {
            mainPage = Page.Root.CreatePage("Timeline", MenuArt.Accent);
            MenuArt.Style(mainPage, "timeline");

            status = Label(mainPage, "Ready");

            record = Button(mainPage, "Record", MenuArt.Bright, "record", () => {
                if (Ready()) {
                    RecordingUtils.ToggleTake();
                }
                RefreshStatus();
            });

            Button(mainPage, "Play", MenuArt.Bright, "play", () => {
                if (!Ready()) {
                    return;
                }

                WorldPlayer player = TimelineMainClass.timelineHolder.worldPlayer;
                AudioClip track = TimelineAudioManager.AttemptLoad(GlobalSettings.referenceTrackName);

                if (WorldPlayer.paused)
                {
                    player.Play(0, true, track);
                }
                else {
                    player.Stop(false);
                    player.PlayWhenReady(track);
                }
                RefreshStatus();
            });

            Button(mainPage, "Pause", MenuArt.Accent, "pause", () => {
                // Pausing a take would leave it running without recording anything.
                if (Ready() && !WorldPlayer.recording) {
                    TimelineMainClass.timelineHolder.worldPlayer.Pause();
                }
                RefreshStatus();
            });

            Button(mainPage, "Stop", MenuArt.Text, "stop", () => {
                if (Ready()) {
                    RecordingUtils.StopTake();
                }
                RefreshStatus();
            });

            takesPage = SubPage(mainPage, "Takes", "takes");
            Page bindPage = SubPage(mainPage, "Record Button", "bind");
            Page settingsPage = SubPage(mainPage, "Settings", "settings");
            savingPage = SubPage(mainPage, "Save and Load", "saving");
            gorePage = SubPage(mainPage, "Gore", "gore");
            // QuestShade: no Updates page, this copy gets its updates together with QuestShade.

            // A little closer together, or the last button falls off the page.
            mainPage.ElementSpacing = 53f;

            PopulateBindPage(bindPage);
            PopulateSettingsPage(settingsPage);
            PopulateSavingPage();

            BoneLib.BoneMenu.Menu.OnPageOpened += OnPageOpened;
        }

        static void OnPageOpened(Page page) {
            try {
                if (page == mainPage) {
                    RefreshStatus();
                }
                else if (page == takesPage) {
                    PopulateTakesPage();
                }
                else if (page == musicPage) {
                    PopulateMusicPage();
                }
                else if (page == voicePage) {
                    PopulateVoicePage();
                }
                else if (page == devicesPage) {
                    PopulateDevicesPage();
                }
                else if (page == savingPage) {
                    PopulateSavingPage();
                }
            }
            catch (Exception ex) {
                TimelineLogger.Error("Menu: " + ex);
            }
        }

        // Keeps the time on the first page going.
        public static void Update() {
            refreshIn -= Time.unscaledDeltaTime;
            if (refreshIn > 0f) {
                return;
            }
            refreshIn = 0.5f;


            if (mainPage != null && BoneLib.BoneMenu.Menu.CurrentPage == mainPage) {
                RefreshStatus();
            }
        }

        static void RefreshStatus() {
            bool busy = RecordingUtils.Counting || WorldPlayer.recording;
            string text;
            Color color = MenuArt.Text;

            if (TimelineMainClass.timelineHolder == null) {
                text = "Load a level first";
                color = MenuArt.Quiet;
            }
            else if (SaveManager.Loading) {
                text = "Loading...";
                color = MenuArt.Bright;
            }
            else if (RecordingUtils.Counting) {
                text = "Get ready...";
                color = MenuArt.Bright;
            }
            else if (WorldPlayer.recording) {
                text = "Recording  " + TimeText(WorldPlayer.playHead);
                color = MenuArt.Bright;
            }
            else if (WorldPlayer.playing || WorldPlayer.paused) {
                text = (WorldPlayer.paused ? "Paused  " : "Playing  ") + TimeText(WorldPlayer.playHead) + " of " + TimeText(TimelineMainClass.timelineHolder.worldPlayer.totalSceneLength);
                color = WorldPlayer.paused ? MenuArt.Accent : MenuArt.Bright;
            }
            else if (Actors() == 0) {
                text = "Empty scene";
                color = MenuArt.Quiet;
            }
            else {
                text = ActorsText() + ", " + TimeText(TimelineMainClass.timelineHolder.worldPlayer.totalSceneLength);
            }

            // Every change redraws the element.
            if (status.ElementName != text) {
                status.ElementName = text;
                status.ElementColor = color;
            }

            string wanted = busy ? "Stop Recording" : "Record";
            if (record.ElementName != wanted) {
                record.ElementName = wanted;
                MenuArt.Style(record, busy ? "stoprecording" : "record");
            }
        }

        static int Actors() {
            return WorldPlayer.Instance == null ? 0 : WorldPlayer.Instance.playbackRecorders.Count(x => x is RigmanagerRecorder);
        }

        public static string ActorsText() {
            int actors = Actors();
            return actors == 1 ? "1 actor" : actors + " actors";
        }

        public static string TimeText(float seconds) {
            int whole = Mathf.Max(0, Mathf.FloorToInt(seconds));
            return $"{whole / 60}:{whole % 60:00}";
        }

        public static void Notify(string title, string message) {
            try {
                Notifier.Send(new Notification() {
                    Title = title,
                    Message = message,
                    ShowTitleOnPopup = true,
                    PopupLength = 2f,
                    Type = NotificationType.Success
                });
            }
            catch (Exception ex) {
                TimelineLogger.Debug("Notification: " + ex.Message);
            }
        }

        // The world player only exists a moment after a level has loaded.
        static bool Ready() {
            return !SaveManager.Loading && TimelineMainClass.timelineHolder != null && TimelineMainClass.timelineHolder.worldPlayer != null;
        }

        static FunctionElement Label(Page page, string text) {
            FunctionElement element = page.CreateFunction(text, MenuArt.Quiet, () => { });
            element.SetProperty(ElementProperties.NoBorder);
            return element;
        }

        static FunctionElement Button(Page page, string name, Color color, string picture, Action pressed) {
            FunctionElement element = page.CreateFunction(name, color, pressed);
            MenuArt.Style(element, picture);
            return element;
        }

        static Page SubPage(Page parent, string name, string picture) {
            Page page = parent.CreatePage(name, MenuArt.Text, 0, false);
            MenuArt.Style(page, picture);
            MenuArt.Style(parent.CreatePageLink(page), picture);
            return page;
        }

        static void Toggle(Page page, string name, bool value, string tooltip, Action<bool> changed) {
            page.CreateBool(name, MenuArt.Text, value, (b) =>
            {
                changed(b);
                GlobalSettings.Save();
            }).SetTooltip(tooltip);
        }

        private static void PopulateTakesPage() {
            List<RigmanagerRecorder> actors = new List<RigmanagerRecorder>();

            if (WorldPlayer.Instance != null) {
                // Just rig recorders for now, lots of objects get spawned and it would be a bit nightmarish to handle them through this silly Bonemenu.
                actors.AddRange(WorldPlayer.Instance.playbackRecorders.OfType<RigmanagerRecorder>());
            }

            // Pages are never thrown away by the menu, so only make new ones when something changed.
            string now = WorldPlayer.Instance?.GetHashCode() + ":" + string.Join(",", actors.Select(x => x.GetHashCode()));
            if (now == takesShown) {
                return;
            }
            takesShown = now;

            takesPage.RemoveAll();

            Label(takesPage, actors.Count == 0 ? "No takes yet" : ActorsText());

            foreach (var actor in actors) {
                CreateRecorderPage(actor);
            }

            if (actors.Count == 0) {
                return;
            }

            Button(takesPage, "Remove Last Take", MenuArt.Accent, "removelast", () =>
            {
                if (!Ready()) {
                    return;
                }

                TimelineMainClass.timelineHolder.worldPlayer.Stop();
                TimelineMainClass.timelineHolder.worldPlayer.RemoveLastRecorder();
                PopulateTakesPage();
            });

            Button(takesPage, "Clear Scene", MenuArt.Bright, "clear", () =>
            {
                BoneLib.BoneMenu.Menu.DisplayDialog("CLEAR SCENE", "This removes every take in the scene. Saved files stay.", null, () =>
                {
                    if (!Ready()) {
                        return;
                    }

                    TimelineMainClass.timelineHolder.worldPlayer.Stop();
                    TimelineMainClass.timelineHolder.worldPlayer.RemoveAllRecorders();
                    PopulateTakesPage();
                }, () => { });
            });
        }

        private static void CreateRecorderPage(ObjectRecorder recorder) {

            string name = recorder.GetName();
            string attemptedName = name;
            int index = 1;

            while (takesPage.Elements.Any(x => x.ElementName == attemptedName)) {
                attemptedName = $"{name} ({index})";
                index++;
            }

            Page page = takesPage.CreatePage(attemptedName, MenuArt.Text);
            MenuArt.Style(page, "actor");
            Label(page, attemptedName);

            page.CreateBool("Hide", MenuArt.Text, recorder.hidden, (b) =>
            {
                recorder.hidden = b;
                recorder.OnHide(b);
            });

            page.CreateFunction("Delete This Actor", MenuArt.Bright, () =>
            {
                WorldPlayer.Instance.RemoveRecorder(recorder);
                BoneLib.BoneMenu.Menu.OpenPage(takesPage);
            });
        }

        private static void PopulateBindPage(Page page) {
            bindStatus = Label(page, RecordBind.Describe());

            page.CreateEnum("Button", MenuArt.Accent, GlobalSettings.recordButton, (e) =>
            {
                GlobalSettings.recordButton = (RecordButton) e;
                BindChanged();
            }).SetTooltip("Starts a take, stops it, and cancels the countdown. X and Y are on the left controller, A and B on the right. Those also do something in the game.");

            page.CreateEnum("How", MenuArt.Accent, GlobalSettings.recordPress, (e) =>
            {
                GlobalSettings.recordPress = (RecordPress) e;
                BindChanged();
            }).SetTooltip("Hold means half a second.");

            Toggle(page, "Menu Button Stops", GlobalSettings.stopRecordingBind, "Tapping the left menu button with an empty left hand also stops a take.", (b) => GlobalSettings.stopRecordingBind = b);
        }

        private static void BindChanged() {
            GlobalSettings.Save();
            bindStatus.ElementName = RecordBind.Describe();
        }

        private static void PopulateSettingsPage(Page page) {
            voicePage = SubPage(page, "Voice", "voice");
            musicPage = SubPage(page, "Music", "music");
            devicesPage = voicePage.CreatePage("Microphones", MenuArt.Text, 0, false);
            MenuArt.Style(devicesPage, "voice");

            Toggle(page, "Record Avatar", GlobalSettings.recordAvatar, "Off records only the props you touch.", (b) => GlobalSettings.recordAvatar = b);
            Toggle(page, "Transfer Props", GlobalSettings.transferActorProp, "Lets you take a prop out of the hands of an older actor.", (b) => GlobalSettings.transferActorProp = b);
            Toggle(page, "Hide Bodylogs", GlobalSettings.hidePlaybackBodylog, "Hides the body log on actors.", (b) => GlobalSettings.hidePlaybackBodylog = b);
            Toggle(page, "Hide Pouches", GlobalSettings.hidePlaybackPouches, "Hides the ammo pouch and holsters on actors.", (b) => GlobalSettings.hidePlaybackPouches = b);
            Toggle(page, "Cull Offscreen", GlobalSettings.cullOffscreenActors, "Skips actors no camera can see, which is faster. Press Stop and then Play after changing it.", (b) => GlobalSettings.cullOffscreenActors = b);

            page.CreateFloat("Eye Peek", MenuArt.Text, GlobalSettings.eyePeek, 0.05f, 0f, 10f, (f) =>
            {
                GlobalSettings.eyePeek = f;
                GlobalSettings.Save();
            }).SetTooltip("How many seconds the eyes of actors look ahead of their head.");
        }

        private static void PopulateVoicePage() {
            voicePage.RemoveAll();

            if (!TimelineAudioManager.MicrophoneAllowed()) {
                Label(voicePage, "Microphone not allowed").SetTooltip("BONELAB may not use the microphone, so takes have no voice. Allow it in the Quest settings under Privacy, then restart the game.");
            }

            Toggle(voicePage, "Record Voice", GlobalSettings.recordMicrophoneClip, "Records your microphone with each take.", (b) => GlobalSettings.recordMicrophoneClip = b);
            Toggle(voicePage, "Move Jaw", GlobalSettings.moveMouthToMicrophone, "Moves the mouth of your avatar when you talk.", (b) => GlobalSettings.moveMouthToMicrophone = b);
            voicePage.CreatePageLink(devicesPage);
        }

        private static void PopulateDevicesPage() {
            devicesPage.RemoveAll();

            List<string> allOptions = new List<string>();
            allOptions.Add("Default");

            // Without permission this list takes seconds and comes back empty.
            if (TimelineAudioManager.MicrophoneAllowed()) {
                allOptions.AddRange(Microphone.devices);
            }

            MakeStringListPage(devicesPage, allOptions, GlobalSettings.targetMic ?? "Default", (s) =>
            {
                GlobalSettings.targetMic = s == "Default" ? null : s;
                GlobalSettings.Save();
                PopulateDevicesPage();
            });
        }

        private static void PopulateMusicPage()
        {
            musicPage.RemoveAll();
            Label(musicPage, "Plays along with the scene");

            List<string> allOptions = new List<string>();
            allOptions.Add("None");
            allOptions.AddRange(TimelineAudioManager.GetAllAudioClipNames());

            MakeStringListPage(musicPage, allOptions, GlobalSettings.referenceTrackName ?? "None", (s) =>
            {
                GlobalSettings.referenceTrackName = s;
                GlobalSettings.Save();
                PopulateMusicPage();
            });
        }

        private static void MakeStringListPage(Page parent, List<string> strings, string currentSelection, Action<string> onSelected) {
            foreach (var entry in strings) {
                parent.CreateFunction(entry, entry == currentSelection ? MenuArt.Bright : MenuArt.Text, () =>
                {
                    onSelected.Invoke(entry);
                });
            }
        }

        private static void PopulateSavingPage() {
            savingPage.RemoveAll();

            savingPage.CreateString("Name", MenuArt.Accent, saveName, (s) =>
            {
                saveName = s;
            });

            Button(savingPage, "Save", MenuArt.Bright, "save", () => {
                if (!Ready()) {
                    return;
                }

                SaveManager.SaveToFile(saveName);
                Notify("Saved", saveName);
                PopulateSavingPage();
            });

            if (SaveManager.ALL_TIMELINE_SAVES_LIST.Count == 0) {
                Label(savingPage, "No saved scenes yet");
                return;
            }

            Label(savingPage, "Load a scene:");

            foreach (var file in SaveManager.ALL_TIMELINE_SAVES_LIST) {
                string name = Path.GetFileNameWithoutExtension(file);

                savingPage.CreateFunction(name, name == saveName ? MenuArt.Bright : MenuArt.Text, () => {
                    if (!Ready()) {
                        return;
                    }

                    if (Actors() == 0) {
                        LoadScene(name);
                        return;
                    }

                    BoneLib.BoneMenu.Menu.DisplayDialog("LOAD " + name.ToUpperInvariant(), "This replaces the takes in the scene. The ones you did not save are lost.", null, () => LoadScene(name), () => { });
                });
            }
        }

        private static void LoadScene(string name) {
            if (!Ready()) {
                return;
            }

            saveName = name;
            TimelineMainClass.timelineHolder.worldPlayer.Stop();
            TimelineMainClass.timelineHolder.worldPlayer.RemoveAllRecorders();
            SaveManager.LoadOverTime(name, (loaded) => {
                Notify(loaded ? "Loaded" : "Could not load", loaded ? name + ", " + ActorsText() : name);
                RefreshStatus();
            });
            PopulateSavingPage();
        }
    }
}
