using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine.Networking;
using UnityEngine;
using System.Collections;
using MelonLoader;
using Timeline.Logging;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Timeline.Settings;
using Timeline.WorldRecording;

namespace Timeline.Audio
{
    public class TimelineAudioManager
    {
        private static string AUDIO_DIRECTORY = Path.Combine(MelonUtils.GameDirectory, "Timeline", "Audio");
        private static string VOICE_DIRECTORY = Path.Combine(AUDIO_DIRECTORY, "VO");

        // Constant calculated once is faster than dividing every sample
        const float _pcm16ToFloatConst = (1.0f / 32768.0f);
        const int _wavHeaderSize = 44;

        // Samples to peek to determine loudness
        const int _sampleWindow = 128;

        public static float loudnessMultiplier = 5f;

        public static bool recording = false;
        private static AudioClip _recordingClip;

        // The microphone records into this many seconds over and over, and gets emptied into _captured while recording.
        // One big clip for the longest possible take cost about 176 MB, and probably the 4 second freeze when a take starts.
        const int _micLoopSeconds = 20;
        const int _micFrequency = 44100;

        private static float[] _captured = new float[0];
        private static int _capturedCount = 0;
        private static int _micReadPosition = 0;

        private static Dictionary<string, AudioClip> _cachedAudioClipMemMap = new Dictionary<string, AudioClip>();
        private static List<Tuple<float, float>> pauses = new List<Tuple<float, float>>();

        static int lastMicPos = 0;
        static int sampleOffset = 0;

        public static void ValidateDirectories() {
            if (!Directory.Exists(AUDIO_DIRECTORY)) {
                Directory.CreateDirectory(AUDIO_DIRECTORY);
            }

            if (!Directory.Exists(VOICE_DIRECTORY))
            {
                Directory.CreateDirectory(VOICE_DIRECTORY);
            }
        }

        // Asking Unity for microphones takes over 4 seconds on Quest when the game is not allowed to use one, so ask Android first.
        // Without permission nothing here may touch Microphone.
        public static bool MicrophoneAllowed() {
            if (_microphoneFailed) {
                return false;
            }

            if (!BoneLib.HelperMethods.IsAndroid()) {
                return true;
            }

            try {
                return UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.Microphone);
            }
            catch (Exception ex) {
                TimelineLogger.Error("Could not ask about the microphone, recording without voice: " + ex.Message);
                _microphoneFailed = true;
                return false;
            }
        }

        // Did not start once, so it is not tried again until the game restarts.
        private static bool _microphoneFailed = false;

        // Opens the microphone when the countdown starts, so nothing has to wait for it when the take does.
        public static void OpenMicrophone() {
            if (_recordingClip || !MicrophoneAllowed()) {
                return;
            }

            var timer = System.Diagnostics.Stopwatch.StartNew();

            try {
                _recordingClip = Microphone.Start(GlobalSettings.targetMic, true, _micLoopSeconds, _micFrequency);
            }
            catch (Exception ex) {
                TimelineLogger.Error("Microphone: " + ex.Message);
            }

            TimelineLogger.Msg($"Microphone opened in {timer.ElapsedMilliseconds} ms");

            if (!_recordingClip) {
                TimelineLogger.Error("The microphone did not start, recording without voice until the game restarts.");
                _microphoneFailed = true;
            }
        }

        // For a countdown that never became a take.
        public static void CloseMicrophone() {
            if (recording || !_recordingClip) {
                return;
            }

            Microphone.End(GlobalSettings.targetMic);
            GameObject.Destroy(_recordingClip);
            _recordingClip = null;
        }

        public static void StartMicrophoneRecording() {
            if (recording) {
                return;
            }

            OpenMicrophone();

            if (!_recordingClip) {
                return;
            }

            recording = true;
            sampleOffset = 0;
            pauses.Clear();

            _captured = new float[_micFrequency * 30];
            _capturedCount = 0;
            // Leaves out what it heard during the countdown.
            _micReadPosition = Microphone.GetPosition(GlobalSettings.targetMic);
        }

        // Samples the microphone recorded since the last read.
        private static int GetUnreadSamples() {
            int length = _recordingClip.samples;
            return (Microphone.GetPosition(GlobalSettings.targetMic) - _micReadPosition + length) % length;
        }

        private static void ReadMicrophone(int count) {
            if (count <= 0) {
                return;
            }

            // Continues at the start of the clip when it reaches the end.
            Il2CppStructArray<float> chunk = new Il2CppStructArray<float>((long)count);
            _recordingClip.GetData(chunk, _micReadPosition);

            if (_capturedCount + count > _captured.Length) {
                Array.Resize(ref _captured, Math.Max(_captured.Length * 2, _capturedCount + count));
            }

            for (int i = 0; i < count; i++) {
                _captured[_capturedCount + i] = chunk[i];
            }

            _capturedCount += count;
            _micReadPosition = (_micReadPosition + count) % _recordingClip.samples;
        }

