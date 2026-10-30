using BepInEx;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace EternalHall.modules.Islands {
    // The authoritative list of islands for the loaded world.
    //
    // The server owns the data and saves it in a sidecar file beside the world. Every machine, server
    // included, generates island terrain from an IslandSnapshot built from that data: the server builds
    // its own, and clients build theirs from the copy IslandNetwork sends them.
    internal static class IslandRegistry {
        internal const string SidecarExtension = ".eternalhall.yaml";

        // Server only. Null on clients and when no world is loaded.
        internal static IslandRegistryData Data;
        private static string sidecarPath;

        // Clients: whether the server's registry has arrived this session. The server always has one.
        internal static bool HasSnapshot;

        private static List<Vector2Int> candidateSlots;
        private static int candidateSlotSize;

        internal static bool IsServer => ZNet.instance != null && ZNet.instance.IsServer();

        // ---------------------------------------------------------------------------------------
        // Loading and saving (server)
        // ---------------------------------------------------------------------------------------

        internal static string SidecarPathFor(World world) {
            string folder;
            if (world.m_fileSource == FileHelpers.FileSource.Local) {
                folder = SaveSystem.GetWorldsSaveRootPath(FileHelpers.FileSource.Local);
            } else {
                // Cloud saves cannot carry an extra file; keep it with the mod instead.
                folder = Path.Combine(Paths.ConfigPath, ValConfig.cfgFolder, "SavedData");
            }
            return Path.Combine(folder, world.m_name + SidecarExtension);
        }

        internal static void ServerLoad(World world) {
            sidecarPath = SidecarPathFor(world);
            Data = null;
            try {
                if (File.Exists(sidecarPath)) {
                    Data = YamlFormat.Default.Deserializer.Deserialize<IslandRegistryData>(File.ReadAllText(sidecarPath));
                    Logger.LogInfo($"Loaded {Data?.Islands?.Count ?? 0} islands from {sidecarPath}");
                }
            } catch (Exception e) {
                // Losing this file loses no land: the monuments carry enough to rebuild it. Keep the bad
                // copy for the admin and start empty rather than refusing to load the world.
                Logger.LogError($"Could not read {sidecarPath}, islands will be rebuilt from their monuments: {e.Message}");
                try { File.Copy(sidecarPath, sidecarPath + ".broken", true); } catch { }
            }
            if (Data == null) {
                Data = new IslandRegistryData() {
                    IslandNoiseSeed = new System.Random().Next(1, int.MaxValue),
                };
            }
            Data.Islands ??= new List<IslandRecord>();
            // Files written before islands had owner keys, or hand edited to "OwnerKey: ~".
            foreach (IslandRecord island in Data.Islands) { island.OwnerKey ??= ""; }
            Data.BossStones ??= new Dictionary<string, float[]>();
            Data.PendingTrophies ??= new List<TrophyRecord>();
            Data.PendingTombstones ??= new List<string>();
            if (Data.SlotSize <= 0) { Data.SlotSize = IslandLayout.DefaultSlotSize; }
            PublishLocal();
        }

        internal static void ServerSave() {
            if (Data == null || string.IsNullOrEmpty(sidecarPath)) { return; }
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(sidecarPath));
                string tmp = sidecarPath + ".tmp";
                File.WriteAllText(tmp, "# EternalHall island registry. Written by the game; edit only while the server is stopped.\n" +
                    YamlFormat.Default.Serializer.Serialize(Data));
                if (File.Exists(sidecarPath)) { File.Delete(sidecarPath); }
                File.Move(tmp, sidecarPath);
            } catch (Exception e) {
                Logger.LogError($"Could not save the island registry to {sidecarPath}: {e.Message}");
            }
        }

        internal static void Unload() {
            Data = null;
            sidecarPath = null;
            HasSnapshot = false;
            IslandLayout.Publish(IslandSnapshot.Empty);
        }

        // ---------------------------------------------------------------------------------------
        // Snapshots
        // ---------------------------------------------------------------------------------------

        // Rebuilds the snapshot the terrain code reads from the server's data, then tells every client.
        internal static void PublishLocal() {
            if (Data == null) { return; }
            Apply(BuildSnapshot(Data));
            if (IsServer) { IslandNetwork.BroadcastRegistry(); }
        }

        private static IslandSnapshot BuildSnapshot(IslandRegistryData data) {
            Dictionary<string, Vector3> stones = new Dictionary<string, Vector3>();
            foreach (KeyValuePair<string, float[]> kvp in data.BossStones) {
                if (kvp.Value != null && kvp.Value.Length == 3) {
                    stones[kvp.Key] = new Vector3(kvp.Value[0], kvp.Value[1], kvp.Value[2]);
                }
            }
            return new IslandSnapshot(data.SlotSize, data.IslandNoiseSeed, data.WorldGeneration, data.PendingRegen != null,
                data.Islands.Select(r => new IslandInfo(r, data.SlotSize)).ToList(), stones);
        }

        // Makes a snapshot live on this machine.
        private static void Apply(IslandSnapshot next) {
            IslandSnapshot previous = IslandLayout.Current;
            IslandTerrain.EnsureGenerator(next.NoiseSeed);
            IslandLayout.Publish(next);
            HasSnapshot = true;
            IslandClientRefresh.OnSnapshotChanged(previous, next);
            IslandAPIReceiver.RaiseIslandsChanged();
        }

        // Format 2 added OwnerKey.
        private const int SnapshotFormat = 2;

        internal static void WriteSnapshot(ZPackage package) {
            IslandRegistryData data = Data;
            package.Write(SnapshotFormat);
            package.Write(data.SlotSize);
            package.Write(data.IslandNoiseSeed);
            package.Write(data.WorldGeneration);
            package.Write(data.PendingRegen != null);
            package.Write(data.Islands.Count);
            foreach (IslandRecord island in data.Islands) {
                package.Write(island.Id);
                package.Write(island.OwnerId);
                package.Write(island.OwnerName ?? "");
                package.Write(island.OwnerKey ?? "");
                package.Write((int)island.Biome);
                package.Write(island.SlotX);
                package.Write(island.SlotZ);
                package.Write(island.Seed);
                package.Write(island.VirtualX);
                package.Write(island.VirtualZ);
                package.Write(island.LandRadius);
            }
            package.Write(data.BossStones.Count);
            foreach (KeyValuePair<string, float[]> stone in data.BossStones) {
                package.Write(stone.Key);
                package.Write(new Vector3(stone.Value[0], stone.Value[1], stone.Value[2]));
            }
        }

        // Clients: replace the local snapshot with the server's.
        internal static void ApplyFromServer(ZPackage package) {
            int version = package.ReadInt();
            if (version != SnapshotFormat) {
                Logger.LogError($"The server sent an island registry in format {version}, this client understands {SnapshotFormat}. Update EternalHall on both.");
                return;
            }
            IslandRegistryData data = new IslandRegistryData();
            data.SlotSize = package.ReadInt();
            data.IslandNoiseSeed = package.ReadInt();
            data.WorldGeneration = package.ReadInt();
            bool regenPending = package.ReadBool();
            int count = package.ReadInt();
            for (int i = 0; i < count; i++) {
                data.Islands.Add(new IslandRecord() {
                    Id = package.ReadInt(),
                    OwnerId = package.ReadLong(),
                    OwnerName = package.ReadString(),
                    OwnerKey = package.ReadString(),
                    Biome = (Heightmap.Biome)package.ReadInt(),
                    SlotX = package.ReadInt(),
                    SlotZ = package.ReadInt(),
                    Seed = package.ReadInt(),
                    VirtualX = package.ReadSingle(),
                    VirtualZ = package.ReadSingle(),
                    LandRadius = package.ReadSingle(),
                });
            }
            int stones = package.ReadInt();
            for (int i = 0; i < stones; i++) {
                string name = package.ReadString();
                Vector3 pos = package.ReadVector3();
                data.BossStones[name] = new[] { pos.x, pos.y, pos.z };
            }
            if (regenPending) { data.PendingRegen = new PendingRegen(); }
            Apply(BuildSnapshot(data));
            Logger.LogDebug($"Received {count} islands from the server (world generation {data.WorldGeneration}).");
        }

        // ---------------------------------------------------------------------------------------
        // Allocation (server)
        // ---------------------------------------------------------------------------------------

        // A player's boss island. Islands held by an owner key never match, even though their OwnerId is 0.
        internal static IslandRecord Find(long ownerId, Heightmap.Biome biome) {
            return Data?.Islands.FirstOrDefault(i => i.OwnerId == ownerId && i.Biome == biome && string.IsNullOrEmpty(i.OwnerKey));
        }

        // Returns the owner's island of this biome, creating it if they have none yet.
        internal static IslandRecord GetOrCreate(long ownerId, string ownerName, Heightmap.Biome biome, out bool created) {
            created = false;
            if (Data == null) { return null; }
            IslandRecord existing = Find(ownerId, biome);
            if (existing != null) {
                if (string.IsNullOrEmpty(ownerName) == false && existing.OwnerName != ownerName) {
                    existing.OwnerName = ownerName;
                }
                return existing;
            }
            IslandRecord record = Create(biome, ownerId, "", ownerName, null);
            created = record != null;
            return record;
        }

        // ---------------------------------------------------------------------------------------
        // Islands held by an owner key (server). Another mod asks for these through the API; a key holds
        // at most one island.
        // ---------------------------------------------------------------------------------------

        internal static IslandRecord FindByKey(string ownerKey) {
            if (string.IsNullOrEmpty(ownerKey)) { return null; }
            return Data?.Islands.FirstOrDefault(i => i.OwnerKey == ownerKey);
        }

        // A null locations request gives the island the locations the server's config asks for.
        internal static IslandRecord CreateForKey(string ownerKey, string ownerName, Heightmap.Biome biome, IslandPopulation.LocationRequest locations) {
            if (Data == null || string.IsNullOrEmpty(ownerKey) || FindByKey(ownerKey) != null) { return null; }
            return Create(biome, 0, ownerKey, ownerName, locations);
        }

        internal static bool RenameKey(string ownerKey, string ownerName) {
            IslandRecord record = FindByKey(ownerKey);
            if (record == null) { return false; }
            if (record.OwnerName == (ownerName ?? "")) { return true; }
            record.OwnerName = ownerName ?? "";
            PublishLocal();
            ServerSave();
            return true;
        }

        // Drops the key's hold on its island. The island, and everything built on it, stays where it is
        // with no owner: deleting it would leave those builds floating over the void, and a new island in
        // its slot would grow through them. Admins can still reach it by name.
        internal static bool ReleaseKey(string ownerKey) {
            IslandRecord record = FindByKey(ownerKey);
            if (record == null) { return false; }
            record.OwnerKey = "";
            Logger.LogInfo($"Island #{record.Id} ({record.Biome}, {record.OwnerName}) released by {ownerKey}.");
            PublishLocal();
            ServerSave();
            return true;
        }

        private static IslandRecord Create(Heightmap.Biome biome, long ownerId, string ownerKey, string ownerName, IslandPopulation.LocationRequest locations) {
            Vector2Int? slot = NextFreeSlot();
            if (slot == null) {
                Logger.LogError("Every island slot is in use; no more islands can be created in this world.");
                return null;
            }

            int id = Data.NextId++;
            int seed = new System.Random(unchecked(Data.IslandNoiseSeed * 31 + id * 7919)).Next();
            Vector2 virtualCenter = IslandTerrain.PickVirtualCenter(biome, seed);
            IslandRecord record = new IslandRecord() {
                Id = id,
                OwnerId = ownerId,
                OwnerName = ownerName ?? "",
                OwnerKey = ownerKey ?? "",
                Biome = biome,
                SlotX = slot.Value.x,
                SlotZ = slot.Value.y,
                Seed = seed,
                VirtualX = virtualCenter.x,
                VirtualZ = virtualCenter.y,
                LandRadius = Mathf.Clamp(ValConfig.IslandLandRadius.Value, 80f, IslandLayout.RimRadiusFor(Data.SlotSize) - 60f),
                CreatedUtcTicks = DateTime.UtcNow.Ticks,
            };
            Data.Islands.Add(record);
            string owner = string.IsNullOrEmpty(ownerKey) ? ownerName : $"{ownerName} ({ownerKey})";
            Logger.LogInfo($"Created {biome} island #{id} for {owner} at slot {record.SlotX},{record.SlotZ}");

            // The snapshot has to include the island before anything asks for its terrain.
            PublishLocal();
            IslandPopulation.RegisterIslandLocations(IslandLayout.Current.All.First(i => i.Id == id), locations);
            ServerSave();
            return record;
        }

        private static Vector2Int? NextFreeSlot() {
            if (candidateSlots == null || candidateSlotSize != Data.SlotSize) {
                candidateSlots = IslandLayout.CandidateSlots(Data.SlotSize);
                candidateSlotSize = Data.SlotSize;
            }
            HashSet<long> used = new HashSet<long>(Data.Islands.Select(i => IslandLayout.SlotKey(i.SlotX, i.SlotZ)));
            foreach (Vector2Int slot in candidateSlots) {
                if (used.Contains(IslandLayout.SlotKey(slot.x, slot.y)) == false) { return slot; }
            }
            return null;
        }

        internal static int FreeSlotCount() {
            if (Data == null) { return 0; }
            if (candidateSlots == null || candidateSlotSize != Data.SlotSize) {
                candidateSlots = IslandLayout.CandidateSlots(Data.SlotSize);
                candidateSlotSize = Data.SlotSize;
            }
            return candidateSlots.Count - Data.Islands.Count;
        }

        internal static void SetBossStonePosition(string stonePrefab, Vector3 position) {
            if (Data == null) { return; }
            if (Data.BossStones.TryGetValue(stonePrefab, out float[] known)
                && new Vector3(known[0], known[1], known[2]) == position) {
                return;
            }
            Data.BossStones[stonePrefab] = new[] { position.x, position.y, position.z };
            PublishLocal();
        }

        // Adds an island recovered from its monument. Used when the sidecar is missing or older than the
        // world save, for example after restoring a backup of only the world.
        internal static bool Recover(IslandRecord record, int noiseSeed, int slotSize) {
            if (Data == null || record == null) { return false; }
            if (Data.Islands.Any(i => i.Id == record.Id || (i.SlotX == record.SlotX && i.SlotZ == record.SlotZ))) {
                return false;
            }
            if (Data.Islands.Count == 0) {
                // A registry rebuilt from scratch rolled a new noise seed and may have a different slot
                // size. Adopt the ones the existing islands were generated with, or their terrain changes.
                Data.IslandNoiseSeed = noiseSeed;
                Data.SlotSize = slotSize;
            } else if (Data.IslandNoiseSeed != noiseSeed || Data.SlotSize != slotSize) {
                Logger.LogError($"Island #{record.Id} was generated with a different island seed or layout than this " +
                    "world's registry and cannot be recovered. Restore the matching .eternalhall.yaml file.");
                return false;
            }
            record.OwnerKey ??= "";
            // A monument can carry a key its island has since released, and the key may hold a newer island.
            if (record.OwnerKey.Length > 0 && FindByKey(record.OwnerKey) != null) { record.OwnerKey = ""; }
            Data.Islands.Add(record);
            Data.NextId = Math.Max(Data.NextId, record.Id + 1);
            Logger.LogWarning($"Recovered missing island #{record.Id} ({record.Biome}, {record.OwnerName}) from its monument.");
            return true;
        }
    }
}
