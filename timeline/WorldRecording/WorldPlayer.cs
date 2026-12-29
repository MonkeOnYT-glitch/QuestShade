using Timeline.WorldRecording.Events;
using Il2CppSLZ.Marrow.Audio;
using MelonLoader;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Timeline.Logging;
using Timeline.Patches.Rigmanager;
using Timeline.Serialization;
using Timeline.Serialization.Binary;
using Timeline.Serialization.Registry;
using Timeline.WorldRecording.Extensions;
using Timeline.WorldRecording.Recorders;
using UnityEngine;
using UnityEngine.Profiling;

namespace Timeline.WorldRecording
{
    public class WorldPlayer : SerializableMember
    {

        public float totalSceneLength;
        public static float playHead;
        public static bool playing = false;
        public static bool recording = false;
        public static float latestRecordTimeSinceStartup = 0f;

        public static bool paused = false;

        // 0.1 is pretty good, timestep is necessary as recording every frame is unnecessary and wasteful! (300 fps recording 55 bones every frame gets large fast) Regarding storage and memory usage
        public const float rateOfRecord = 0.05f;
        private float recordTime = rateOfRecord;

        public static WorldPlayer Instance;

        private List<Action> endOfUpdateCycleQueue = new List<Action>();

        AudioSource referenceTrackSource;

        private static ushort lastRecorderID = 1;

        public WorldPlayer() {
            // Singleton
            Instance = this;
        }


        public List<ObjectRecorder> playbackRecorders = new List<ObjectRecorder>();
        private List<ObjectRecorder> currentlyRecording = new List<ObjectRecorder>();


        private List<ObjectRecorder> lastRecorderSessions = new List<ObjectRecorder>();
        private List<ObjectRecorder> sessionBeforeThis = new List<ObjectRecorder>();
        private int queuedToRecord = 0;

        public static RigmanagerRecorder currentRigmanagerRecorder = null;

        private Dictionary<ushort, ObjectRecorder> objectRecorderIDMap = new Dictionary<ushort, ObjectRecorder>();

        float lastTimeScale = 0f;

        // During the countdown of a take: the scene stands still at this moment while the actors get loaded one after the other.
        // All of them in one frame froze the game for about a second with eight actors.
        public const float preparedMoment = 0.1f;
        private const double propMillisecondsPerFrame = 4;
        private bool preparing = false;
        private bool waitingForNextFrame = false;
        private float nextActorAt = 0f;
        private float actorGap = 0f;
        private readonly Stopwatch prepareTimer = new Stopwatch();

        // Play in the menu gets the scene ready the same way, and then starts by itself.
        private const float playPrepareSeconds = 0.32f;
        private bool playWhenPrepared = false;
        private AudioClip preparedTrack;
        private RigmanagerRecorder waitingForExtras;
        private float prepareStart = 0f;
        private float slowestPrepareFrame = 0f;

        // How long moving everything takes, logged every ten seconds of playback.
        private readonly Stopwatch playbackTimer = new Stopwatch();
        private readonly Stopwatch recordTimer = new Stopwatch();
        private int playbackFrames = 0;
        private float playbackReportIn = 10f;

        public override byte SerializeableID => (byte) TimelineSerializedTypes.WORLD_PLAYER;

        public void Play(float playHeadOverride = 0, bool runPlayCallback = true, AudioClip referenceTrack = null) {

            if (paused)
            {
                paused = false;
            }
            else {
                playHead = playHeadOverride;
                GunRecorder.LearnFlashes(playbackRecorders);
            }
            
            playing = true;
            if (runPlayCallback) {
                foreach (var objRecorder in playbackRecorders)
                {
                    objRecorder.OnPlayStarted(playHead);
                }
            }

            // QuestShade: playing can start in the middle, also after the music is over.
            if (referenceTrack && playHead < referenceTrack.length)
            {
                AttemptCreateReferenceSource();
                referenceTrackSource.clip = referenceTrack;
                referenceTrackSource.time = playHead;
                referenceTrackSource.Play();
            }
        }

        // Starts from the beginning once every actor is there, instead of making all of them in the first frame.
        public void PlayWhenReady(AudioClip referenceTrack = null) {
            playHead = preparedMoment;
            paused = false;
            playing = true;

            BeginPreparing(playPrepareSeconds);
            playWhenPrepared = true;
            preparedTrack = referenceTrack;
        }