        public static void EndMicrophoneRecording(Action<AudioClip> onClipReceived) {
            if (!recording) {
                return;
            }

            var timer = System.Diagnostics.Stopwatch.StartNew();

            // Has to be read before the microphone stops, its position is gone after that.
            ReadMicrophone(GetUnreadSamples());

            recording = false;
            Microphone.End(GlobalSettings.targetMic);

            // Remove game stutters
            float[] samples = RemovePauses(_captured, _capturedCount, pauses);
            _captured = new float[0];

            if (samples.Length > 0) {
                AudioClip voiceClip = AudioClip.Create("RETURNED_NO_PAUSES", samples.Length, 1, _micFrequency, false);
                voiceClip.SetData(samples, 0);
                onClipReceived.Invoke(voiceClip);
            }

            TimelineLogger.Msg($"Voice clip of {samples.Length / (float) _micFrequency:0.0} s made in {timer.ElapsedMilliseconds} ms");

            // Unity never frees it by itself.
            GameObject.Destroy(_recordingClip);
            _recordingClip = null;

        }

        public static void UpdateMicrophone() {
            if (!recording) {
                return;
            }

            // What is this for? Well I am certainly glad you asked!
            // Unity does not *drop* microphone data on frame loss, it queues it, meaning when the game gets delayed (IE. A prolonged stutter), the microphone data
            // Instantly becomes out of sync with our world time

            // We must manually do the correction by sampling when the microphone should drop and for how long
            int unread = GetUnreadSamples();
            int currentMicPos = _capturedCount + unread - sampleOffset;

            // A tenth of a second at a time is plenty.
            if (unread >= _micFrequency / 10) {
                ReadMicrophone(unread);
            }

            // Sample space to realtime conversion
            float realTime = ((float)currentMicPos / (float)44100f);

            // Difference from realTime to playhead, (Ideally this should be roughly zero)
            float playHeadOffset = realTime - (WorldPlayer.playHead);

            // Its not roughly zero (BAD!!)
            if (playHeadOffset > 0.1f) {

                // The realtime new starting point for the recording cut
                float newStart = realTime - playHeadOffset;

                // Converts to sample space
                int toSampleSpace = Mathf.RoundToInt(newStart * 44100);

                // Difference in samples we just cut
                int sampleDiff = currentMicPos - toSampleSpace;

                // Offset all future sample readings by how many we cut just now
                sampleOffset += sampleDiff;

                // Where the pause starts in the full recording, so with everything cut before it added back.
                pauses.Add(new Tuple<float, float>(toSampleSpace + sampleOffset - sampleDiff, playHeadOffset));
            }
        }

        public static List<string> GetAllAudioClipNames(bool fromVoiceFolder = false) {

            string rootPath = AUDIO_DIRECTORY;

            if (fromVoiceFolder)
            {
                rootPath = VOICE_DIRECTORY;
            }

            List<string> strings = new List<string>();

            foreach (var files in Directory.GetFiles(rootPath)) {
                strings.Add(Path.GetFileName(files));
            }

            return strings;
        }

        public static float GetMicrophoneLoudness() {
            if (recording) {
                float loudNess = GetLoudnessFromAudioClip(Microphone.GetPosition(GlobalSettings.targetMic), _recordingClip);
                return loudNess;
            }

            return 0f;
        }

        private static float GetLoudnessFromAudioClip(int samplePosition, AudioClip clip)
        {
            int startSample = samplePosition - _sampleWindow;
            if (startSample < 0)
            {
                startSample = 0;
            }

            Il2CppStructArray<float> waveData = new Il2CppStructArray<float>((long)_sampleWindow);
            clip.GetData(waveData, startSample);

            float totalLoudness = 0;

            for (int i = 0; i < _sampleWindow; i++)
            {
                totalLoudness += Mathf.Abs(waveData[i] * loudnessMultiplier);
            }

            return totalLoudness / _sampleWindow;
        }

        public static void ClearAudioCache() {
            foreach (var clip in _cachedAudioClipMemMap.Values) {
                GameObject.Destroy(clip);
            }

            _cachedAudioClipMemMap.Clear();
        }

        public static AudioClip AttemptLoad(string file, bool fromVoiceFolder = false) {
            
            if (!file.EndsWith(".wav"))
            {
                file += ".wav";
            }

            // We already got it we don't need to do the conversion.
            if (_cachedAudioClipMemMap.ContainsKey(file))
            {
                AudioClip targetClip = _cachedAudioClipMemMap[file];
                return targetClip;
            }

            string rootPath = AUDIO_DIRECTORY;

            if (fromVoiceFolder) {
                rootPath = VOICE_DIRECTORY;
            }

            string attemptedPath = Path.Combine(rootPath, file);
            
            if (File.Exists(attemptedPath)) {
                byte[] byteArr = File.ReadAllBytes(attemptedPath);
                AudioClip loadedClip = CreateAudioClipFromWavData(byteArr);
                _cachedAudioClipMemMap.Add(file, loadedClip);

                return loadedClip;
            }

            return null;
        }

