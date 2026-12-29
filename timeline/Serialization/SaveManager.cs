using MelonLoader;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Timeline.Logging;
using Timeline.Serialization.Binary;
using Timeline.WorldRecording;

namespace Timeline.Serialization
{
    public static class SaveManager
    {

        public static string TIMELINE_SAVE_DIRECTORY = Path.Combine(MelonUtils.GameDirectory, "Timeline", "Saves");
        public static List<string> ALL_TIMELINE_SAVES_LIST = new List<string>();

        public const string TIMELINE_SAVE_EXTENSION = ".tl";

        // Update this whenever theres a breaking change to the binaries!
        public static int version = 0;

        public static void ValidateDirectories() {
            if (!Directory.Exists(TIMELINE_SAVE_DIRECTORY))
            {
                Directory.CreateDirectory(TIMELINE_SAVE_DIRECTORY);
            }

            PopulateTimelineSaves();
        }

        private static void PopulateTimelineSaves() {
            ALL_TIMELINE_SAVES_LIST.Clear();

            foreach (var file in Directory.GetFiles(TIMELINE_SAVE_DIRECTORY)) {
            
                string fileName = Path.GetFileName(file);
                string extension = Path.GetExtension(file);

                if (extension == TIMELINE_SAVE_EXTENSION) {
                    ALL_TIMELINE_SAVES_LIST.Add(fileName);
                }
            }
        }

        // QuestShade: told after a scene got saved or loaded, so its camera and effect keyframes go with it.
        public static Action<string> Saved, Loaded;
        private static void Tell(Action<string> who, string name)
        {
            try { who?.Invoke(name); } catch (Exception ex) { TimelineLogger.Error("Save callback: " + ex); }
        }

        public static void SaveToFile(string name)
        {
            string filePath = Path.Combine(TIMELINE_SAVE_DIRECTORY, name + TIMELINE_SAVE_EXTENSION);

            // Stopping comes first, a take that is still running only gets its voice then.
            WorldPlayer.Instance.Stop();
            WorldPlayer.Instance.TriggerSaveCallback();

            // Timeline data plus binary version number.
            BinaryStream totalStream = new BinaryStream(TimelineMainClass.timelineHolder.GetSize() + sizeof(int));
            totalStream.WriteInt32(version);
            TimelineMainClass.timelineHolder.WriteToStream(totalStream);

            int originalSize = totalStream.GetReservedData().Length;

            totalStream.Compress();

            int newSize = totalStream.GetReservedData().Length;

            TimelineLogger.Debug($"Compressed data from {originalSize} to {newSize}. Difference of {originalSize - newSize}");

            File.WriteAllBytes(filePath, totalStream.GetReservedData());

            PopulateTimelineSaves();
            Tell(Saved, name);
        }

        // Loading from the menu: unpacking happens on another thread, reading a little on every frame. All at once froze the
        // game for a third of a second with eight actors.
        private const double loadMillisecondsPerFrame = 2.5;

        private static TimelineHolder loadingInto;
        private static Task<BinaryStream> unpacking;
        private static System.Collections.IEnumerator reading;
        private static Action<bool> whenLoaded;
        private static string loadingName; // QuestShade: for Loaded
        private static readonly System.Diagnostics.Stopwatch loadTimer = new System.Diagnostics.Stopwatch();
        private static double slowestStep;

        public static bool Loading => loadingInto != null;

        public static void LoadOverTime(string name, Action<bool> finished) {
            string filePath = Path.Combine(TIMELINE_SAVE_DIRECTORY, name + TIMELINE_SAVE_EXTENSION);

            CancelLoading();

            if (!File.Exists(filePath)) {
                finished(false);
                return;
            }

            loadingInto = TimelineMainClass.timelineHolder;
            whenLoaded = finished;
            loadingName = name;
            slowestStep = 0;
            loadTimer.Restart();

            // Nothing in here may touch the game, it is not its thread.
            unpacking = Task.Run(() => {
                BinaryStream stream = new BinaryStream(File.ReadAllBytes(filePath));
                stream.Decompress();
                return stream;
            });
        }

        public static void CancelLoading() {
            loadingInto = null;
            unpacking = null;
            reading = null;
            whenLoaded = null;
        }

        public static void Update() {
            if (loadingInto == null) {
                return;
            }

            // Another level.
            if (TimelineMainClass.timelineHolder != loadingInto) {
                CancelLoading();
                return;
            }

            if (reading == null && !unpacking.IsCompleted) {
                return;
            }

            var step = System.Diagnostics.Stopwatch.StartNew();

            try {
                if (reading == null) {
                    BinaryStream stream = unpacking.GetAwaiter().GetResult();
                    int savedVersion = stream.ReadInt32();
                    stream.binaryVersion = savedVersion;
                    loadingInto.sessionVersion = savedVersion;
                    reading = loadingInto.ReadInSteps(stream);
                }

                bool more = true;
                while (more && step.Elapsed.TotalMilliseconds < loadMillisecondsPerFrame) {
                    more = reading.MoveNext();
                }
                slowestStep = Math.Max(slowestStep, step.Elapsed.TotalMilliseconds);

                if (more) {
                    return;
                }
            }
            catch (Exception ex) {
                TimelineLogger.Error("The scene could not be loaded: " + ex);
                TimelineHolder broken = loadingInto;
                Action<bool> failed = whenLoaded;
                CancelLoading();
                broken.worldPlayer.RemoveAllRecorders();
                failed(false);
                return;
            }

            TimelineLogger.Msg($"Scene loaded in {loadTimer.ElapsedMilliseconds} ms, the longest wait in one frame was {slowestStep:0.0} ms");
            Action<bool> done = whenLoaded;
            CancelLoading();
            Tell(Loaded, loadingName); // QuestShade
            done(true);
        }

        public static void LoadFromFile(string name)
        {
            CancelLoading();

            string filePath = Path.Combine(TIMELINE_SAVE_DIRECTORY, name + TIMELINE_SAVE_EXTENSION);
            if (File.Exists(filePath))
            {

                byte[] bytes = File.ReadAllBytes(filePath);

                TimelineLogger.Debug("Got bytes from file: " + bytes.Length);

                BinaryStream stream = new BinaryStream(bytes);
                
                stream.Decompress();

                int version = stream.ReadInt32();
                stream.binaryVersion = version;

                TimelineMainClass.timelineHolder.ReadFromStream(stream);

                
                TimelineMainClass.timelineHolder.sessionVersion = version;
                Tell(Loaded, name);
            }
        }
    }
}