        public void Pause() {
            // Not started yet: it gets ready and then waits.
            if (preparing && playWhenPrepared) {
                playWhenPrepared = false;
                return;
            }

            playing = false;
            paused = true;

            foreach (var objRecorder in playbackRecorders)
            {
                objRecorder.OnPaused(playHead);
            }

            if (referenceTrackSource) {
                referenceTrackSource.Pause();
            }
        }

        public void BeginPreparing(float seconds) {
            GunRecorder.LearnFlashes(playbackRecorders);

            int actors = 0;
            foreach (var recorder in playbackRecorders) {
                if (recorder is RigmanagerRecorder) {
                    actors++;
                }
            }

            preparing = true;
            playWhenPrepared = false;
            waitingForExtras = null;
            waitingForNextFrame = false;
            prepareStart = Time.realtimeSinceStartup;
            slowestPrepareFrame = 0f;
            nextActorAt = 0f;
            actorGap = Math.Min(0.15f, seconds / Math.Max(1, actors));
        }

        // Loads what is still missing. Does nothing when the countdown was long enough.
        public void FinishPreparing() {
            if (!preparing) {
                return;
            }

            preparing = false;
            FinishExtras();

            if (waitingForNextFrame) {
                waitingForNextFrame = false;
                UpdateScene(preparedMoment);
            }

            Pause();

            if (playWhenPrepared) {
                playWhenPrepared = false;
                TimelineLogger.Msg($"Scene ready in {(Time.realtimeSinceStartup - prepareStart) * 1000f:0} ms, the slowest frame was {slowestPrepareFrame * 1000f:0} ms");
                Play(preparedMoment, true, preparedTrack);
                preparedTrack = null;
            }
        }

        private void FinishExtras() {
            RigmanagerRecorder rig = waitingForExtras;
            waitingForExtras = null;

            // It can have been removed in the meantime.
            if (rig == null || !rig.initialized || !playbackRecorders.Contains(rig)) {
                return;
            }

            try {
                rig.InitializeExtras();
            }
            catch (Exception ex) {
                TimelineLogger.Debug("Extras: " + ex.Message);
            }

            nextActorAt = Time.realtimeSinceStartup + actorGap;
        }

        private void Prepare() {
            playHead = preparedMoment;
            waitingForNextFrame = false;
            prepareTimer.Reset();

            // The first one still has the button press in it.
            if (Time.realtimeSinceStartup - prepareStart > Time.unscaledDeltaTime) {
                slowestPrepareFrame = Math.Max(slowestPrepareFrame, Time.unscaledDeltaTime);
            }

            FinishExtras();
            UpdateScene(preparedMoment);

            if (waitingForNextFrame || waitingForExtras != null) {
                return;
            }

            foreach (var recorder in playbackRecorders) {
                if (recorder is RigmanagerRecorder rig && rig.initialized && rig.PrepareVoice()) {
                    return;
                }
            }

            FinishPreparing();
        }

        // Everything has to be loaded in the order it is listed, props look for the actors before them.
        private bool HasToWait(ObjectRecorder recorder) {
            if (waitingForNextFrame) {
                return true;
            }

            if (recorder is RigmanagerRecorder) {
                waitingForNextFrame = waitingForExtras != null || Time.realtimeSinceStartup < nextActorAt;
            }
            else {
                waitingForNextFrame = prepareTimer.Elapsed.TotalMilliseconds > propMillisecondsPerFrame;
            }

            return waitingForNextFrame;
        }

        public void StartRecording(bool playback = true, AudioClip referenceTrack = null) {
            if (playback) {
                Play(0, true, referenceTrack);
            }

            recording = true;
            latestRecordTimeSinceStartup = Time.realtimeSinceStartup;

            foreach (var recorder in currentlyRecording) {
                recorder.recording = true;
            }
        }

        private void AttemptCreateReferenceSource() {
            if (!referenceTrackSource) {
                GameObject playbackSource = new GameObject("TIMELINE_REFERENCE");
                AudioSource source = playbackSource.AddComponent<AudioSource>();
                source.spatialBlend = 0f;
                source.outputAudioMixerGroup = Audio3dManager.npcVocals;

                referenceTrackSource = source;
            }
        }

