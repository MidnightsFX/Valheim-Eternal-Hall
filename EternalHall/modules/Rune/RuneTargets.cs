using EternalHall.modules.Anchors;
using EternalHall.modules.Islands;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace EternalHall.modules.Rune {
    // Where a dormant Rune of Returning takes its bearer: one of the islands they own, or an anchor they are attuned
    // to, chosen with Alt Use. The choice belongs to the character, not the rune, kept in their own data as
    // "island:<id>" or "anchor:<key>"; any rune they use follows it. With no choice, or one that no longer leads
    // anywhere, it is the lowest-numbered island they own, or with no island their first anchor.
    //
    // Islands other mods hand out (clan halls) are not offered: the mod that holds one decides who may arrive there.
    internal static class RuneTargets {
        private const string TargetKey = "EH_RuneTarget";
        private const string IslandPrefix = "island:";
        private const string AnchorPrefix = "anchor:";

        // One place a rune can go.
        internal sealed class Target {
            internal readonly IslandInfo Island;
            internal readonly AnchorInfo Anchor;

            internal Target(IslandInfo island) { Island = island; }
            internal Target(AnchorInfo anchor) { Anchor = anchor; }

            internal string Id => Island != null
                ? IslandPrefix + Island.Id.ToString(CultureInfo.InvariantCulture)
                : AnchorPrefix + Anchor.Key;

            internal bool SameAs(Target other) {
                return other != null && other.Id == Id;
            }
        }

        // The player's own islands, lowest-numbered first.
        internal static List<IslandInfo> Islands(Player player) {
            long id = player.GetPlayerID();
            return IslandLayout.Current.All
                .Where(i => i.OwnerId == id && string.IsNullOrEmpty(i.OwnerKey))
                .OrderBy(i => i.Id)
                .ToList();
        }

        // The anchors the player is attuned to, in the order they found them. None while anchors are off.
        internal static List<AnchorInfo> Anchors() {
            return ValConfig.AnchorsEnabled.Value ? AnchorClient.Known.ToList() : new List<AnchorInfo>();
        }

        internal static Target Resolve(Player player) {
            List<IslandInfo> islands = Islands(player);
            List<AnchorInfo> anchors = Anchors();
            if (player.m_customData.TryGetValue(TargetKey, out string chosen)) {
                if (chosen.StartsWith(IslandPrefix)
                    && int.TryParse(chosen.Substring(IslandPrefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id)
                    && islands.FirstOrDefault(i => i.Id == id) is IslandInfo island) {
                    return new Target(island);
                }
                if (chosen.StartsWith(AnchorPrefix) && anchors.FirstOrDefault(a => AnchorPrefix + a.Key == chosen) is AnchorInfo anchor) {
                    return new Target(anchor);
                }
            }
            if (islands.Count > 0) { return new Target(islands[0]); }
            return anchors.Count > 0 ? new Target(anchors[0]) : null;
        }

        internal static void Select(Player player, Target target) {
            player.m_customData[TargetKey] = target.Id;
        }

        internal static string Label(Target target) {
            return target.Island != null
                ? Localization.instance.Localize("$eh_rune_target_island", IslandMonument.BiomeName(target.Island.Biome))
                : target.Anchor.Name;
        }

        // How far away an anchor is, for the list. Only in the main world: from an island, beyond its edge, the
        // distance means nothing.
        private static string Distance(Player player, AnchorInfo anchor) {
            Vector3 here = player.transform.position;
            if (IslandLayout.IsInIslandSlot(here)) { return null; }
            float meters = Utils.DistanceXZ(here, anchor.Position);
            return meters >= 1000f
                ? (meters / 1000f).ToString("0.0", CultureInfo.InvariantCulture) + " km"
                : Mathf.RoundToInt(meters).ToString(CultureInfo.InvariantCulture) + " m";
        }

        // Alt Use: the list of the player's islands and anchors. With only one place there is nothing to choose, so
        // it says where the rune goes instead.
        internal static void Choose(Player player) {
            List<IslandInfo> islands = Islands(player);
            List<AnchorInfo> anchors = Anchors();
            Target current = Resolve(player);
            if (current == null) {
                player.Message(MessageHud.MessageType.Center, "$eh_rune_msg_no_island");
                return;
            }
            if (islands.Count + anchors.Count == 1) {
                Select(player, current);
                player.Message(MessageHud.MessageType.Center, Localization.instance.Localize("$eh_rune_msg_target", Label(current)));
                return;
            }
            Localization l = Localization.instance;
            Dictionary<string, Target> byLabel = new Dictionary<string, Target>();
            List<string> islandRows = islands.Select(i => Row(new Target(i), null)).ToList();
            List<string> anchorRows = anchors.Select(a => Row(new Target(a), Distance(player, a))).ToList();

            string Row(Target target, string distance) {
                string label = Label(target);
                if (distance != null) { label = l.Localize("$eh_rune_target_distance", label, distance); }
                if (target.SameAs(current)) { label = l.Localize("$eh_rune_target_current", label); }
                // Two anchors can share a rune and a biome.
                string unique = label;
                for (int n = 2; byLabel.ContainsKey(unique); n++) { unique = $"{label} #{n}"; }
                byLabel[unique] = target;
                return unique;
            }

            List<ConfigUIPicker.Section> sections = new List<ConfigUIPicker.Section>() {
                new ConfigUIPicker.Section(l.Localize("$eh_rune_section_islands"), islandRows),
                new ConfigUIPicker.Section(l.Localize("$eh_rune_section_anchors"), anchorRows),
            };
            ConfigUIPicker.ShowPicker(l.Localize("$eh_rune_pick_title"), sections, picked => {
                if (Player.m_localPlayer == null || byLabel.TryGetValue(picked, out Target target) == false) { return; }
                Select(Player.m_localPlayer, target);
                Player.m_localPlayer.Message(MessageHud.MessageType.Center, l.Localize("$eh_rune_msg_target", Label(target)));
            });
        }
    }
}
