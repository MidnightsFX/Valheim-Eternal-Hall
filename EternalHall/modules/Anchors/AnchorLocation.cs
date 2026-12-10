using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using System.Linq;
using UnityEngine;

namespace EternalHall.modules.Anchors {
    // The anchor stone, and the locations that scatter it through the main world.
    //
    // Vanilla location generation places it, so every new world, and every world an admin remakes,
    // gets its own anchors at random spots: rare, far apart, on dry land in every biome but the Deep North. A world
    // made before anchors existed gets them where its locations are generated again (genloc, or a regeneration).
    // Island population never places them.
    //
    // Two locations share the one stone and a group, so vanilla keeps every anchor apart from every other. The
    // Ashlands has one of its own, because only there can a location be kept off lava: the terrain mask's alpha is
    // the lava there, while in most biomes it is always 1, and a limit on it would keep them out entirely. The
    // Ashlands gets one biome's share of seven.
    //
    // The stone is a vanilla one with its own parts taken out, so it cannot be mined or broken, and a light and a glow
    // of its own added in its hole. There is no asset bundle yet; real art can replace the model without changing
    // anything else.
    internal static class AnchorLocation {
        internal const string PrefabName = "EH_AnchorStone";
        internal const string LocationName = "EH_Anchor";
        internal const string AshlandsLocationName = "EH_Anchor_Ashlands";
        internal static readonly int PrefabHash = PrefabName.GetStableHashCode();

        internal const Heightmap.Biome Biomes = Heightmap.Biome.Meadows | Heightmap.Biome.BlackForest | Heightmap.Biome.Swamp
            | Heightmap.Biome.Mountain | Heightmap.Biome.Plains | Heightmap.Biome.Mistlands;

        // Above this the Ashlands' terrain mask is lava (vanilla's own test is 0.6).
        private const float AshlandsLavaLimit = 0.5f;

        // Vanilla stones to borrow a model from, in order of preference: a tall standing stone with a hole through it,
        // then a plain one.
        private static readonly string[] BasePrefabs = { "MemorialStone_Large", "highstone", "MountainGraveStone01" };

        // Where the light and the glow sit: in the hole of the holed stone.
        private const float GlowHeight = 3.3f;
        private const float GlowSize = 1.1f;

        // A soft round glow to borrow, from the sparks over the boss stones.
        private const string GlowSource = "BossStone_Eikthyr";

        // Everything the base stone does besides standing there.
        private static readonly System.Type[] Removed = {
            typeof(Destructible), typeof(MineRock), typeof(MineRock5), typeof(DropOnDestroyed), typeof(WearNTear),
            typeof(HoverText), typeof(RuneStone), typeof(Vegvisir), typeof(SpawnArea),
        };

        internal static readonly Color GlowColor = new Color(0.45f, 1f, 0.88f);

        internal static bool IsAnchorLocation(string locationName) {
            return locationName == LocationName || locationName == AshlandsLocationName;
        }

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
                    Logger.LogDebug($"Anchor stone cloned from {baseName}.");
                    break;
                }
            }
            if (prefab == null) {
                Logger.LogWarning("No vanilla stone was available to clone; anchors will be invisible.");
                prefab = PrefabManager.Instance.CreateEmptyPrefab(PrefabName);
            }
            foreach (System.Type type in Removed) {
                foreach (Component part in prefab.GetComponentsInChildren(type, true)) {
                    Object.DestroyImmediate(part);
                }
            }
            ZNetView nview = prefab.GetComponent<ZNetView>();
            if (nview == null) { nview = prefab.AddComponent<ZNetView>(); }
            nview.m_persistent = true;
            AddGlow(prefab);
            prefab.AddComponent<Anchor>();
            PrefabManager.Instance.AddPrefab(new CustomPrefab(prefab, false));

            int total = ValConfig.AnchorsEnabled.Value ? ValConfig.AnchorsPerWorld.Value : 0;
            int ashlands = Mathf.RoundToInt(total / 7f);
            AddLocation(prefab, LocationName, Biomes, total - ashlands, 1f);
            AddLocation(prefab, AshlandsLocationName, Heightmap.Biome.AshLands, ashlands, AshlandsLavaLimit);
            Logger.LogDebug($"Anchor locations registered: {total - ashlands} outside the Ashlands and {ashlands} in it, {ValConfig.AnchorMinDistance.Value:0} m apart.");
        }

        // A point light, and a soft glow that shows by day, both in the hole. Anchor dims and brightens them.
        private static void AddGlow(GameObject prefab) {
            GameObject glow = new GameObject("AnchorGlow");
            glow.transform.SetParent(prefab.transform, false);
            glow.transform.localPosition = new Vector3(0f, GlowHeight, 0f);
            Light light = glow.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = GlowColor;
            light.shadows = LightShadows.None;
            light.intensity = 0.5f;
            light.range = 3f;

            Material source = PrefabManager.Instance.GetPrefab(GlowSource)?.GetComponentsInChildren<Renderer>(true)
                .SelectMany(r => r.sharedMaterials)
                .FirstOrDefault(m => m != null && m.name.StartsWith("glow") && m.HasProperty("_TintColor"));
            if (source == null) {
                // A dedicated server has no shaders to ask, and draws nothing anyway.
                if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null) {
                    Logger.LogWarning("No glow material was found to borrow; anchors will only have their light.");
                }
                return;
            }
            GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.DestroyImmediate(quad.GetComponent<Collider>());
            quad.name = "AnchorGlowQuad";
            quad.transform.SetParent(glow.transform, false);
            quad.transform.localScale = Vector3.one * GlowSize;
            MeshRenderer renderer = quad.GetComponent<MeshRenderer>();
            Material material = new Material(source) { name = "EH_AnchorGlow" };
            material.SetColor("_TintColor", GlowColor);
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }

        private static void AddLocation(GameObject prefab, string name, Heightmap.Biome biomes, int quantity, float maxMask) {
            GameObject container = ZoneManager.Instance.CreateLocationContainer(name);
            GameObject child = Object.Instantiate(prefab, container.transform);
            child.name = PrefabName;
            child.transform.localPosition = Vector3.zero;
            CustomLocation location = new CustomLocation(container, false, new LocationConfig() {
                Biome = biomes,
                Quantity = quantity,
                Priotized = false,
                Group = LocationName,
                MinDistanceFromSimilar = ValConfig.AnchorMinDistance.Value,
                // Above the sea, swamps included, on ground flat enough to stand beside it, mountains and the
                // Mistlands included.
                MinAltitude = 1f,
                MaxTerrainDelta = 3f,
                ExteriorRadius = 6f,
                ClearArea = true,
                RandomRotation = true,
                SlopeRotation = false,
            });
            location.ZoneLocation.m_maximumVegetation = maxMask;
            ZoneManager.Instance.AddCustomLocation(location);
        }
    }
}