        public void Stop(bool totalWipe = true, bool clearEvents = true)
        {
            // The actors stay for the next run, so the last one needs the rest of its things.
            if (!totalWipe) {
                FinishExtras();
            }

            playing = false;
            paused = false;
            preparing = false;
            playWhenPrepared = false;
            waitingForExtras = null;
            preparedTrack = null;

            FinishRecording();

            ClearScene(totalWipe, clearEvents);


            TimelineLogger.Debug("Stopped timeline playback. Scene length: " + totalSceneLength + " and playhead: " + playHead);

            playHead = 0;

            
            if (referenceTrackSource)
            {
                if (totalWipe)
                {
                    GameObject.DestroyImmediate(referenceTrackSource.gameObject);
                }
                else {
                    referenceTrackSource.Pause();
                }
            }
        }

        // Stops a take that is still counting down. What the player picked up for it stays in their hands.
        public void CancelRecording() {
            HandleUpdateActionQueue();

            bool forgotAny = false;

            foreach (var recorder in currentlyRecording.ToList()) {
                // Props taken over from an older take are not new, those go back to it in Stop.
                if (!lastRecorderSessions.Contains(recorder)) {
                    continue;
                }

                if (recorder is MarrowEntityRecorder entity) {
                    entity.Abandon();
                }

                recorder.recording = false;
                currentlyRecording.Remove(recorder);
                objectRecorderIDMap.Remove(recorder.recorderID);
                forgotAny = true;
            }

            if (forgotAny) {
                lastRecorderSessions = sessionBeforeThis;
                sessionBeforeThis = new List<ObjectRecorder>();
            }

            Stop();
        }

        public void AddRecorderToRecord(ObjectRecorder recorder) {

            // Doesn't have an ID
            if (recorder.recorderID == 0) {
                recorder.recorderID = lastRecorderID++;
                objectRecorderIDMap.Add(recorder.recorderID, recorder);
            }

            // The first one of a new take. The ones before it can still be waiting in the queue.
            if (currentlyRecording.Count == 0 && queuedToRecord == 0) {
                sessionBeforeThis = lastRecorderSessions.ToList();
                lastRecorderSessions.Clear();
            }

            queuedToRecord++;
            QueueEndOfLoopAction(() => {
                queuedToRecord--;
                currentlyRecording.Add(recorder);
            });
            
            lastRecorderSessions.Add(recorder);

            // Its related to this fella here
            if (currentRigmanagerRecorder != null) {

                // We are not associated with ourselves, we are ourselves
                if (currentRigmanagerRecorder.recorderID != recorder.recorderID) {
                    currentRigmanagerRecorder.associatedRecorders.Add(recorder.recorderID);
                }
            }
        }

        public void RemoveLastRecorder() {

            foreach (var lastRec in lastRecorderSessions) {
                if (lastRec.initialized)
                {
                    lastRec.OnPlaybackCompleted();
                }

                // Forget it in the object map
                objectRecorderIDMap.Remove(lastRec.recorderID);
            }

            playbackRecorders.RemoveAll((x) => lastRecorderSessions.Contains(x));

            lastRecorderSessions.Clear();

            UpdateTotalTakeLength();
        }

        public void RemoveRecorder(ObjectRecorder recorder) {
            if (recorder.initialized) {
                recorder.OnPlaybackCompleted();
            }

            playbackRecorders.Remove(recorder);

            objectRecorderIDMap.Remove(recorder.recorderID);

            foreach (var associatedId in recorder.associatedRecorders) {
                ObjectRecorder recorderAssociated = GetObjectRecorder(associatedId);

                if (recorderAssociated != null) {
                    if (recorderAssociated.initialized)
                    {
                        recorderAssociated.OnPlaybackCompleted();
                    }

                    playbackRecorders.Remove(recorderAssociated);
                    objectRecorderIDMap.Remove(recorderAssociated.recorderID);
                }
            }

            UpdateTotalTakeLength();
        }

        public void RemoveAllRecorders()
        {
            foreach (var recorder in playbackRecorders) {
                if (recorder.initialized) {
                    recorder.OnPlaybackCompleted();
                }
            }

            playbackRecorders.Clear();
            objectRecorderIDMap.Clear();
            MarrowEntityRecorder.ClearAllEvents();

            lastRecorderID = 1;

            UpdateTotalTakeLength();
        }

        public ObjectRecorder GetObjectRecorder(ushort ID) {
            if (objectRecorderIDMap.ContainsKey(ID)) {
                return objectRecorderIDMap[ID];
            }

            return null;
        }

