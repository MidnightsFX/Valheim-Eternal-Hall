using EternalHall.modules.Islands;
using EternalHall.modules.Regen;
using System.Collections.Generic;
using System.Linq;

#pragma warning disable IDE0130
namespace EternalHall {
#pragma warning restore IDE0130

    internal static partial class TerminalManager {
        // Called from Init(). Add your own Register*() calls here.
        private static void RegisterCommands() {
            RegisterHelpCommand();
            RegisterIslandCommands();
            RegisterRegenCommands();
        }

        private static void RegisterIslandCommands() {
            _ = new ModCommand($"{CommandPrefix}-islands",
                "Lists every island in this world with its owner, biome and position.",
                ListIslands, "islands",
                serverAuthoritative: true, requiresAdmin: true);

            // Runs on the client: the teleport has to happen there. The server still checks the caller
            // is an admin before answering.
            _ = new ModCommand($"{CommandPrefix}-island-goto",
                "Format: [boss or biome] [optional: owner name] Travels to that player's island, or to your own (creating it) when no owner is given.",
                GotoIsland, "islands", BossOptions,
                requiresAdmin: true);
        }

        private static void RegisterRegenCommands() {
            _ = new ModCommand($"{CommandPrefix}-regen",
                "Format: [seed or 'random'] confirm | cancel | status. Schedules a new main world on the next world load. Islands, players and boss trophies carry over; main world builds do not.",
                Regen, "world", RegenOptions,
                serverAuthoritative: true, requiresAdmin: true);
        }

        private static List<string> BossOptions(string[] input) {
            if (input.Length > 2) { return new List<string>(); }
            return BossIslands.All.Select(b => b.Boss).ToList();
        }

        private static List<string> RegenOptions(string[] input) {
            if (input.Length == 2) { return new List<string>() { "random", "cancel", "status" }; }
            if (input.Length == 3 && input[1] != "cancel" && input[1] != "status") { return new List<string>() { "confirm" }; }
            return new List<string>();
        }

        private static void ListIslands(ModCommandArgs args) {
            IslandSnapshot snapshot = IslandLayout.Current;
            args.Output.Info($"{snapshot.All.Count} islands, {IslandRegistry.FreeSlotCount()} free slots, world generation {snapshot.WorldGeneration}.");
            foreach (IslandInfo island in snapshot.All.OrderBy(i => i.OwnerName).ThenBy(i => i.Biome)) {
                string key = island.OwnerKey.Length > 0 ? $" [{island.OwnerKey}]" : "";
                args.Output.Detail($"  #{island.Id,-4} {island.Biome,-12} {island.OwnerName,-20} at {island.Center.x:0}, {island.Center.y:0}{key}");
            }
        }

        private static void GotoIsland(ModCommandArgs args) {
            if (args.Length < 1 || BossIslands.Find(args.Args[0]) == null) {
                args.Output.Error($"Usage: {CommandPrefix}-island-goto [{string.Join("|", BossIslands.All.Select(b => b.Boss))}] [optional: owner name]");
                return;
            }
            IslandNetwork.RequestAdminIsland(args.Args[0], args.Args.GetStringFrom(1, ""));
        }

        private static void Regen(ModCommandArgs args) {
            string first = args.Args.GetString(0, "status");
            if (first == "status") {
                PendingRegen pending = IslandRegistry.Data?.PendingRegen;
                args.Output.Info($"Current seed: {ZNet.m_world?.m_seedName}. World generation {IslandRegistry.Data?.WorldGeneration ?? 0}.");
                args.Output.Detail(pending == null
                    ? "No regeneration is scheduled."
                    : $"Regeneration to seed '{pending.Seed}' scheduled by {pending.RequestedBy}; applies on the next world load.");
                return;
            }
            if (first == "cancel") {
                bool cancelled = WorldRegen.Cancel(out string cancelMessage);
                if (cancelled) { args.Output.Info(cancelMessage); } else { args.Output.Warning(cancelMessage); }
                return;
            }
            if (args.Has("confirm") == false) {
                args.Output.Warning($"This replaces the main world, destroying every structure outside the islands. " +
                    $"Run '{CommandPrefix}-regen {first} confirm' to schedule it.");
                return;
            }
            string requester = args.HasCenter ? $"an admin at {args.Center.x:0},{args.Center.z:0}" : "the server console";
            bool ok = WorldRegen.Schedule(first, requester, out string message);
            if (ok) { args.Output.Warning(message); } else { args.Output.Error(message); }
        }
    }
}
