using Alta.Chunks;
using Alta.Networking.Scripts.Player;
using System;
using UnityEngine;

namespace Audible {
    // Works out where the local player is: in a world at all, day or night, and whether anyone is nearby.
    public class AmbienceEnviornmentDetector {
        public bool InWorld { get; private set; }
        public bool IsNight { get; private set; }
        public bool IsAwayFromPlayers { get; private set; } = true;
        public float NearestPlayerDistance { get; private set; } = float.MaxValue;

        private float nextPlayerCheck;

        public AudioPackValue valueBasedOnChunk;

        public AmbienceEnviornmentDetector() {
            Player.Current.ChunkManager.ChunkChanged += ChunkChanged;
            GameTimeManager.NightChanged += NightChanged;
        }

        private void NightChanged(bool IsNight) {
            ChunkChanged(Player.Current.ChunkManager.Chunk);
        }

        // muahahah nobody can stop me
        private void ChunkChanged(LocationChunk chunk) {
            switch (chunk.ChunkRegion) {
                case Alta.FriendLocation.ChunkRegion.archersRefuge:
                    valueBasedOnChunk = IsNight ? AudioPackValue.Town_Nighttime_Ambience : AudioPackValue.Small_Area_Daytime_Ambience;
                    break;
                case Alta.FriendLocation.ChunkRegion.blacksmithBuilding:
                    valueBasedOnChunk = IsNight ? AudioPackValue.Town_Nighttime_Ambience : AudioPackValue.Small_Area_Daytime_Ambience;
                    break;
                case Alta.FriendLocation.ChunkRegion.carpentryHouse:
                    valueBasedOnChunk = IsNight ? AudioPackValue.Town_Nighttime_Ambience : AudioPackValue.Small_Area_Daytime_Ambience;
                    break;
                case Alta.FriendLocation.ChunkRegion.caves:
                    valueBasedOnChunk = AudioPackValue.Caves_Ambience;
                    break;
                case Alta.FriendLocation.ChunkRegion.cliffs:
                    valueBasedOnChunk = IsNight ? AudioPackValue.Wilds_Nighttime_Ambience : AudioPackValue.Wilds_Daytime_Ambience;
                    break;
                case Alta.FriendLocation.ChunkRegion.craftingHouse:
                    valueBasedOnChunk = IsNight ? AudioPackValue.Town_Nighttime_Ambience : AudioPackValue.Small_Area_Daytime_Ambience;
                    break;
                case Alta.FriendLocation.ChunkRegion.fields:
                    valueBasedOnChunk = IsNight ? AudioPackValue.Wilds_Nighttime_Ambience : AudioPackValue.Wilds_Daytime_Ambience;
                    break;
                case Alta.FriendLocation.ChunkRegion.glades:
                    valueBasedOnChunk = IsNight ? AudioPackValue.Wilds_Nighttime_Ambience : AudioPackValue.Wilds_Daytime_Ambience;
                    break;
                case Alta.FriendLocation.ChunkRegion.mountainPass:
                    valueBasedOnChunk = IsNight ? AudioPackValue.Small_Area_Nighttime_Ambience : AudioPackValue.Small_Area_Daytime_Ambience;
                    break;
                case Alta.FriendLocation.ChunkRegion.pond:
                    valueBasedOnChunk = IsNight ? AudioPackValue.Small_Area_Nighttime_Ambience : AudioPackValue.Small_Area_Daytime_Ambience;
                    break;
                case Alta.FriendLocation.ChunkRegion.rockArena:
                    valueBasedOnChunk = IsNight ? AudioPackValue.Small_Area_Nighttime_Ambience : AudioPackValue.Small_Area_Daytime_Ambience;
                    break;
                case Alta.FriendLocation.ChunkRegion.rocklands:
                    valueBasedOnChunk = IsNight ? AudioPackValue.Small_Area_Nighttime_Ambience : AudioPackValue.Small_Area_Daytime_Ambience;
                    break;
                case Alta.FriendLocation.ChunkRegion.tarn:
                    valueBasedOnChunk = IsNight ? AudioPackValue.Wilds_Nighttime_Ambience : AudioPackValue.Wilds_Daytime_Ambience;
                    break;
                case Alta.FriendLocation.ChunkRegion.tavern:
                    valueBasedOnChunk = IsNight ? AudioPackValue.Town_Nighttime_Ambience : AudioPackValue.Small_Area_Daytime_Ambience;
                    break;
                case Alta.FriendLocation.ChunkRegion.tower:
                    valueBasedOnChunk = AudioPackValue.Climbing_Tower_Ambience;
                    break;
                case Alta.FriendLocation.ChunkRegion.town:
                    valueBasedOnChunk = IsNight ? AudioPackValue.Town_Nighttime_Ambience : AudioPackValue.Small_Area_Daytime_Ambience;
                    break;
                case Alta.FriendLocation.ChunkRegion.townHall:
                    valueBasedOnChunk = IsNight ? AudioPackValue.Town_Nighttime_Ambience : AudioPackValue.Small_Area_Daytime_Ambience;
                    break;
                case Alta.FriendLocation.ChunkRegion.tutorial:
                    valueBasedOnChunk = IsNight ? AudioPackValue.Town_Nighttime_Ambience : AudioPackValue.Small_Area_Daytime_Ambience;
                    break;
            }
        }

        public void Update() {
            Transform head = GetHead(Player.Current as Player, out PlayerController controller);

            InWorld = head != null
                && !(controller is CustomizationPlayerController)
                && !(controller is IMenuPlayerController);

            if (!InWorld)
                return;

            IsNight = GameTimeManager.IsNight;

            if (Time.unscaledTime < nextPlayerCheck)
                return;

            nextPlayerCheck = Time.unscaledTime + 0.5f;

            NearestPlayerDistance = FindNearestPlayer(head.position);

            // A little slack on the way out so walking along the edge does not flip it back and forth.
            float near = Settings.NearPlayerDistance.Value;

            if (IsAwayFromPlayers && NearestPlayerDistance < near) {
                IsAwayFromPlayers = false;
            }
            else if (!IsAwayFromPlayers && NearestPlayerDistance > near * 1.2f + 2f) {
                IsAwayFromPlayers = true;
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
    }
}