        public void Update()
        {
            HandleUpdateActionQueue();

            if (preparing) {
                Prepare();
                return;
            }

            if (playing)
            {
                float deltaTime = TimelineMainClass.lastDeltaTime;

                playHead += deltaTime;

                playbackTimer.Start();
                UpdateScene(playHead);
                playbackTimer.Stop();
                playbackFrames++;

                playbackReportIn -= deltaTime;
                if (playbackReportIn <= 0f) {
                    LogPlaybackTime();
                }

                if (!recording)
                {
                    if (playHead >= totalSceneLength)
                    {
                        Stop();
                    }
                }

                if (referenceTrackSource && referenceTrackSource.clip && playHead < referenceTrackSource.clip.length) {
                    float currentTimeScale = Time.timeScale;

                    float timeScaleDiff = Math.Abs(lastTimeScale - currentTimeScale);
                    float timeDiff = Math.Abs(referenceTrackSource.time - WorldPlayer.playHead);

                    // Change audio source pitch AND reset its time to match with the playhead due to minor desync when switching timescales
                    if (timeScaleDiff > 0.1f || timeDiff > 0.1f)
                    {
                        referenceTrackSource.pitch = currentTimeScale;
                        referenceTrackSource.time = playHead;
                    }

                    lastTimeScale = currentTimeScale;
                }
            }
        }

        private void LogPlaybackTime() {
            int actors = 0;
            foreach (var recorder in playbackRecorders) {
                // Actors whose take already ended cost nothing.
                if (recorder is RigmanagerRecorder && recorder.initialized && recorder.takeLength >= playHead) {
                    actors++;
                }
            }

            TimelineLogger.Msg($"Playback: {playbackTimer.Elapsed.TotalMilliseconds / playbackFrames:0.00} ms per frame, {actors} actors moving right now{(recordTimer.ElapsedTicks > 0 ? $", recording {recordTimer.Elapsed.TotalMilliseconds / playbackFrames:0.00} ms per frame" : "")}");
            if (samples > 0) {
                double each = 1000.0 / System.Diagnostics.Stopwatch.Frequency / samples;
                TimelineLogger.Msg($"  actors {actorTicks * each:0.00} ms, things {propTicks * each:0.00} ms ({awakeProps / (float) samples:0} moving, {sleepingProps / (float) samples:0} asleep)");
            }
            samples = 0;
            actorTicks = propTicks = 0;
            awakeProps = sleepingProps = 0;

            recordTimer.Reset();

            playbackTimer.Reset();
            playbackFrames = 0;
            playbackReportIn = 10f;
        }

        // We do not do this one on the WorldPlayer update loop! Its actually ran from the PlayerArtPatch. This is regarding player
        // Bone positions being corrected, but as a result, the desynced update rate of every other recorder caused floating issues. (IE, a held object would drift slightly away from the hand of the recorded avatar when in motion)
        // Since every recorder is now being updated at the same time the rigmanager's art is just before changing the bones around, there shouldn't be any drift
        // issues on recorded objects.
        public void RecordLoop() {
            if (!recording) {
                return;
            }

            // Someones tryna break it.
            if (paused || preparing) {
                return;
            }
            recordTime -= TimelineMainClass.lastDeltaTime;
            if (recordTime <= 0)
            {
                recordTime = rateOfRecord;
                recordTimer.Start();
                UpdateCurrentlyRecording(playHead);
                recordTimer.Stop();
            }

            if (playHead > totalSceneLength)
            {
                totalSceneLength = playHead;
            }
        }

        public void OverrideRecording(ObjectRecorder objectRecorder) {

            if (!typeof(OverridableRecording).IsAssignableFrom(objectRecorder.GetType())) {
                TimelineLogger.Error("Tried to override recording data from a non-overridable recording!");
                return;
            }

            OverridableRecording overridableRecording = (OverridableRecording) objectRecorder;

            if (objectRecorder.recording) {
                return;
            }

            objectRecorder.recording = true;

            objectRecorder.ClearAllEventsAfterTime(playHead);
            overridableRecording.OnOverrideStart(playHead);


            QueueEndOfLoopAction(() =>
            {
                playbackRecorders.Remove(objectRecorder);

                // We do not call AddRecorderToRecord on this because that modifies the OG recorder holder that "owns" this recorder.
                // This is more of a behavior choice, not a bug fix. We don't want people to remove recorders that interacted with things
                // That were originally from other recordings and end up deleting things (Even though they were interacted with).
                currentlyRecording.Add(objectRecorder);
            });
        }

