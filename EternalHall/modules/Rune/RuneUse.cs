using EternalHall.modules.Anchors;
using EternalHall.modules.Islands;
using HarmonyLib;
using System;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace EternalHall.modules.Rune {
    // Using a Rune of Returning, on the player's own machine.
    //
    //   Use       a dormant rune pulls its bearer to their chosen island or anchor (RuneTargets) and remembers
    //             where they were: the rune now glows. A glowing rune pulls them back there and goes dark, and
    //             that round trip brings Transference Sickness, during which no rune answers them.
    //   Alt Use   (Use with the Alt Place key held, as vanilla's building does) chooses the island or anchor.
    //
    // The pull is a short countdown (Activation Seconds) shown as the Returning status effect. Any damage taken
    // meanwhile breaks it. The way back belongs to the rune, kept in its item data, so it is saved with it wherever
    // it goes; a way back into a main world that has since been regenerated is forgotten.
    //
    // Everything is client side: the trip is the player's own teleport, and the item and the character are the
    // player's own data. The server's part is only the synced settings.
    internal static class RuneUse {
        private const string ReturnKey = "EH_RuneReturn";
        private const string WorldKey = "EH_RuneWorld";
        private const string GenerationKey = "EH_RuneGeneration";
        private const string SickUntilKey = "EH_RuneSickUntil";

        // Arrivals at an anchor land this far south of the stone, facing it, and those already this close are there.
        private const float AnchorArrivalOffset = 3.5f;
        private const float AnchorNearby = 20f;

        private sealed class Pull {
            internal ItemDrop.ItemData Item;
            internal bool Returning;
            internal RuneTargets.Target Destination;
            internal Vector3 Target;
            internal Vector3 Origin;
            internal float EndsAt;
        }

        private static Pull pull;

        internal static bool IsCharged(ItemDrop.ItemData item) {
            return item.m_customData.ContainsKey(ReturnKey);
        }

        private static bool TryGetReturn(ItemDrop.ItemData item, out Vector3 point) {
            point = Vector3.zero;
            if (item.m_customData.TryGetValue(ReturnKey, out string text) == false) { return false; }
            string[] parts = text.Split(',');
            if (parts.Length != 3) { return false; }
            bool ok = float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out point.x)
                & float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out point.y)
                & float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out point.z);
            return ok;
        }

        // The way back leads into a world that no longer exists: another world, or the main world before it was
        // regenerated. Islands never change, so a way back to an island is never stale.
        private static bool IsStale(ItemDrop.ItemData item) {
            if (TryGetReturn(item, out Vector3 point) == false) { return true; }
            if (ZNet.World != null && item.m_customData.TryGetValue(WorldKey, out string world) && world != ZNet.World.m_uid.ToString(CultureInfo.InvariantCulture)) { return true; }
            if (IslandLayout.IsInIslandSlot(point)) { return false; }
            return item.m_customData.TryGetValue(GenerationKey, out string generation)
                && generation != IslandLayout.Current.WorldGeneration.ToString(CultureInfo.InvariantCulture);
        }

        private static void Charge(Player player, ItemDrop.ItemData item, Vector3 origin) {
            item.m_customData[ReturnKey] = string.Join(",", origin.x.ToString("R", CultureInfo.InvariantCulture),
                origin.y.ToString("R", CultureInfo.InvariantCulture), origin.z.ToString("R", CultureInfo.InvariantCulture));
            item.m_customData[WorldKey] = ZNet.World != null ? ZNet.World.m_uid.ToString(CultureInfo.InvariantCulture) : "";
            item.m_customData[GenerationKey] = IslandLayout.Current.WorldGeneration.ToString(CultureInfo.InvariantCulture);
            item.m_variant = 1;
            player.GetInventory().Changed();
        }

        private static void Discharge(Player player, ItemDrop.ItemData item) {
            item.m_customData.Remove(ReturnKey);
            item.m_customData.Remove(WorldKey);
            item.m_customData.Remove(GenerationKey);
            item.m_variant = 0;
            player?.GetInventory().Changed();
        }

        // Runes the local player carries whose way back has gone with a regenerated main world go dark. Runes left in
        // chests find out when they are next used.
        internal static void ForgetStaleReturns() {
            Player player = Player.m_localPlayer;
            if (player == null) { return; }
            foreach (ItemDrop.ItemData item in player.GetInventory().GetAllItems()) {
                if (RuneItem.IsRune(item) && IsCharged(item) && IsStale(item)) {
                    Discharge(player, item);
                    Logger.LogInfo("A Rune of Returning forgot its way back: the place is gone.");
                }
            }
        }

        // Seconds of sickness left. Kept in the character's data as world time, because status effects are not saved
        // with a character and logging out would otherwise cure it.
        internal static float SicknessLeft(Player player) {
            if (player == null || ZNet.instance == null || player.m_customData.TryGetValue(SickUntilKey, out string text) == false) { return 0f; }
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double until) == false) { return 0f; }
            double left = until - ZNet.instance.GetTimeSeconds();
            // Another world's clock can be far behind; never more than one sickness's length.
            return (float)Math.Max(0, Math.Min(left, ValConfig.RuneSicknessSeconds.Value));
        }

        private static void MakeSick(Player player) {
            if (ValConfig.RuneSickness.Value == false) { return; }
            float seconds = ValConfig.RuneSicknessSeconds.Value;
            player.m_customData[SickUntilKey] = (ZNet.instance.GetTimeSeconds() + seconds).ToString("R", CultureInfo.InvariantCulture);
            ShowSickness(player, seconds);
        }

        private static void ShowSickness(Player player, float seconds) {
            StatusEffect effect = player.GetSEMan().AddStatusEffect(RuneItem.SicknessHash, resetTime: true);
            if (effect != null) { effect.m_ttl = seconds; }
        }

        internal static void Use(Player player, ItemDrop.ItemData item, bool alt) {
            if (RuneItem.Enabled == false) {
                player.Message(MessageHud.MessageType.Center, "$eh_rune_msg_disabled");
                return;
            }
            if (alt) {
                RuneTargets.Choose(player);
                return;
            }
            if (pull != null) {
                player.Message(MessageHud.MessageType.Center, "$eh_rune_msg_pulling");
                return;
            }
            float sick = SicknessLeft(player);
            if (sick > 0f) {
                player.Message(MessageHud.MessageType.Center, Localization.instance.Localize("$eh_rune_msg_sick", FormatTime(sick)));
                return;
            }
            if (IsCharged(item) && IsStale(item)) {
                Discharge(player, item);
                player.Message(MessageHud.MessageType.Center, "$eh_rune_msg_place_gone");
                return;
            }

            Pull next = new Pull() { Item = item, Origin = player.transform.position };
            if (IsCharged(item)) {
                TryGetReturn(item, out next.Target);
                next.Returning = true;
            } else {
                next.Destination = RuneTargets.Resolve(player);
                if (next.Destination == null) {
                    player.Message(MessageHud.MessageType.Center, "$eh_rune_msg_no_island");
                    return;
                }
                Vector3 here = player.transform.position;
                if (next.Destination.Island is IslandInfo island) {
                    if (IslandLayout.TryGetIsland(here.x, here.z, out IslandInfo on) && on.Id == island.Id) {
                        player.Message(MessageHud.MessageType.Center, "$eh_rune_msg_already_there");
                        return;
                    }
                    next.Target = IslandTravel.ArrivalPoint(island);
                } else {
                    AnchorInfo anchor = next.Destination.Anchor;
                    if (IslandLayout.IsInIslandSlot(here) == false && Utils.DistanceXZ(here, anchor.Position) < AnchorNearby) {
                        player.Message(MessageHud.MessageType.Center, "$eh_rune_msg_already_there");
                        return;
                    }
                    next.Target = AnchorArrivalPoint(anchor);
                }
            }
            if (MayCarry(player) == false) {
                player.Message(MessageHud.MessageType.Center, "$msg_noteleport");
                return;
            }

            float seconds = ValConfig.RuneActivationSeconds.Value;
            next.EndsAt = Time.time + seconds;
            pull = next;
            if (seconds <= 0f) {
                Complete(player);
                return;
            }
            StatusEffect effect = player.GetSEMan().AddStatusEffect(RuneItem.ReturningHash, resetTime: true);
            if (effect != null) { effect.m_ttl = seconds; }
            player.Message(MessageHud.MessageType.Center, next.Returning ? "$eh_rune_msg_pull_back" : "$eh_rune_msg_pull");
        }

        // Beside the stone, on the ground as the world generated it, so the zone need not be loaded to know.
        private static Vector3 AnchorArrivalPoint(AnchorInfo anchor) {
            Vector3 point = anchor.Position + new Vector3(0f, 0f, -AnchorArrivalOffset);
            float ground = WorldGenerator.instance != null ? WorldGenerator.instance.GetHeight(point.x, point.z) : anchor.Position.y;
            point.y = Mathf.Max(ground, anchor.Position.y - 2f) + 1f;
            return point;
        }

        private static bool MayCarry(Player player) {
            return ValConfig.RuneItemRules.Value != ValConfig.RuneRulePortal || player.IsTeleportable(allowAllItems: false);
        }

        // Every frame for the local player.
        internal static void Tick(Player player) {
            if (pull == null) { return; }
            if (player.IsDead()) {
                Cancel(player, null);
                return;
            }
            if (player.GetInventory().ContainsItem(pull.Item) == false) {
                Cancel(player, "$eh_rune_msg_broken");
                return;
            }
            if (Time.time >= pull.EndsAt) { Complete(player); }
        }

        internal static void OnDamaged(Player player) {
            if (pull != null) { Cancel(player, "$eh_rune_msg_broken"); }
        }

        internal static void Cancel(Player player, string message) {
            if (pull == null) { return; }
            pull = null;
            player.GetSEMan().RemoveStatusEffect(RuneItem.ReturningHash, quiet: true);
            if (message != null) { player.Message(MessageHud.MessageType.Center, message); }
        }

        private static void Complete(Player player) {
            Pull done = pull;
            pull = null;
            player.GetSEMan().RemoveStatusEffect(RuneItem.ReturningHash, quiet: true);
            // Picked up during the pull.
            if (MayCarry(player) == false) {
                player.Message(MessageHud.MessageType.Center, "$msg_noteleport");
                return;
            }
            if (done.Returning) {
                Quaternion facing = player.transform.rotation;
                if (player.TeleportTo(done.Target + Vector3.up * 0.3f, facing, distantTeleport: true) == false) {
                    player.Message(MessageHud.MessageType.Center, "$eh_rune_msg_broken");
                    return;
                }
                player.Message(MessageHud.MessageType.Center, "$eh_rune_msg_returned");
                Discharge(player, done.Item);
                MakeSick(player);
                Logger.LogInfo($"Rune of Returning: {player.GetPlayerName()} returned to {done.Target}.");
                return;
            }
            if (done.Destination.Anchor != null) {
                GoToAnchor(player, done);
                return;
            }
            IslandInfo island = IslandLayout.Current.All.FirstOrDefault(i => i.Id == done.Destination.Island.Id);
            if (island == null) {
                player.Message(MessageHud.MessageType.Center, "$eh_msg_island_unavailable");
                return;
            }
            if (IslandTravel.GoToIsland(player, IslandTravel.ArrivalPoint(island), "$eh_rune_msg_arrived") == false) {
                player.Message(MessageHud.MessageType.Center, "$eh_rune_msg_broken");
                return;
            }
            Charge(player, done.Item, done.Origin);
            Logger.LogInfo($"Rune of Returning: {player.GetPlayerName()} went to island #{island.Id} ({island.Biome}) from {done.Origin}.");
        }

        private static void GoToAnchor(Player player, Pull done) {
            // Gone with a regenerated world, or anchors turned off, during the pull.
            AnchorInfo anchor = RuneTargets.Anchors().FirstOrDefault(a => a.Key == done.Destination.Anchor.Key);
            if (anchor == null) {
                player.Message(MessageHud.MessageType.Center, "$eh_rune_msg_place_gone");
                return;
            }
            Vector3 look = anchor.Position - done.Target;
            look.y = 0f;
            Quaternion facing = look.sqrMagnitude > 0.01f ? Quaternion.LookRotation(look) : player.transform.rotation;
            if (player.TeleportTo(done.Target, facing, distantTeleport: true) == false) {
                player.Message(MessageHud.MessageType.Center, "$eh_rune_msg_broken");
                return;
            }
            player.Message(MessageHud.MessageType.Center, Localization.instance.Localize("$eh_rune_msg_arrived_anchor", anchor.Name));
            Charge(player, done.Item, done.Origin);
            Logger.LogInfo($"Rune of Returning: {player.GetPlayerName()} went to the anchor at {anchor.Key} from {done.Origin}.");
        }

        internal static string FormatTime(float seconds) {
            int total = Mathf.CeilToInt(seconds);
            return total >= 60 ? $"{total / 60}m {total % 60:00}s" : $"{total}s";
        }

        internal static string Tooltip(ItemDrop.ItemData item, bool crafting) {
            Player player = Player.m_localPlayer;
            if (crafting || player == null) { return ""; }
            Localization l = Localization.instance;
            string text;
            if (RuneItem.Enabled == false) {
                text = l.Localize("$eh_rune_msg_disabled");
            } else if (IsCharged(item) && IsStale(item) == false) {
                text = l.Localize("$eh_rune_tip_charged");
            } else {
                RuneTargets.Target target = RuneTargets.Resolve(player);
                text = target == null ? l.Localize("$eh_rune_msg_no_island") : l.Localize("$eh_rune_tip_target", RuneTargets.Label(target));
            }
            float sick = SicknessLeft(player);
            if (sick > 0f) { text += "\n" + l.Localize("$eh_rune_tip_sick", FormatTime(sick)); }
            return "\n\n<color=orange>" + text + "</color>";
        }

        [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.UseItem))]
        private static class Humanoid_UseItem_Patch {
            private static bool Prefix(Humanoid __instance, Inventory inventory, ItemDrop.ItemData item, bool fromInventoryGui) {
                if (item == null || __instance != Player.m_localPlayer || RuneItem.IsRune(item) == false) { return true; }
                Player player = (Player)__instance;
                // Only a rune the player carries: one used from a chest would stay behind with the way back.
                if (inventory != null && inventory != player.GetInventory()) {
                    player.Message(MessageHud.MessageType.Center, "$eh_rune_msg_carry");
                    return false;
                }
                if (player.GetInventory().ContainsItem(item) == false) { return false; }
                // From the hotbar, whatever the player looks at gets the first say, as vanilla gives it.
                if (fromInventoryGui == false) {
                    GameObject hover = player.GetHoverObject();
                    Interactable interactable = hover != null && hover.GetComponentInParent<Hoverable>() != null ? hover.GetComponentInParent<Interactable>() : null;
                    if (interactable != null && interactable.UseItem(player, item)) {
                        player.DoInteractAnimation(hover);
                        return false;
                    }
                }
                bool alt = ZInput.IsNonClassicFunctionality() && ZInput.IsGamepadActive()
                    ? ZInput.GetButton("JoyAltKeys")
                    : ZInput.GetButton("AltPlace") || ZInput.GetButton("JoyAltPlace");
                Use(player, item, alt);
                return false;
            }
        }

        [HarmonyPatch(typeof(Player), "Update")]
        private static class Player_Update_Patch {
            private static void Postfix(Player __instance) {
                if (__instance == Player.m_localPlayer) { Tick(__instance); }
            }
        }

        [HarmonyPatch(typeof(Character), nameof(Character.ApplyDamage))]
        private static class Character_ApplyDamage_Patch {
            private static void Postfix(Character __instance, HitData hit) {
                if (pull != null && __instance == Player.m_localPlayer && hit != null && hit.GetTotalDamage() > 0f) {
                    OnDamaged((Player)__instance);
                }
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.OnSpawned))]
        private static class Player_OnSpawned_Patch {
            private static void Postfix(Player __instance) {
                if (__instance != Player.m_localPlayer) { return; }
                pull = null;
                ForgetStaleReturns();
                float sick = SicknessLeft(__instance);
                if (sick > 0f) { ShowSickness(__instance, sick); }
            }
        }

        [HarmonyPatch(typeof(ItemDrop.ItemData), nameof(ItemDrop.ItemData.GetTooltip),
            new[] { typeof(ItemDrop.ItemData), typeof(int), typeof(bool), typeof(float), typeof(int), typeof(bool) })]
        private static class ItemData_GetTooltip_Patch {
            private static void Postfix(ItemDrop.ItemData item, bool crafting, ref string __result) {
                if (RuneItem.IsRune(item)) { __result += Tooltip(item, crafting); }
            }
        }
    }
}