        public static void AttemptSaveClipToFile(string fileName, AudioClip targetClip, bool toVoiceFolder = false) {
            if (!fileName.EndsWith(".wav")) {
                fileName += ".wav";
            }

            string rootPath = AUDIO_DIRECTORY;

            if (toVoiceFolder)
            {
                rootPath = VOICE_DIRECTORY;
            }

            string attemptedPath = Path.Combine(rootPath, fileName);

            byte[] wavBytes = AudioClipToWavBytes(targetClip);

            File.WriteAllBytes(attemptedPath, wavBytes);
        }

        static AudioClip CreateAudioClipFromWavData(byte[] wavData)
        {
            if (wavData == null || wavData.Length < _wavHeaderSize)
            {
                // This is not a proper wav file.
                return null;
            }

            // Header stuff for the WAV file.
            int channels = BitConverter.ToInt16(wavData, 22);
            int sampleRate = BitConverter.ToInt32(wavData, 24);
            int bitDepth = BitConverter.ToInt16(wavData, 34);

            if (bitDepth != 16)
            {
                // Handle this later. Usually a WAV file is PCM 16-bit but dunno
                TimelineLogger.Error("Tried to read WAV file that was not 16-bit!");
                return null;
            }

            int dataLength = wavData.Length - _wavHeaderSize;
            int sampleCount = dataLength / 2;
            int sampleCountPerChannel = sampleCount / channels;

            float[] audioData = new float[sampleCount];
            for (int i = 0; i < sampleCount; i++)
            {
                short sample = BitConverter.ToInt16(wavData, _wavHeaderSize + i * 2);

                // Convert the data to -1 to 1 range.
                audioData[i] = sample * _pcm16ToFloatConst;
            }

            AudioClip audioClip = AudioClip.Create("RETURNED_CLIP", sampleCountPerChannel, channels, sampleRate, false);
            audioClip.SetData(audioData, 0);

            audioClip.hideFlags = HideFlags.DontUnloadUnusedAsset;
            return audioClip;
        }

        public static byte[] AudioClipToWavBytes(AudioClip clip)
        {
            Il2CppStructArray<float> samples = new Il2CppStructArray<float>((long)clip.samples * clip.channels);
            clip.GetData(samples, 0);

            int sampleCount = samples.Length;
            short[] intData = new short[sampleCount];
            byte[] bytesData = new byte[sampleCount * 2];

            for (int i = 0; i < sampleCount; i++)
            {
                float clampedSample = Mathf.Clamp(samples[i], -1f, 1f);
                intData[i] = (short) (clampedSample * short.MaxValue);
            }

            Buffer.BlockCopy(intData, 0, bytesData, 0, bytesData.Length);

            MemoryStream stream = new MemoryStream();
            BinaryWriter writer = new BinaryWriter(stream);

            int fileSize = _wavHeaderSize + bytesData.Length - 8;
            int sampleRate = clip.frequency;
            int channels = clip.channels;
            int byteRate = sampleRate * channels * 2;

            // Header stuff
            writer.Write(Encoding.UTF8.GetBytes("RIFF"));
            writer.Write(fileSize);
            writer.Write(Encoding.UTF8.GetBytes("WAVE"));

            writer.Write(Encoding.UTF8.GetBytes("fmt "));
            writer.Write(16);
            writer.Write((short) 1);
            writer.Write((short) channels);
            writer.Write(sampleRate);
            writer.Write(byteRate);
            writer.Write((short) (channels * 2));
            writer.Write((short) 16);

            // The actual data
            writer.Write(Encoding.UTF8.GetBytes("data"));
            writer.Write(bytesData.Length);

            writer.Write(bytesData);

            writer.Flush();
            byte[] wavFileBytes = stream.ToArray();

            writer.Close();
            stream.Close();

            return wavFileBytes;
        }

        // Cuts out what the microphone recorded while the game was stuck.
        private static float[] RemovePauses(float[] source, int totalSamples, List<Tuple<float, float>> markers)
        {
            float[] kept = new float[totalSamples];
            int keptCount = 0;
            int lastIndex = 0;

            foreach (var marker in markers)
            {
                int markerIndex = Math.Min((int) marker.Item1, totalSamples);
                int count = markerIndex - lastIndex;

                if (count > 0)
                {
                    Array.Copy(source, lastIndex, kept, keptCount, count);
                    keptCount += count;
                }

                lastIndex = Math.Max(lastIndex, (int) marker.Item1 + (int) (marker.Item2 * _micFrequency));
            }

            if (lastIndex < totalSamples)
            {
                Array.Copy(source, lastIndex, kept, keptCount, totalSamples - lastIndex);
                keptCount += totalSamples - lastIndex;
            }

            Array.Resize(ref kept, keptCount);
            return kept;
        }
    }
}
