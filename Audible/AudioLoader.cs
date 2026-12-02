using Alta.Utilities;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace Audible {
    public enum AudioPackValue {
        Small_Area_Daytime_Ambience,
        Small_Area_Nighttime_Ambience,

        Town_Daytime_Ambience,
        Town_Nighttime_Ambience,

        Wilds_Daytime_Ambience,
        Wilds_Nighttime_Ambience,

        //Forest_Daytime_Ambience,
        //Forest_Nighttime_Ambience,

        Caves_Ambience,

        Climbing_Tower_Ambience,
    }

    // Finds the audio files and decodes them on a background thread when they are needed.
    public class AudioLoader {
        public readonly string AudibleFolder;

        public readonly Dictionary<AudioPackValue, AudioPack> AllAudioPacks = new Dictionary<AudioPackValue, AudioPack>();

        private readonly object sync = new object();
        private readonly Dictionary<string, AudioClipData> loaded = new Dictionary<string, AudioClipData>();
        private readonly HashSet<string> loading = new HashSet<string>();
        private readonly HashSet<string> failed = new HashSet<string>();
        private static readonly HashSet<string> warnedFormats = new HashSet<string>();

        public AudioLoader(IAltaFolder audible) {
            AudibleFolder = audible.Path;

            AllAudioPacks[AudioPackValue.Small_Area_Daytime_Ambience] = new AudioPack("Small_Area_Daytime_Ambience", AudibleFolder);
            AllAudioPacks[AudioPackValue.Small_Area_Nighttime_Ambience] = new AudioPack("Small_Area_Nighttime_Ambience", AudibleFolder);

            AllAudioPacks[AudioPackValue.Town_Daytime_Ambience] = new AudioPack("Town_Daytime_Ambience", AudibleFolder);
            AllAudioPacks[AudioPackValue.Town_Nighttime_Ambience] = new AudioPack("Town_Nighttime_Ambience", AudibleFolder);

            AllAudioPacks[AudioPackValue.Wilds_Daytime_Ambience] = new AudioPack("Wilds_Daytime_Ambience", AudibleFolder);
            AllAudioPacks[AudioPackValue.Wilds_Nighttime_Ambience] = new AudioPack("Wilds_Nighttime_Ambience", AudibleFolder);

            //AllAudioPacks[AudioPackValue.Forest_Daytime_Ambience] = new AudioPack("Forest_Daytime_Ambience", AudibleFolder);
            //AllAudioPacks[AudioPackValue.Forest_Nighttime_Ambience] = new AudioPack("Forest_Nighttime_Ambience", AudibleFolder);

            AllAudioPacks[AudioPackValue.Caves_Ambience] = new AudioPack("Caves_Ambience", AudibleFolder);

            AllAudioPacks[AudioPackValue.Climbing_Tower_Ambience] = new AudioPack("Climbing_Tower_Ambience", AudibleFolder);

            LogFound();
        }

        public void Rescan() {
            foreach (AudioPack pack in AllAudioPacks.Values)
                pack.Scan();

            lock (sync)
                failed.Clear();

            LogFound();
        }

        private void LogFound() {
            Main.Log.Msg($"Audio folder: {AudibleFolder}");
            foreach (AudioPack pack in AllAudioPacks.Values) {
                Main.Log.Msg($"  {pack.Name}: {pack.AllClips[AudioPackSettings.None].Count} file(s), " +
                    $"Away_From_Players: {pack.AllClips[AudioPackSettings.AwayFromPlayers].Count} file(s)");
            }
        }

        public static List<string> FindAudioFiles(string folder) {
            List<string> files = new List<string>();
            if (!Directory.Exists(folder))
                return files;

            foreach (string file in Directory.GetFiles(folder).OrderBy(f => f, StringComparer.OrdinalIgnoreCase)) {
                string extension = Path.GetExtension(file).ToLowerInvariant();
                if (extension == ".wav") {
                    files.Add(file);
                }
                else if ((extension == ".ogg" || extension == ".mp3") && warnedFormats.Add(file)) {
                    Main.Log.Warning($"Skipping {Path.GetFileName(file)}: only .wav files are supported, convert it to .wav (Audacity can).");
                }
            }

            return files;
        }

        // Returns the decoded clip, or null while it is still loading (or if it failed).
        public AudioClipData GetClip(string path) {
            lock (sync) {
                if (loaded.TryGetValue(path, out AudioClipData clip))
                    return clip;

                if (failed.Contains(path) || loading.Contains(path))
                    return null;

                loading.Add(path);
            }

            ThreadPool.QueueUserWorkItem(_ => Decode(path));

            return null;
        }

        public bool HasFailed(string path) {
            lock (sync)
                return failed.Contains(path);
        }

        // Drops decoded clips that are not playing or about to play, so memory stays small.
        public void KeepOnly(ICollection<string> keep) {
            lock (sync) {
                foreach (string path in loaded.Keys.Where(p => !keep.Contains(p)).ToList())
                    loaded.Remove(path);
            }
        }

        private void Decode(string path) {
            try {
                AudioClipData clip = WavFile.Load(path);
                Main.Log.Msg($"Loaded {Path.GetFileName(path)} ({clip.Seconds:0.0} s, {clip.SampleRate} Hz, {clip.Channels} ch)");

                lock (sync) {
                    loading.Remove(path);
                    loaded[path] = clip;
                }
            }
            catch (Exception e) {
                Main.Log.Error($"Could not load {Path.GetFileName(path)}: {e.Message}");

                lock (sync) {
                    loading.Remove(path);
                    failed.Add(path);
                }
            }
        }
    }
}