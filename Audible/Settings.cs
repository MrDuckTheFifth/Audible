using MelonLoader;

namespace Audible {
    // Saved in UserData/MelonPreferences.cfg under [Audible].
    public static class Settings {
        public static MelonPreferences_Entry<bool> Enabled;
        public static MelonPreferences_Entry<float> Volume;
        public static MelonPreferences_Entry<float> FadeSeconds;
        public static MelonPreferences_Entry<float> NearPlayerDistance;
        public static MelonPreferences_Entry<bool> DebugLog;

        public static void Init() {
            MelonPreferences_Category category = MelonPreferences.CreateCategory("Audible");

            Enabled = category.CreateEntry("Enabled", true, description: "Play ambience at all.");
            Volume = category.CreateEntry("Volume", 1f, description: "0 is silent, 1 is normal, up to 4 is louder.");
            FadeSeconds = category.CreateEntry("FadeSeconds", 4f, description: "How long tracks take to fade in, out and into each other.");
            NearPlayerDistance = category.CreateEntry("NearPlayerDistance", 100f, description: "Another player closer than this (meters) means you are not away from players.");
            DebugLog = category.CreateEntry("DebugLog", false, description: "Write a status line to the log every 10 seconds.");
        }

        public static float Fade => FadeSeconds.Value < 0.05f ? 0.05f : FadeSeconds.Value;
    }
}