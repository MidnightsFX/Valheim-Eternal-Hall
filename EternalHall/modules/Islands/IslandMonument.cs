using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using UnityEngine;

namespace EternalHall.modules.Islands {
    // The runestone at the centre of every island. Using it sends the player back to the boss stone that
    // opened the island, unless the island belongs to a mod that registered its own monument handler.
    //
    // It also carries a copy of its island's record in its ZDO. The world save then holds everything
    // needed to rebuild the island registry, so losing the sidecar file never loses an island.
    public class IslandMonument : MonoBehaviour, Hoverable, Interactable {
        internal const string PrefabName = "EH_IslandMonument";
        internal const string LocationName = "EH_IslandMonumentLocation";

        // Vanilla runestones to borrow a model from, in order of preference.
        private static readonly string[] BasePrefabs = { "Vegvisir_Eikthyr", "Vegvisir_DragonQueen", "Vegvisir_Fader", "Vegvisir_placeofmystery" };

        internal static readonly int KeyIslandId = "EH_IslandId".GetStableHashCode();
        internal static readonly int KeyOwnerId = "EH_OwnerId".GetStableHashCode();
        internal static readonly int KeyOwnerName = "EH_OwnerName".GetStableHashCode();
        internal static readonly int KeyOwnerKey = "EH_OwnerKey".GetStableHashCode();
        internal static readonly int KeyBiome = "EH_Biome".GetStableHashCode();
        internal static readonly int KeySlotX = "EH_SlotX".GetStableHashCode();
        internal static readonly int KeySlotZ = "EH_SlotZ".GetStableHashCode();
        internal static readonly int KeySeed = "EH_Seed".GetStableHashCode();
        internal static readonly int KeyVirtualX = "EH_VirtualX".GetStableHashCode();
        internal static readonly int KeyVirtualZ = "EH_VirtualZ".GetStableHashCode();
        internal static readonly int KeyLandRadius = "EH_LandRadius".GetStableHashCode();
        internal static readonly int KeyNoiseSeed = "EH_NoiseSeed".GetStableHashCode();
        internal static readonly int KeySlotSize = "EH_SlotSize".GetStableHashCode();
        internal static readonly int KeyTerrainVersion = "EH_TerrainVersion".GetStableHashCode();

        private ZNetView m_nview;

        internal static void Init() {
            PrefabManager.OnVanillaPrefabsAvailable += CreatePrefabs;
        }

        private static void CreatePrefabs() {
            PrefabManager.OnVanillaPrefabsAvailable -= CreatePrefabs;

            GameObject prefab = null;
            foreach (string baseName in BasePrefabs) {
                if (PrefabManager.Instance.GetPrefab(baseName) == null) { continue; }
                prefab = PrefabManager.Instance.CreateClonedPrefab(PrefabName, baseName);
                if (prefab != null) {
                    Logger.LogDebug($"Island monument cloned from {baseName}.");
                    break;
                }
            }
            if (prefab == null) {
                Logger.LogWarning("No vanilla runestone was available to clone; island monuments will be plain stones.");
                prefab = PrefabManager.Instance.CreateEmptyPrefab(PrefabName);
            }

            foreach (Vegvisir vegvisir in prefab.GetComponentsInChildren<Vegvisir>(true)) {
                DestroyImmediate(vegvisir);
            }
            ZNetView nview = prefab.GetComponent<ZNetView>();
            if (nview == null) { nview = prefab.AddComponent<ZNetView>(); }
            nview.m_persistent = true;
            prefab.AddComponent<IslandMonument>();
            PrefabManager.Instance.AddPrefab(new CustomPrefab(prefab, false));

            // Wrapped in a location so the island centre gets a cleared area. Quantity 0 keeps vanilla
            // generation from ever placing it; IslandPopulation registers one per island directly.
            GameObject container = ZoneManager.Instance.CreateLocationContainer(LocationName);
            GameObject child = Instantiate(prefab, container.transform);
            child.name = PrefabName;
            child.transform.localPosition = Vector3.zero;
            ZoneManager.Instance.AddCustomLocation(new CustomLocation(container, false, new LocationConfig() {
                Biome = Heightmap.Biome.Meadows,
                Quantity = 0,
                ClearArea = true,
                ExteriorRadius = 12f,
                RandomRotation = false,
                SlopeRotation = false,
                MaxTerrainDelta = 100f,
            }));
        }

