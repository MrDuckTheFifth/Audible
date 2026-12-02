using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Audible {
    public class AudioManager : IDisposable {
        private const float RepostSeconds = 5f;
        private const float StallSeconds = 2f;

        // Gap between tracks. Move these into Settings if you want them configurable.
        private const float MinDelayMinutes = 10f;
        private const float MaxDelayMinutes = 20f;
        // Seconds before the gap ends at which the next file starts loading, so it is ready on time.
        private const float PreloadSeconds = 10f;
        // How long a track may report zero voices right after starting before it counts as ended.
        private const float VoiceGraceSeconds = 1f;

        private readonly AudioLoader loader;
        private readonly AudioMixer mixer = new AudioMixer();
        private readonly AmbienceEnviornmentDetector detector = new AmbienceEnviornmentDetector();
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
        private bool reportedChannels;

        private AkAudioListener boundListener;
        private bool hasBoundListener;
        private bool listenerLost;

        private List<string> currentSet;
        private string currentPath;
        private string nextPath;
        private string lastDescription;
        private float nextTrim;
        private float nextDebugLog;

        // Time (Time.unscaledTime) at which the next track is allowed to start, and when the current one began.
        private float nextPlayAt;
        private float trackStartedAt;

        public bool isPlaying;

        // Player just joined, so we load audio after one minute instead for the first track.
        static bool isInitial = true;

        public AudioManager(AudioLoader loader) {
            this.loader = loader;
            samplesDelegate = mixer.ProvideSamples;
            formatDelegate = mixer.ProvideFormat;
        }

        public void Update() {
            // No Wwise (main menu still booting, or a dedicated server): nothing to do yet.
            if (!AudibleBank.EnsureLoaded())
                return;

            detector.Update();
            EnsureStream();
            RebindIfListenerChanged();
            ApplyVolume();
            ChooseAmbience();
            ReportChannels();
            TrimLoadedClips();
            DebugLog();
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

        // Joining a world, dying, the character customizer and cave teleporters rebuild the player rig and its
        // Wwise listener. An emitter keeps the listeners it saw when it was created, so a stream started before
        // that keeps running but nobody hears it. Throw the emitter away and post again on a fresh one.
        private void RebindIfListenerChanged() {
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
            float volume = Mathf.Clamp(Settings.Volume.Value, 0f, 4f);

            if (volume == appliedVolume)
                return;

            appliedVolume = volume;
            AkSoundEngine.SetGameObjectOutputBusVolume(emitter, null, volume);
        }

        private void ChooseAmbience() {
            float fade = Settings.Fade;
            List<string> wanted = null;
            string description;

            if (!Settings.Enabled.Value) {
                description = "off (Enabled = false)";
            }
            else if (!detector.InWorld) {
                description = "off (not in a world)";
            }
            else {

                AudioPack pack = loader.AllAudioPacks[detector.valueBasedOnChunk];
                wanted = pack.GetClips(detector.IsAwayFromPlayers);

                bool away = ReferenceEquals(wanted, pack.AllClips[AudioPackSettings.AwayFromPlayers]);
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

            if (!ReferenceEquals(wanted, currentSet)) {
                bool wasActive = currentSet != null;
                currentSet = wanted;

                if (wanted == null) {
                    // Left the world / disabled / nothing to play: cut the music and forget the schedule.
                    mixer.FadeOutAll(fade);
                    ResetPlayback();
                    return;
                }

                // Entering a world (or coming back from an empty set): start a fresh countdown.
                if (!wasActive)
                    ScheduleNext();

                // A track that is already playing is allowed to finish; the new set only decides what comes next.
                nextPath = PickClip(wanted, currentPath);
            }

            if (currentSet == null)
                return;

            if (isPlaying) {
                UpdateCurrentTrack(fade);
                return;
            }

            // Silent gap. Begin loading the next file shortly before it is due.
            if (nextPath != null && Time.unscaledTime >= nextPlayAt - PreloadSeconds)
                loader.GetClip(nextPath);

            if (Time.unscaledTime < nextPlayAt)
                return;

            if (nextPath == null)
                nextPath = PickClip(currentSet, null);

            // Every file in the set failed to load: try again after another gap.
            if (nextPath == null) {
                ScheduleNext();
                return;
            }

            TryStart(nextPath, fade);
        }

        // Once the track is about to end, fade it out and start the silent gap.
        private void UpdateCurrentTrack(float fade) {
            bool nearlyDone = mixer.SecondsLeftInCurrent() <= fade;
            bool vanished = mixer.VoiceCount == 0 && Time.unscaledTime - trackStartedAt > VoiceGraceSeconds;

            if (!nearlyDone && !vanished)
                return;

            mixer.FadeOutAll(fade);

            isPlaying = false;
            currentPath = null;
            ScheduleNext();

            nextPath = PickClip(currentSet, null);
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

        // Random delay in [MinDelayMinutes, MaxDelayMinutes], like Minecraft's music timer.
        private void ScheduleNext() {
            float delay = 0;

            if (isInitial) {
                isInitial = false;
                delay = 210f;
            }
            else {
                float min = Mathf.Max(0f, MinDelayMinutes) * 60f;
                float max = Mathf.Max(min, MaxDelayMinutes * 60f);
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

        private void ReportChannels() {
            if (reportedChannels || mixer.Reads < 50)
                return;

            reportedChannels = true;
            Main.Log.Msg(mixer.Stereo ? "Wwise is playing the ambience in stereo" : "Wwise is playing the ambience in mono");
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
            isInitial = true;
        }

        public void Dispose() {
            DestroyStream();
        }
    }
}