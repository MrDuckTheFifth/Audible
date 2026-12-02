using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Audible {
    public class AudioManager : IDisposable {
        private const float RepostSeconds = 5f;
        private const float StallSeconds = 2f;

        // Seconds before the gap ends at which the next file starts loading, so it is ready on time.
        private const float PreloadSeconds = 10f;
        // How long a track may report zero voices right after starting before it counts as ended.
        private const float VoiceGraceSeconds = 1f;

        private readonly AudioLoader loader;
        private readonly AudioMixer mixer = new AudioMixer();
        internal readonly AmbienceEnviornmentDetector detector = new AmbienceEnviornmentDetector();
        private readonly AkAudioInputManager.AudioSamplesDelegate samplesDelegate;
        private readonly AkAudioInputManager.AudioFormatDelegate formatDelegate;
        private readonly System.Random random = new System.Random();
        private readonly HashSet<string> keep = new HashSet<string>();

        private GameObject emitter;
        private uint playingId;
        private float nextPost;
        private bool postFailWarned;
        private float appliedVolume = -1f;
        private long lastReads = -1;
        private float readsChangedAt;
        private float nextStallLog;

        const float fade = 2f;

        private AkAudioListener boundListener;
        private bool hasBoundListener;
        private bool listenerLost;

        private List<string> currentSet;
        private string currentPath;
        private string nextPath;
        private string lastDescription;
        private float nextTrim;
        private float nextDebugLog;

        private float nextPlayAt;
        private float trackStartedAt;

        public bool isPlaying;

        // Player just joined, so the first track uses InitialWaitTime instead of the full gap.
        bool isInitial = true;

        public AudioManager(AudioLoader loader) {
            this.loader = loader;

            samplesDelegate = mixer.ProvideSamples;
            formatDelegate = mixer.ProvideFormat;

            detector.Changed += MarkAmbienceDirty;

            // Everything RefreshAmbienceSet reads besides the detector.
            Settings.Enabled.OnEntryValueChanged.Subscribe(OnBoolSettingChanged);
            Settings.IncludeRegularPacksWhenAway.OnEntryValueChanged.Subscribe(OnBoolSettingChanged);
            Settings.Volume.OnEntryValueChanged.Subscribe(OnVolumeChanged);

            Rebind();
        }

        private bool setDirty = true;   // true so the first Update picks a set
        private bool volumeDirty;
        private float nextTickAt;

        public void MarkAmbienceDirty() => setDirty = true;

        private void OnBoolSettingChanged(bool oldValue, bool newValue) => setDirty = true;
        private void OnVolumeChanged(float oldValue, float newValue) => volumeDirty = true;

        public void Update() {
            if (!AudibleBank.EnsureLoaded())
                return;

            // A respawn, the customizer or a cave teleporter can replace the listener at any time.
            Rebind();

            EnsureStream();

            if (volumeDirty) {
                volumeDirty = false;
                ApplyVolume();
            }

            // Raises Changed (and so sets setDirty) only when something the set depends on changed.
            detector.Poll();

            if (setDirty) {
                setDirty = false;
                RefreshAmbienceSet();
                nextTickAt = 0f;
            }

            if (Time.unscaledTime >= nextTickAt)
                TickPlayback();

            TrimLoadedClips();

            DebugLog();
        }

        private void TickPlayback() {
            if (currentSet == null) {
                nextTickAt = float.MaxValue;
                return;
            }

            float now = Time.unscaledTime;

            if (isPlaying) {
                UpdateCurrentTrack(fade);

                if (isPlaying) {
                    // Wake exactly when the fade should start, but check at least once a second for a vanished voice.
                    float untilFade = (float)(mixer.SecondsLeftInCurrent() - fade);
                    nextTickAt = now + Mathf.Clamp(untilFade, 0f, 1f);
                }
                else {
                    nextTickAt = 0f; // just entered the gap, schedule from the new nextPlayAt next frame
                }

                return;
            }

            float preloadAt = nextPlayAt - PreloadSeconds;

            if (now < preloadAt) {
                nextTickAt = preloadAt;
                return;
            }

            if (nextPath != null)
                loader.GetClip(nextPath);

            if (now < nextPlayAt) {
                nextTickAt = nextPlayAt;
                return;
            }

            if (nextPath == null)
                nextPath = PickClip(currentSet, null);

            if (nextPath == null) {
                ScheduleNext(); nextTickAt = 0f;
                return;
            }

            TryStart(nextPath, fade);

            nextTickAt = isPlaying ? 0f : now + 0.25f; // clip still loading
        }

        private void EnsureStream() {
            if (emitter == null) {
                emitter = new GameObject("Audible Ambience");
                UnityEngine.Object.DontDestroyOnLoad(emitter);

                AkGameObj akGameObj = emitter.AddComponent<AkGameObj>();
                akGameObj.Register();
                akGameObj.AttachToTransform(emitter.transform);

                playingId = 0;
                appliedVolume = -1f;
                ApplyVolume();
            }

            if (playingId == 0) {
                Post();
                return;
            }

            // While something is playing, Wwise has to keep pulling samples. If it stops, start the stream again.
            // (During the silent gap there are no voices, which is treated as healthy.)
            long reads = mixer.Reads;

            if (reads != lastReads || mixer.VoiceCount == 0) {
                lastReads = reads;
                readsChangedAt = Time.unscaledTime;
            }
            else if (Time.unscaledTime - readsChangedAt > StallSeconds && Time.unscaledTime >= nextPost) {
                if (Time.unscaledTime >= nextStallLog) {
                    nextStallLog = Time.unscaledTime + 60f;
                    Main.Log.Warning("Ambience stream stopped pulling audio, restarting it");
                }

                Restart();
            }
        }

        private void Post() {
            if (Time.unscaledTime < nextPost)
                return;

            nextPost = Time.unscaledTime + RepostSeconds;

            playingId = AkAudioInputManager.PostAudioInputEvent(AudibleBank.EventName, emitter, samplesDelegate, formatDelegate);

            if (playingId == 0) {

                if (!postFailWarned) {
                    postFailWarned = true;
                    Main.Log.Warning($"Could not start the ambience stream, retrying every {RepostSeconds:0} s");
                }

                return;
            }

            lastReads = -1;
            readsChangedAt = Time.unscaledTime;
            Main.Log.Msg($"Ambience stream started (playing id {playingId})");
        }

        private void Restart() {

            if (playingId != 0) {
                AkSoundEngine.StopPlayingID(playingId);
                playingId = 0;
            }

            nextPost = 0f;
            Post();
        }

        private void Rebind() {
            List<AkAudioListener> listeners = AkAudioListener.DefaultListeners.ListenerList;
            AkAudioListener current = listeners.Count > 0 ? listeners[0] : null;

            if (current == null) {
                listenerLost = true;
                return;
            }

            if (hasBoundListener && (listenerLost || !ReferenceEquals(current, boundListener)) && emitter != null) {
                Main.Log.Msg("Audio listener changed, restarting the ambience stream");
                DestroyStream();
            }

            listenerLost = false;
            boundListener = current;
            hasBoundListener = true;
        }

        private void ApplyVolume() {
            if (emitter == null)
                return;

            float volume = Mathf.Clamp(Settings.Volume.Value, 0f, 4f);

            if (volume == appliedVolume)
                return;

            appliedVolume = volume;
            AkSoundEngine.SetGameObjectOutputBusVolume(emitter, null, volume);
        }

        // Decides which set of clips should be active. Call only when something it reads has changed
        // (Enabled, InWorld, chunk pack, night, away from players); Update runs it via the dirty flag.
        private void RefreshAmbienceSet() {
            List<string> wanted = null;
            string description;

            if (!Settings.Enabled.Value) {
                description = "off (Enabled = false)";
            }
            else if (!detector.InWorld) {
                description = "off (not in a world)";
            }
            else if (!detector.HasPack) {
                description = "off (area has no pack yet)";
            }
            else {
                AudioPack pack = loader.AllAudioPacks[detector.valueBasedOnChunk];
                wanted = pack.GetClips(detector.IsAwayFromPlayers);

                bool away = !ReferenceEquals(wanted, pack.AllClips[AudioPackSettings.None]);
                description = $"{pack.Name}{(away ? "/Away_From_Players" : "")} ({wanted.Count} file(s))";

                if (wanted.Count == 0) {
                    wanted = null;
                    description = $"silent, no .wav files in {pack.Name}";
                }
            }

            if (description != lastDescription) {
                lastDescription = description;
                Main.Log.Msg($"Ambience: {description}");
            }

            // Same set as before (e.g. night changed but this pack has no night clips): nothing to do.
            if (ReferenceEquals(wanted, currentSet))
                return;

            bool wasActive = currentSet != null;
            currentSet = wanted;

            if (wanted == null) {
                // Left the world / disabled / nothing to play: cut the music and forget the schedule.
                mixer.FadeOutAll(fade);
                ResetPlayback();

                // Next time a set becomes active (joining, rejoining, re-enabling), use the short first wait.
                isInitial = true;
                return;
            }

            // Entering a world (or coming back from an empty set): start a fresh countdown.
            if (!wasActive)
                ScheduleNext();

            // A track that is already playing is allowed to finish; the new set only decides what comes next.
            nextPath = PickClip(wanted, currentPath);
        }

        // Once the track is about to end, fade it out and start the silent gap.
        private void UpdateCurrentTrack(float fade) {
            bool nearlyDone = mixer.SecondsLeftInCurrent() <= fade;
            bool vanished = mixer.VoiceCount == 0 && Time.unscaledTime - trackStartedAt > VoiceGraceSeconds;

            if (!nearlyDone && !vanished)
                return;

            mixer.FadeOutAll(fade);

            // Remember what just played so the next pick avoids it.
            string finished = currentPath;

            isPlaying = false;
            currentPath = null;
            ScheduleNext();

            nextPath = PickClip(currentSet, finished);
        }

        private void TryStart(string path, float fade) {
            AudioClipData clip = loader.GetClip(path);

            if (clip != null) {
                mixer.Play(clip, fade);
                currentPath = path;
                trackStartedAt = Time.unscaledTime;
                isPlaying = true;

                // Pick (but do not load) what could follow; it is only used if the set changes before the gap ends.
                nextPath = PickClip(currentSet, path);
            }
            else if (loader.HasFailed(path)) {
                nextPath = PickClip(currentSet, path);

                if (nextPath == null || nextPath == path) {
                    nextPath = null;
                    ScheduleNext();
                }
            }
        }

        // Random delay in [MinWait, MaxWait] minutes, like Minecraft's music timer. Settings are read here,
        // so changing them while playing applies from the next gap.
        private void ScheduleNext() {
            float delay;

            if (isInitial) {
                isInitial = false;
                delay = Mathf.Max(0f, Settings.InitialWaitTime.Value) * 60f;
            }
            else {
                float min = Mathf.Max(0f, Settings.MinWait.Value) * 60f;
                float max = Mathf.Max(min, Settings.MaxWait.Value * 60f);
                delay = min + (float)random.NextDouble() * (max - min);
            }

            nextPlayAt = Time.unscaledTime + delay;
            Main.Log.Msg($"Next ambience track in {delay / 60f:0.0} minute(s)");
        }

        private void ResetPlayback() {
            isPlaying = false;
            currentPath = null;
            nextPath = null;
            nextPlayAt = 0f;
        }

        // A random file from the set that is not the one playing now (unless it is the only one) and has not failed to load.
        private string PickClip(List<string> set, string except) {
            List<string> options = new List<string>();

            foreach (string path in set) {
                if (path != except && !loader.HasFailed(path))
                    options.Add(path);
            }

            if (options.Count == 0)
                return except != null && !loader.HasFailed(except) ? except : null;

            return options[random.Next(options.Count)];
        }

        private void TrimLoadedClips() {
            if (Time.unscaledTime < nextTrim)
                return;

            nextTrim = Time.unscaledTime + 1f;

            keep.Clear();
            mixer.AddPlayingPaths(keep);

            // Only hold the next file in memory while it is about to be used.
            if (nextPath != null && !isPlaying && Time.unscaledTime >= nextPlayAt - PreloadSeconds)
                keep.Add(nextPath);

            loader.KeepOnly(keep);
        }

        private void DebugLog() {
            if (!Settings.DebugLog.Value || Time.unscaledTime < nextDebugLog)
                return;

            nextDebugLog = Time.unscaledTime + 10f;

            string nearest = detector.NearestPlayerDistance == float.MaxValue ? "none" : $"{detector.NearestPlayerDistance:0} m";
            string playing = currentPath == null ? "-" : Path.GetFileName(currentPath);
            string wait = isPlaying || currentSet == null ? "-" : $"{Mathf.Max(0f, nextPlayAt - Time.unscaledTime):0} s";

            Main.Log.Msg($"[status] stream {playingId}, pulls {mixer.Reads}, stereo {mixer.Stereo}, voices {mixer.VoiceCount}, " +
                $"playing {playing}, next track in {wait}, night {detector.IsNight}, nearest player {nearest}, away {detector.IsAwayFromPlayers}, volume {appliedVolume:0.##}");
        }

        // The next Update makes a new emitter, which picks up the current listeners, and posts on it.
        private void DestroyStream() {
            if (playingId != 0) {
                AkSoundEngine.StopPlayingID(playingId);
                playingId = 0;
            }

            if (emitter != null)
                UnityEngine.Object.Destroy(emitter);

            emitter = null;
            nextPost = 0f;
        }

        public void Dispose() {
            detector.Changed -= MarkAmbienceDirty;
            detector.Dispose();

            Settings.Enabled.OnEntryValueChanged.Unsubscribe(OnBoolSettingChanged);
            Settings.IncludeRegularPacksWhenAway.OnEntryValueChanged.Unsubscribe(OnBoolSettingChanged);
            Settings.Volume.OnEntryValueChanged.Unsubscribe(OnVolumeChanged);

            DestroyStream();
        }
    }
}