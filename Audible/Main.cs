using Alta.Networking.Scripts.Player;
using Alta.Utilities;
using MelonLoader;

[assembly: MelonInfo(typeof(Audible.Main), "Audible", "1.2.0", "MrDuckTheFifth")]
[assembly: MelonGame("Alta", "A Township Tale")]

namespace Audible {
    public class Main : MelonMod {
        public static MelonLogger.Instance Log;
        public static AudioLoader AudioLoader;
        public static AudioManager AudioManager;

        private bool playerInitialized;

        public override void OnInitializeMelon() {
            Log = LoggerInstance;

            Settings.Init();

            Player.LocalPlayerSet += LocalPlayerSet;
            Player.OnPlayerRemoved += PlayerRemoved;
        }

        private void PlayerRemoved(Player player) {
            if (Player.Current == player) {
                AudioManager?.Dispose();

                // create whole new audio manager.
                AudioManager = null;

                playerInitialized = false;
            }
        }

        // Rescan on every join so new files show up without restarting the game.
        private void LocalPlayerSet(IPlayer player) {
            AudioLoader?.Rescan();

            playerInitialized = true;
        }

        public override void OnUpdate() {
            if (!playerInitialized)
                return;

            if (AudioLoader == null) {
                IAltaFolder gameFolder = AltaIO.GameFolder;

                if (gameFolder == null)
                    return;

                AudioLoader = new AudioLoader(gameFolder.GetSubfolder("Audible"));
            }

            if (AudioManager == null && AudioLoader != null) {
                AudioManager = new AudioManager(AudioLoader);
            }

            AudioManager?.Update();
        }

        public override void OnDeinitializeMelon() {
            AudioManager?.Dispose();
        }
    }

    // Doesn't work.
    //[HarmonyPatch(typeof(AmbienceAudio))]
    //internal static class PatchDaytimeAmbienceVolumeBecauseItsWayTooFreakingLoud {
    //    // Halves what external scripts see when they read AmbienceAudio.Volume
    //    [HarmonyPatch(nameof(AmbienceAudio.Volume), MethodType.Getter)]
    //    [HarmonyPostfix]
    //    public static void VolumeGetterPostfix(AmbienceAudio __instance, ref float __result) {
    //        // Only adjust daytime ambience
    //        if (__instance.gameObject.name != "Day ambience" || __instance.IsMuted || (Main.AudioManager != null && !Main.AudioManager.isPlaying))
    //            return;

    //        __result *= 0.5f;
    //    }
    //}
}