        public void UpdateCurrentlyRecording(float sceneTime) {
            foreach (ObjectRecorder recorder in currentlyRecording)
            {
                recorder.Capture(sceneTime);
            }
        }

        private static readonly Func<RecordingEvent, bool> takenByLivingActor = MarrowEntityRecorder.IsTakenByLivingActor;

        // Where the time goes, looked at in detail on every 16th frame.
        private int sampleIn = 0;
        private int samples = 0;
        private long actorTicks = 0;
        private long propTicks = 0;
        private int awakeProps = 0;
        private int sleepingProps = 0;

        public void UpdateScene(float sceneTime) {
            bool sample = playing && --sampleIn <= 0;
            long since = 0;
            if (sample) {
                sampleIn = 16;
                samples++;
                since = System.Diagnostics.Stopwatch.GetTimestamp();
            }

            foreach (ObjectRecorder recorder in playbackRecorders)
            {
                // They have no more data, they do not need to update.
                if (recorder.takeLength < sceneTime)
                {
                    continue;
                }

                if (recorder.initialized && recorder.Asleep(sceneTime))
                {
                    if (sample) {
                        sleepingProps++;
                    }
                    continue;
                }

                if (!recorder.initialized)
                {
                    if (recorder.initTime < sceneTime)
                    {
                        if (recorder.ownerStopped) {
                            // Smoke and flashes are over by the time the actor could be back. Things can still appear then.
                            if (recorder is SimpleSpawnRecorder) {
                                recorder.initialized = true;
                            }
                            continue;
                        }

                        if (preparing && HasToWait(recorder)) {
                            continue;
                        }

                        // Only loading counts, moving what is already there does not.
                        prepareTimer.Start();

                        RigmanagerRecorder starting = preparing ? recorder as RigmanagerRecorder : null;

                        try {
                            if (starting != null) {
                                starting.extrasLater = true;
                                waitingForExtras = starting;
                            }
                            recorder.OnInitializedPlayback();
                            if (recorder.hidden) {
                                recorder.OnHide(true);
                            }
                        }
                        catch (Exception ex) {
                            // We don't want to brick the scene
                        }
                        if (starting != null) {
                            starting.extrasLater = false;
                        }
                        prepareTimer.Stop();
                        recorder.initialized = true;
                    }
                }

                if (recorder.initialized) {

                    bool isSimpleSpawn = false;

                    if (recorder is SimpleSpawnRecorder) {
                        isSimpleSpawn = true;
                    }

                    // This means a replay was triggered, and the object that was supposed to only exist after a certain point (A Magazine or something) exists before its creation. Odd phrase!
                    if (recorder.initTime > sceneTime)
                    {
                        recorder.OnPlaybackCompleted();
                        recorder.initialized = false;

                        if (isSimpleSpawn) {
                            // 0.3 is a fine margin
                            if (recorder.initTime - sceneTime < 0.3f && !recorder.ownerStopped)
                            {
                                // It was scrubbed and we just went past it
                                recorder.OnInitializedPlayback();
                            }
                        }
                    }

                    if (isSimpleSpawn)
                    {
                        continue;
                    }

                    MarrowEntityRecorder prop = recorder as MarrowEntityRecorder;
                    if (prop != null && prop.ownerStopped) {
                        prop.CheckReuse(sceneTime);
                    }

                    if (recorder is RigmanagerRecorder rig && rig.stopped) {
                        recorder.SkipEvents(sceneTime);
                    }
                    else if (recorder is MarrowEntityRecorder entity && entity.IsStopped()) {
                        if (!recorder.SkipEvents(sceneTime, takenByLivingActor)) {
                            continue;
                        }
                        entity.TakeBack();
                        recorder.CheckAndRunEvents(sceneTime);
                    }
                    else {
                        recorder.CheckAndRunEvents(sceneTime);
                    }

                    // An event just now left it behind, so what follows was recorded relative to a hand that is not there.
                    if (prop != null && prop.leftBehind) {
                        continue;
                    }

                    recorder.Playback(sceneTime);

                    if (prop != null && !(prop is GunRecorder)) {
                        prop.TrySleep(sceneTime);
                    }

                    if (sample) {
                        long now = System.Diagnostics.Stopwatch.GetTimestamp();
                        if (recorder is RigmanagerRecorder) {
                            actorTicks += now - since;
                        }
                        else {
                            propTicks += now - since;
                            awakeProps++;
                        }
                        since = now;
                    }
                }
            }
        }

