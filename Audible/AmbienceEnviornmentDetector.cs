using Alta.Chunks;
using Alta.Networking.Scripts.Player;
using System;
using UnityEngine;
using ChunkRegion = Alta.FriendLocation.ChunkRegion;

namespace Audible {
    // Works out where the local player is: in a world at all, which pack fits the area and time of day,
    // and whether anyone is nearby. Raises Changed only when one of those actually changes, so the
    // AudioManager can skip choosing a set on every other frame.
    public class AmbienceEnviornmentDetector : IDisposable {
        private const float PlayerCheckSeconds = 0.5f;

        public bool InWorld { get; private set; }
        public bool IsNight { get; private set; }
        public bool IsAwayFromPlayers { get; private set; } = true;
        public float NearestPlayerDistance { get; private set; } = float.MaxValue;

        // False until the player has been in an area that maps to a pack.
        public bool HasPack { get; private set; }
        public AudioPackValue valueBasedOnChunk { get; private set; }

        internal event Action Changed;

        private readonly Func<LocationChunk> getChunk;
        private readonly Action unsubscribeChunks;
        private LocationChunk chunk;
        private float nextPlayerCheck;

        public AmbienceEnviornmentDetector() {
            var chunks = Player.Current.ChunkManager;
            chunks.ChunkChanged += ChunkChanged;
            unsubscribeChunks = () => chunks.ChunkChanged -= ChunkChanged;
            getChunk = () => chunks.Chunk;

            GameTimeManager.NightChanged += NightChanged;

            // The player may already be standing in a chunk (ChunkChanged fired before we subscribed).
            IsNight = GameTimeManager.IsNight;
            chunk = getChunk();
            UpdatePack();
        }

        // Call every frame. Cheap: a head lookup, plus a player scan twice a second.
        public void Poll() {
            bool changed = false;

            Transform head = GetHead(Player.Current as Player, out PlayerController controller);

            bool inWorld = head != null
                && !(controller is CustomizationPlayerController)
                && !(controller is IMenuPlayerController);

            if (inWorld != InWorld) {
                InWorld = inWorld;
                changed = true;

                // Just arrived: make sure area and time of day are current, in case an event was missed.
                if (inWorld) {
                    IsNight = GameTimeManager.IsNight;
                    chunk = getChunk();
                    UpdatePack(raise: false);
                }
            }

            if (InWorld && Time.unscaledTime >= nextPlayerCheck) {
                nextPlayerCheck = Time.unscaledTime + PlayerCheckSeconds;
                NearestPlayerDistance = FindNearestPlayer(head.position);

                // A little slack on the way out so walking along the edge does not flip it back and forth.
                float near = Settings.NearPlayerDistance.Value;
                bool away = IsAwayFromPlayers
                    ? NearestPlayerDistance >= near
                    : NearestPlayerDistance > near * 1.2f + 2f;

                if (away != IsAwayFromPlayers) {
                    IsAwayFromPlayers = away;
                    changed = true;
                }
            }

            if (changed)
                Changed?.Invoke();
        }

        private void NightChanged(bool isNight) {
            IsNight = isNight;
            UpdatePack();
        }

        private void ChunkChanged(LocationChunk newChunk) {
            chunk = newChunk;
            UpdatePack();
        }

        // Moving between areas that share a pack (town -> tavern) does not count as a change.
        private void UpdatePack(bool raise = true) {
            AudioPackValue? pack = PackFor(chunk, IsNight);

            // Areas without a pack keep whatever was playing before.
            if (pack == null || (HasPack && pack.Value == valueBasedOnChunk))
                return;

            valueBasedOnChunk = pack.Value;
            HasPack = true;

            if (raise)
                Changed?.Invoke();
        }

        private static AudioPackValue? PackFor(LocationChunk chunk, bool night) {
            if (chunk == null)
                return null;

            switch (chunk.ChunkRegion) {
                case ChunkRegion.caves:
                    return AudioPackValue.Caves_Ambience;

                case ChunkRegion.tower:
                    return AudioPackValue.Climbing_Tower_Ambience;

                case ChunkRegion.archersRefuge:
                case ChunkRegion.blacksmithBuilding:
                case ChunkRegion.carpentryHouse:
                case ChunkRegion.craftingHouse:
                case ChunkRegion.tavern:
                case ChunkRegion.town:
                case ChunkRegion.townHall:
                case ChunkRegion.tutorial:
                    return night ? AudioPackValue.Town_Nighttime_Ambience : AudioPackValue.Town_Daytime_Ambience;

                case ChunkRegion.cliffs:
                case ChunkRegion.fields:
                case ChunkRegion.glades:
                case ChunkRegion.tarn:
                    return night ? AudioPackValue.Wilds_Nighttime_Ambience : AudioPackValue.Wilds_Daytime_Ambience;

                case ChunkRegion.mountainPass:
                case ChunkRegion.pond:
                case ChunkRegion.rockArena:
                case ChunkRegion.rocklands:
                    return night ? AudioPackValue.Small_Area_Nighttime_Ambience : AudioPackValue.Small_Area_Daytime_Ambience;

                default:
                    return null;
            }
        }

        private static float FindNearestPlayer(Vector3 from) {
            float nearest = float.MaxValue;
            IPlayer local = Player.Current;

            foreach (IPlayer other in Player.AllPlayers) {
                if (other == null || ReferenceEquals(other, local))
                    continue;

                Transform head = GetHead(other as Player, out _);
                if (head == null)
                    continue;

                float distance = Vector3.Distance(from, head.position);
                if (distance < nearest)
                    nearest = distance;
            }

            return nearest;
        }

        private static Transform GetHead(Player player, out PlayerController controller) {
            controller = null;
            if (player == null)
                return null;

            try {
                controller = player.PlayerController;
                if (controller == null)
                    return null;

                Transform head = controller.Head;
                return head == null ? null : head;
            }
            catch {
                // Some controllers (bots, players mid-respawn) throw instead of returning no head.
                return null;
            }
        }

        public void Dispose() {
            GameTimeManager.NightChanged -= NightChanged;

            try {
                unsubscribeChunks();
            }
            catch {
                // The player rig may already be torn down.
            }

            Changed = null;
        }
    }
}