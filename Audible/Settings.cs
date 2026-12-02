using MelonLoader;

namespace Audible {
    // Saved in UserData/MelonPreferences.cfg under [Audible].
    public static class Settings {
        public static MelonPreferences_Entry<bool> Enabled;
        public static MelonPreferences_Entry<float> Volume;
        public static MelonPreferences_Entry<float> NearPlayerDistance;
        public static MelonPreferences_Entry<bool> DebugLog;
        public static MelonPreferences_Entry<bool> IncludeRegularPacksWhenAway;
        public static MelonPreferences_Entry<float> MinWait;
        public static MelonPreferences_Entry<float> MaxWait;
        public static MelonPreferences_Entry<float> InitialWaitTime;

        public static void Init() {
            MelonPreferences_Category category = MelonPreferences.CreateCategory("Audible");

            Enabled = category.CreateEntry("Enabled", true, description: "Play ambience at all.");
            IncludeRegularPacksWhenAway = category.CreateEntry("IncludeRegularPacksWhenAway", true, description: "Include regular packs when away from players.");
            MinWait = category.CreateEntry("MinWait", 10f, description: "Minimum wait time (in minutes) between ambience changes.");
            MaxWait = category.CreateEntry("MaxWait", 20f, description: "Maximum wait time (in minutes) between ambience changes.");
            InitialWaitTime = category.CreateEntry("InitialWaitTime", 3.5f, description: "Initial wait time (in minutes) before the first ambience starts. It also uses this timer when you die and respawn.");
            Volume = category.CreateEntry("Volume", 1f, description: "0 is silent, 1 is normal, up to 4 is louder.");
            NearPlayerDistance = category.CreateEntry("NearPlayerDistance", 100f, description: "Another player closer than this (meters) means you are not away from players.");
            DebugLog = category.CreateEntry("DebugLog", false, description: "Write a status line to the log every 10 seconds.");
        }
    }
}