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
        private List<string> awayAndRegular = new List<string>();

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

            // Built once so GetClips hands back the same list each time and the manager can tell nothing changed.
            awayAndRegular = AllClips[AudioPackSettings.AwayFromPlayers].Concat(AllClips[AudioPackSettings.None]).ToList();
        }

        public List<string> GetClips(bool awayFromPlayers) {
            List<string> away = AllClips[AudioPackSettings.AwayFromPlayers];

            if (awayFromPlayers && away.Count > 0)
                return Settings.IncludeRegularPacksWhenAway.Value ? awayAndRegular : away;

            return AllClips[AudioPackSettings.None];
        }
    }
}