        public void Awake() {
            m_nview = GetComponent<ZNetView>();
            if (m_nview == null || m_nview.IsValid() == false || m_nview.IsOwner() == false) { return; }
            ZDO zdo = m_nview.GetZDO();
            if (zdo.GetInt(KeyIslandId) == 0) {
                Stamp(zdo, transform.position);
            } else if (GetIsland() is IslandInfo island) {
                // Renamed or released through the API since it was stamped.
                if (zdo.GetString(KeyOwnerKey) != island.OwnerKey) { zdo.Set(KeyOwnerKey, island.OwnerKey); }
                if (zdo.GetString(KeyOwnerName) != island.OwnerName) { zdo.Set(KeyOwnerName, island.OwnerName); }
            }
        }

        // Copies the island record onto the monument's ZDO.
        private static void Stamp(ZDO zdo, Vector3 position) {
            if (IslandLayout.TryGetIsland(position.x, position.z, out IslandInfo island) == false) { return; }
            IslandSnapshot snapshot = IslandLayout.Current;
            zdo.Set(KeyIslandId, island.Id);
            zdo.Set(KeyOwnerId, island.OwnerId);
            zdo.Set(KeyOwnerName, island.OwnerName);
            zdo.Set(KeyOwnerKey, island.OwnerKey);
            zdo.Set(KeyBiome, (int)island.Biome);
            zdo.Set(KeySlotX, island.SlotX);
            zdo.Set(KeySlotZ, island.SlotZ);
            zdo.Set(KeySeed, island.Seed);
            zdo.Set(KeyVirtualX, island.Virtual.x);
            zdo.Set(KeyVirtualZ, island.Virtual.y);
            zdo.Set(KeyLandRadius, island.LandRadius);
            zdo.Set(KeyTerrainVersion, island.TerrainVersion);
            zdo.Set(KeyNoiseSeed, snapshot.NoiseSeed);
            zdo.Set(KeySlotSize, snapshot.SlotSize);
        }

        internal static IslandRecord ReadRecord(ZDO zdo, out int noiseSeed, out int slotSize) {
            noiseSeed = zdo.GetInt(KeyNoiseSeed);
            slotSize = zdo.GetInt(KeySlotSize);
            int id = zdo.GetInt(KeyIslandId);
            if (id == 0 || slotSize <= 0) { return null; }
            return new IslandRecord() {
                Id = id,
                OwnerId = zdo.GetLong(KeyOwnerId),
                OwnerName = zdo.GetString(KeyOwnerName),
                OwnerKey = zdo.GetString(KeyOwnerKey),
                Biome = (Heightmap.Biome)zdo.GetInt(KeyBiome),
                SlotX = zdo.GetInt(KeySlotX),
                SlotZ = zdo.GetInt(KeySlotZ),
                Seed = zdo.GetInt(KeySeed),
                VirtualX = zdo.GetFloat(KeyVirtualX),
                VirtualZ = zdo.GetFloat(KeyVirtualZ),
                LandRadius = zdo.GetFloat(KeyLandRadius),
                // A monument stamped before terrain versions existed has none, and its island the original shapes.
                TerrainVersion = zdo.GetInt(KeyTerrainVersion, 0),
                CreatedUtcTicks = System.DateTime.UtcNow.Ticks,
            };
        }

        private IslandInfo GetIsland() {
            Vector3 position = transform.position;
            return IslandLayout.TryGetIsland(position.x, position.z, out IslandInfo island) ? island : null;
        }

        public string GetHoverText() {
            IslandInfo island = GetIsland();
            string title = island == null
                ? "$eh_monument_name"
                : Localization.instance.Localize("$eh_monument_owned", island.OwnerName, BiomeName(island.Biome));
            string useText = IslandAPIReceiver.MonumentUseText(island) ?? "$eh_monument_return";
            return Localization.instance.Localize(title + "\n[<color=yellow><b>$KEY_Use</b></color>] " + useText);
        }

        public string GetHoverName() {
            return Localization.instance.Localize("$eh_monument_name");
        }

        public bool Interact(Humanoid user, bool hold, bool alt) {
            if (hold || user != Player.m_localPlayer) { return false; }
            IslandInfo island = GetIsland();
            // The mod that owns the island decides what leaving it means, and what may leave with you.
            if (IslandAPIReceiver.UseMonument(island)) { return true; }
            BossIslands.BossIsland boss = island == null ? null : BossIslands.ByBiome(island.Biome);
            IslandTravel.ReturnToMainWorld(Player.m_localPlayer, boss);
            return true;
        }

        public bool UseItem(Humanoid user, ItemDrop.ItemData item) {
            return false;
        }

        public float GetHoverOffset() {
            return 0f;
        }

        internal static string BiomeName(Heightmap.Biome biome) {
            return Localization.instance.Localize("$biome_" + biome.ToString().ToLowerInvariant());
        }
    }
}
