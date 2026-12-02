using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Audible {
    public enum AudioPackSettings {
        None,
        AwayFromPlayers
    }

    // One folder of ambience, e.g. Audible/Daytime_Ambience.
    // Files directly in it play any time; files in Away_From_Players replace them while nobody is near you.
    public class AudioPack {
        public readonly string Name;
        public readonly string Folder;

        /// <summary>
        /// Ambience that plays when you are not near any players.
        /// </summary>
        public readonly string AwayFromPlayers;

        public Dictionary<AudioPackSettings, List<string>> AllClips = new Dictionary<AudioPackSettings, List<string>>();

        public AudioPack(string name, string audibleFolder) {
            Name = name;
            Folder = Path.Combine(audibleFolder, name);
            AwayFromPlayers = Path.Combine(Folder, "Away_From_Players");

            CreateSubfolders();
            Scan();
        }

        private void CreateSubfolders() {
            Directory.CreateDirectory(AwayFromPlayers);
        }

        public void Scan() {
            CreateSubfolders();

            AllClips = new Dictionary<AudioPackSettings, List<string>> {
                [AudioPackSettings.None] = AudioLoader.FindAudioFiles(Folder),
                [AudioPackSettings.AwayFromPlayers] = AudioLoader.FindAudioFiles(AwayFromPlayers),
            };
        }

        public List<string> GetClips(bool awayFromPlayers) {
            List<string> away = AllClips[AudioPackSettings.AwayFromPlayers];

            if (awayFromPlayers && away.Count > 0)
                // get both
                return away.Concat(AllClips[AudioPackSettings.None]).ToList();

            return AllClips[AudioPackSettings.None];
        }
    }
}