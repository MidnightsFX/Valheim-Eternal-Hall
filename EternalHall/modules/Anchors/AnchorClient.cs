using HarmonyLib;
using System.Collections.Generic;
using System.Linq;

namespace EternalHall.modules.Anchors {
    // The anchors the local player is attuned to, as the server last sent them. The Rune of Returning offers these
    // beside the player's islands, and an anchor stone glows for a player attuned to it.
    internal static class AnchorClient {
        private static List<AnchorInfo> known = new List<AnchorInfo>();

        internal static IReadOnlyList<AnchorInfo> Known => known;

        // Bumped whenever the list changes, so stones in view can tell when to light up.
        internal static int Version { get; private set; }

        internal static bool IsAttuned(string key) {
            return known.Any(a => a.Key == key);
        }

        internal static AnchorInfo Find(string key) {
            return known.FirstOrDefault(a => a.Key == key);
        }

        // A list from the server. With a message, it answers this player's attempt to attune to the anchor with this
        // key, so the message is shown, and a newly found anchor gets its pin.
        internal static void Apply(List<AnchorInfo> anchors, string message, string key) {
            HashSet<string> before = new HashSet<string>(known.Select(a => a.Key));
            known = anchors ?? new List<AnchorInfo>();
            Version++;
            Player player = Player.m_localPlayer;
            if (string.IsNullOrEmpty(message) || player == null) { return; }
            AnchorInfo anchor = string.IsNullOrEmpty(key) ? null : Find(key);
            player.Message(MessageHud.MessageType.Center, Localization.instance.Localize(message, anchor?.Name ?? ""));
            if (anchor != null && before.Contains(anchor.Key) == false) {
                Logger.LogInfo($"Attuned to the {anchor.Name} at {anchor.Position}.");
                if (ValConfig.AnchorMapPin.Value && Minimap.instance != null) {
                    Minimap.instance.DiscoverLocation(anchor.Position, Minimap.PinType.Icon4, anchor.Name, showMap: false);
                }
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.OnSpawned))]
        private static class Player_OnSpawned_Patch {
            private static void Postfix(Player __instance) {
                if (__instance == Player.m_localPlayer) { AnchorNetwork.RequestList(); }
            }
        }

        // Another world's anchors mean nothing here.
        [HarmonyPatch(typeof(ZNet), nameof(ZNet.OnDestroy))]
        private static class ZNet_OnDestroy_Patch {
            private static void Postfix() {
                known = new List<AnchorInfo>();
                Version++;
            }
        }
    }
}
