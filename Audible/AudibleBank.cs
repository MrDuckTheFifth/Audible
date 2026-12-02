using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Audible {
    // The game turns Unity's own audio off and plays everything through Wwise, so AudioSource and
    // AudioListener stay silent. This loads a tiny Wwise soundbank with one 2D "Audio Input" event
    // that we feed our own samples into. It has its own bank and event ids, so it never clashes with
    // the voice chat mods that use the same trick.
    public static class AudibleBank {
        public const string EventName = "Play_Audible_Ambience";
        private const string ResourceName = "Audible.Audible.bnk";
        private const float RetrySeconds = 5f;

        private static float nextAttempt;
        private static bool warned;

        public static bool Loaded { get; private set; }

        public static bool EnsureLoaded() {
            if (Loaded)
                return true;
            if (Time.unscaledTime < nextAttempt || !AkSoundEngine.IsInitialized())
                return false;
            nextAttempt = Time.unscaledTime + RetrySeconds;

            byte[] bytes = ReadEmbedded();
            if (bytes == null)
                return false;

            GCHandle handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
            try {
                AKRESULT result = AkSoundEngine.LoadBankMemoryCopy(handle.AddrOfPinnedObject(), (uint)bytes.Length, out uint bankId);

                // Already loaded means a second copy of the mod got there first; the event is there either way.
                if (result == AKRESULT.AK_Success || result == AKRESULT.AK_BankAlreadyLoaded) {
                    Loaded = true;
                    Main.Log.Msg($"Wwise soundbank loaded (id {bankId})");
                }
                else if (!warned) {
                    warned = true;
                    Main.Log.Warning($"Wwise soundbank failed to load: {result}, retrying every {RetrySeconds:0} s");
                }
            }
            finally {
                handle.Free();
            }

            return Loaded;
        }

        private static byte[] ReadEmbedded() {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName)) {
                if (stream == null) {
                    if (!warned) {
                        warned = true;
                        Main.Log.Error($"Embedded soundbank '{ResourceName}' is missing from the DLL");
                    }
                    return null;
                }

                byte[] bytes = new byte[stream.Length];
                int read = 0;
                while (read < bytes.Length)
                    read += stream.Read(bytes, read, bytes.Length - read);
                return bytes;
            }
        }
    }
}