        public void QueueEndOfLoopAction(Action action) {
            endOfUpdateCycleQueue.Add(action);
        }

        public void HandleUpdateActionQueue() {
            if (endOfUpdateCycleQueue.Count > 0) {
                foreach (var action in endOfUpdateCycleQueue)
                {
                    action.Invoke();
                }

                endOfUpdateCycleQueue.Clear();
            }
        }

        public void ClearScene(bool totalWipe, bool clearEvents) {
            foreach (ObjectRecorder recorder in playbackRecorders)
            {
                if (recorder.initialized)
                {
                    if (totalWipe) {
                        recorder.OnPlaybackCompleted();
                        recorder.initialized = false;
                    }

                    if (clearEvents) {
                        recorder.MarkAllEventsAsNotRun();
                    }
                }
            }
        }

        public void FinishRecording() {
            foreach (ObjectRecorder recorder in currentlyRecording)
            {
                recorder.OnRecordingCompleted();
                recorder.recording = false;
                recorder.takeLength = playHead;
                TimelineLogger.Debug("Set take length of recorder to: " + recorder.takeLength);
            }
            playbackRecorders.AddRange(currentlyRecording);
            currentlyRecording.Clear();

            PlayerArtPatch.ForgetJaw();

            recording = false;
        }

        public void UpdateTotalTakeLength() {
            float totalSceneLengthFound = 0f;

            foreach (ObjectRecorder recorder in playbackRecorders)
            {
                // Only these ones should affect the total take time.
                if (recorder is MarrowEntityRecorder || recorder is RigmanagerRecorder) {
                    if (recorder.takeLength > totalSceneLengthFound)
                    {
                        totalSceneLengthFound = recorder.takeLength;
                    }
                }
            }

            totalSceneLength = totalSceneLengthFound;

            ClearRecordersOutOfBounds();
        }

        private void ClearRecordersOutOfBounds() {
            // Out of bounds of play length
            playbackRecorders.RemoveAll(x => x.initTime > totalSceneLength);
        }

        public void TriggerSaveCallback() {
            foreach (var objRecorder in playbackRecorders) {
                objRecorder.OnSave();
            }
        }

        public override int GetSize()
        {
            int accumulation = 0;

            accumulation += sizeof(int);

            foreach (var playbackRecorder in playbackRecorders) {
                accumulation += sizeof(byte);
                accumulation += playbackRecorder.GetSize();
            }

            return accumulation;
        }

        public override void WriteToStream(BinaryStream stream)
        {
            stream.WriteInt32(playbackRecorders.Count);

            foreach (var playbackRecorder in playbackRecorders) {
                stream.WriteByte(playbackRecorder.SerializeableID);
                stream.WriteSerializableMember(playbackRecorder);
            }
        }

        public override void ReadFromStream(BinaryStream stream)
        {
            var steps = ReadInSteps(stream);
            while (steps.MoveNext()) {
            }
        }

        public System.Collections.IEnumerator ReadInSteps(BinaryStream stream)
        {
            MarrowEntityRecorder.ClearAllEvents();
            lastRecorderID = 1;
            playbackRecorders.Clear();
            objectRecorderIDMap.Clear();

            int playbackRecordersCount = stream.ReadInt32();

            for (int i = 0; i < playbackRecordersCount; i++) {
                byte ID = stream.ReadByte();

                SerializableRegistry.AttemptGetRecorderFromType(ID, out var playbackType);

                ObjectRecorder objectRecorder = (ObjectRecorder) Activator.CreateInstance(playbackType);
                var steps = objectRecorder.ReadInSteps(stream);
                while (steps.MoveNext()) {
                    yield return null;
                }

                if (lastRecorderID <= objectRecorder.recorderID) {
                    lastRecorderID = (ushort) (objectRecorder.recorderID + 1);
                }

                objectRecorderIDMap.Add(objectRecorder.recorderID, objectRecorder);

                playbackRecorders.Add(objectRecorder);
                yield return null;
            }

            UpdateTotalTakeLength();
        }
    }
}
