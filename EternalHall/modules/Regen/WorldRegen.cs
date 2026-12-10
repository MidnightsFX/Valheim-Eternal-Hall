using BepInEx;
using EternalHall.modules.Islands;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace EternalHall.modules.Regen {
    // Replacing the main world with a new seed while keeping the islands.
    //
    // A regeneration is scheduled while the server runs and applied the next time the world loads.
    // Clients only learn the seed when they connect, and the server's own terrain, biome map and
    // location list are all built from it at load, so a restart is the only point where every machine
    // agrees on the new world. On that load:
    //
    //   1. Before the world generator starts: back up the save and swap in the new seed.
    //   2. After the save is read: remember the trophies on the boss stones, then destroy every object
    //      outside an island slot and forget the main world's zones and locations. Vanilla then
    //      generates locations for the new seed as it would for a fresh world.
    //   3. Once the new Sacrificial Stones exist: hang the trophies back up, and bring preserved
    //      tombstones next to them.
    internal static class WorldRegen {
        private static bool regenerating;

        internal static string BackupFolder => Path.Combine(Paths.ConfigPath, ValConfig.cfgFolder, "Backups");

        internal static bool Schedule(string seed, string requestedBy, out string message) {
            IslandRegistryData data = IslandRegistry.Data;
            if (data == null) {
                message = "No world is loaded on this server.";
                return false;
            }
            if (string.IsNullOrWhiteSpace(seed) || string.Equals(seed, "random", StringComparison.OrdinalIgnoreCase)) {
                seed = World.GenerateSeed();
            }
            data.PendingRegen = new PendingRegen() {
                Seed = seed.Trim(),
                RequestedBy = requestedBy ?? "",
                RequestedUtcTicks = DateTime.UtcNow.Ticks,
            };
            IslandRegistry.ServerSave();
            IslandRegistry.PublishLocal();
            ZNet.instance.Save(true);
            MessageHud.instance?.MessageAll(MessageHud.MessageType.Center,
                Localization.instance.Localize("$eh_msg_regen_scheduled"));
            Logger.LogWarning($"World regeneration to seed '{seed}' scheduled by {requestedBy}. It applies on the next world load.");

            if (ValConfig.ShutdownAfterRegenRequest.Value && ZNet.instance.IsDedicated()) {
                message = $"Regeneration to seed '{seed}' scheduled. The server is shutting down to apply it.";
                Logger.LogWarning("Shutting down to apply the world regeneration.");
                Application.Quit();
            } else {
                message = $"Regeneration to seed '{seed}' scheduled. Restart the server (or reload the world) to apply it.";
            }
            return true;
        }

        internal static bool Cancel(out string message) {
            IslandRegistryData data = IslandRegistry.Data;
            if (data?.PendingRegen == null) {
                message = "No regeneration is scheduled.";
                return false;
            }
            data.PendingRegen = null;
            IslandRegistry.ServerSave();
            IslandRegistry.PublishLocal();
            message = "Scheduled regeneration cancelled.";
            return true;
        }

        // Step 1. Runs before WorldGenerator.Initialize.
        internal static void ApplySeedChange(World world) {
            IslandRegistryData data = IslandRegistry.Data;
            if (data?.PendingRegen == null || world == null) { return; }
            regenerating = true;

            if (ValConfig.BackupBeforeRegen.Value) { Backup(world); }
            SetSeed(world, data.PendingRegen.Seed);
        }

        private static void SetSeed(World world, string seed) {
            string oldSeed = world.m_seedName;
            world.m_seedName = seed;
            world.m_seed = world.m_seedName == "" ? 0 : world.m_seedName.GetStableHashCode();
            IslandRegistry.Data.WorldGeneration++;
            Logger.LogWarning($"Regenerating world '{world.m_name}': seed '{oldSeed}' -> '{world.m_seedName}' (generation {IslandRegistry.Data.WorldGeneration}).");
        }

        // Step 2. Runs after the world save has been read, before locations are generated.
        internal static void WipeMainWorld() {
            if (regenerating == false) { return; }
            ClearMainWorld();
            RegenAPIReceiver.RaiseWorldRegenerated(IslandRegistry.Data.WorldGeneration, ZNet.World?.m_seedName ?? IslandRegistry.Data.PendingRegen?.Seed);
        }

        // Destroys every object outside the island slots and forgets the main world's zones and locations,
        // keeping what carries over: the trophies on the boss stones (hung again later), tombstones (moved
        // later) and players' own characters. Runs as the world loads, before anyone has joined.
        private static void ClearMainWorld() {
            IslandRegistryData data = IslandRegistry.Data;
            ZDOMan zdoMan = ZDOMan.instance;
            ZoneSystem zoneSystem = ZoneSystem.instance;

            int tombstoneHash = "Player_tombstone".GetStableHashCode();
            int playerHash = "Player".GetStableHashCode();
            bool keepTombstones = ValConfig.PreserveTombstonesOnRegen.Value;
            data.PendingTrophies.Clear();
            data.PendingTombstones.Clear();

            List<ZDO> doomed = new List<ZDO>();
            int mapsCleared = 0;
            foreach (ZDO zdo in zdoMan.m_objectsByID.Values) {
                int prefab = zdo.GetPrefab();
                if (IslandLayout.IsInIslandSlot(zdo.GetPosition())) {
                    if (ForgetSharedMap(zdo)) { mapsCleared++; }
                    continue;
                }
                if (prefab == playerHash) { continue; }
                BossIslands.BossIsland boss = BossIslands.ByStoneHash(prefab);
                if (boss != null && zdo.GetInt(ZDOVars.s_item) != 0) {
                    data.PendingTrophies.Add(new TrophyRecord() {
                        StonePrefab = boss.StonePrefab,
                        ItemHash = zdo.GetInt(ZDOVars.s_item),
                        Variant = zdo.GetInt(ZDOVars.s_variant),
                        Quality = zdo.GetInt(ZDOVars.s_quality, 1),
                    });
                }
                if (keepTombstones && prefab == tombstoneHash) {
                    data.PendingTombstones.Add($"{zdo.m_uid.UserID}:{zdo.m_uid.ID}");
                    continue;
                }
                doomed.Add(zdo);
            }
            foreach (ZDO zdo in doomed) {
                zdoMan.HandleDestroyedZDO(zdo.m_uid);
            }

            int zonesBefore = zoneSystem.m_generatedZones.Count;
            zoneSystem.m_generatedZones.RemoveWhere(zone => IslandLayout.IsInIslandSlot(ZoneSystem.GetZonePos(zone)) == false);

            List<ZoneSystem.LocationInstance> keep = zoneSystem.m_locationInstances.Values
                .Where(l => IslandLayout.IsInIslandSlot(l.m_position))
                .ToList();
            zoneSystem.m_locationInstances.Clear();
            zoneSystem.m_locationIDCache.Clear();
            zoneSystem.m_locationGroupCache.Clear();
            zoneSystem.m_locationMaxGroupCache.Clear();
            foreach (ZoneSystem.LocationInstance instance in keep) {
                zoneSystem.RegisterLocation(instance.m_location, instance.m_position, instance.m_placed);
            }
            zoneSystem.m_locationsGenerated = false;

            if (ValConfig.ResetGlobalKeysOnRegen.Value) {
                zoneSystem.ResetGlobalKeys();
            }

            // The stones are about to stand somewhere else. Until the new ones are seen, monuments send
            // players to the Sacrificial Stones' map icon instead of to empty ground.
            data.BossStones.Clear();
            IslandRegistry.PublishLocal();

            Logger.LogWarning($"Main world cleared: {doomed.Count} objects destroyed, {zonesBefore - zoneSystem.m_generatedZones.Count} zones " +
                $"reset, {data.PendingTrophies.Count} trophies and {data.PendingTombstones.Count} tombstones kept for the new world, " +
                $"{mapsCleared} island cartography tables cleared.");
        }

        private static readonly int MapTableHash = "piece_cartographytable".GetStableHashCode();

        // A cartography table keeps the explored map of the whole world, so one on an island would hand out
        // the old world's map. Forgetting it costs the island's own part too, which a short walk restores.
        private static bool ForgetSharedMap(ZDO zdo) {
            if (zdo.GetPrefab() != MapTableHash || zdo.GetByteArray(ZDOVars.s_data) == null) { return false; }
            zdo.RemoveByteArray(ZDOVars.s_data);
            zdo.IncreaseDataRevision();
            return true;
        }

        // The regeneration only counts as done once the wiped world has been saved; the world save writes
        // the .db and the .fwl (with the new seed) together. Until then the pending request stays in the
        // sidecar, so a crash before that first save simply regenerates again on the next load.
        internal static void OnWorldSaved() {
            if (regenerating == false || IslandRegistry.Data == null) { return; }
            regenerating = false;
            IslandRegistry.Data.PendingRegen = null;
            IslandRegistry.PublishLocal();
            Logger.LogWarning("World regeneration complete and saved.");
        }

        internal static void Reset() {
            regenerating = false;
        }

        internal static void Backup(World world) {
            string target = Path.Combine(BackupFolder, $"{world.m_name}_{DateTime.Now:yyyyMMdd_HHmmss}");
            try {
                Directory.CreateDirectory(target);
                foreach (string path in world.GetSavePaths()) {
                    CopyPath(path, target);
                }
                string sidecar = IslandRegistry.SidecarPathFor(world);
                CopyPath(sidecar, target);
                // Fwl files sit beside the db in older saves and inside the folder in chunked ones.
                CopyPath(Path.ChangeExtension(world.GetDBPath(), ".fwl"), target);
                Logger.LogWarning($"Backed up '{world.m_name}' to {target} before regenerating.");
            } catch (Exception e) {
                Logger.LogError($"Backing up '{world.m_name}' before regenerating failed: {e.Message}");
            }
        }

        private static void CopyPath(string source, string targetFolder) {
            string trimmed = source.TrimEnd('/', '\\');
            if (File.Exists(trimmed)) {
                File.Copy(trimmed, Path.Combine(targetFolder, Path.GetFileName(trimmed)), true);
            } else if (Directory.Exists(trimmed)) {
                string folder = Path.Combine(targetFolder, Path.GetFileName(trimmed));
                foreach (string file in Directory.GetFiles(trimmed, "*", SearchOption.AllDirectories)) {
                    string relative = file.Substring(trimmed.Length).TrimStart('/', '\\');
                    string destination = Path.Combine(folder, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(destination));
                    File.Copy(file, destination, true);
                }
            }
        }

        // Re-links the Sacrificial Stones on the server once they generate. Called periodically, and cheap: it only
        // looks at the zones around them.
        internal static void TickTemple() {
            ZoneSystem zoneSystem = ZoneSystem.instance;
            IslandRegistryData data = IslandRegistry.Data;
            if (zoneSystem == null || data == null || Game.instance == null) { return; }
            if (zoneSystem.FindClosestLocation(Game.instance.m_StartLocation, Vector3.zero, out ZoneSystem.LocationInstance temple) == false) {
                return;
            }

            if (data.PendingTombstones.Count > 0) { RelocateTombstones(temple.m_position); }
            if (temple.m_placed == false) { return; }

            bool changed = false;
            Vector2s center = ZoneSystem.GetZone(temple.m_position);
            for (int dx = -1; dx <= 1; dx++) {
                for (int dz = -1; dz <= 1; dz++) {
                    ZoneSystem.SectorIndex index = ZoneSystem.SectorToIndex(new Vector2s(center.x + dx, center.y + dz));
                    List<ZDO> objects = ZDOMan.instance.m_objectsBySector[index.Sector];
                    if (objects == null) { continue; }
                    foreach (ZDO zdo in objects) {
                        BossIslands.BossIsland boss = BossIslands.ByStoneHash(zdo.GetPrefab());
                        if (boss == null) { continue; }
                        Vector3 position = zdo.GetPosition();
                        if (data.BossStones.TryGetValue(boss.StonePrefab, out float[] known) == false
                            || new Vector3(known[0], known[1], known[2]) != position) {
                            data.BossStones[boss.StonePrefab] = new[] { position.x, position.y, position.z };
                            changed = true;
                        }
                        changed |= RestoreTrophy(boss, zdo);
                    }
                }
            }
            if (changed) {
                IslandRegistry.PublishLocal();
                IslandRegistry.ServerSave();
            }
        }

        private static bool RestoreTrophy(BossIslands.BossIsland boss, ZDO stone) {
            List<TrophyRecord> pending = IslandRegistry.Data.PendingTrophies;
            TrophyRecord trophy = pending.FirstOrDefault(t => t.StonePrefab == boss.StonePrefab);
            if (trophy == null) { return false; }
            pending.Remove(trophy);
            if (stone.GetInt(ZDOVars.s_item) != 0) { return true; }
            if (stone.HasOwner() == false) { stone.SetOwner(ZDOMan.GetSessionID()); }
            stone.Set(ZDOVars.s_item, trophy.ItemHash);
            stone.Set(ZDOVars.s_variant, trophy.Variant);
            stone.Set(ZDOVars.s_quality, trophy.Quality);
            Logger.LogInfo($"Re-hung the trophy on {boss.StonePrefab} after regeneration.");
            return true;
        }

        private static void RelocateTombstones(Vector3 templePosition) {
            List<string> pending = IslandRegistry.Data.PendingTombstones;
            int slot = 0;
            foreach (string key in pending) {
                string[] parts = key.Split(':');
                if (parts.Length != 2 || long.TryParse(parts[0], out long user) == false || uint.TryParse(parts[1], out uint id) == false) { continue; }
                ZDO zdo = ZDOMan.instance.GetZDO(new ZDOID(user, id));
                if (zdo == null) { continue; }
                // A ring outside the stone circle.
                float angle = slot++ * 0.7f;
                float radius = 22f + slot * 0.6f;
                Vector3 position = templePosition + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
                position.y = WorldGenerator.instance.GetHeight(position.x, position.z) + 1f;
                if (zdo.HasOwner() == false) { zdo.SetOwner(ZDOMan.GetSessionID()); }
                zdo.SetPosition(position);
            }
            Logger.LogInfo($"Moved {slot} preserved tombstones next to the Sacrificial Stones.");
            pending.Clear();
            IslandRegistry.ServerSave();
        }
    }
}
