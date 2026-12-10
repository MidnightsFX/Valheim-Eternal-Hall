using Jotunn.Configs;
using Jotunn.Entities;
using Jotunn.Managers;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

namespace EternalHall.modules.Rune {
    // The Rune of Returning: an amulet that pulls its bearer to one of their islands, and used again, back to where
    // they were. What using it does is RuneUse; this is the item, its icons, its recipe and its status effects.
    //
    // The mod ships no art yet, so the rune is the vanilla Bronze Pendant with its gem redrawn as a rune-stone
    // carved with Raidho, the rune of the journey: dark while the rune is dormant (icon 0), lit while it remembers
    // a way back (icon 1). ItemData.GetIcon picks the icon by m_variant, so a rune's variant is its glow, saved
    // with the item and drawn everywhere items are, with no UI patches. m_variants stays at 1 so the crafting panel
    // offers no style picker.
    internal static class RuneItem {
        internal const string PrefabName = "EH_RuneOfReturning";
        internal const string ReturningEffect = "EH_RuneReturning";
        internal const string SicknessEffect = "EH_TransferenceSickness";
        private const string BasePrefab = "TrinketBronzeStamina";

        internal static readonly int ReturningHash = ReturningEffect.GetStableHashCode();
        internal static readonly int SicknessHash = SicknessEffect.GetStableHashCode();

        private static CustomItem item;

        internal static bool Enabled => ValConfig.RuneEnabled.Value;

        internal static bool IsRune(ItemDrop.ItemData data) {
            return data?.m_dropPrefab != null ? data.m_dropPrefab.name == PrefabName : data?.m_shared?.m_name == "$eh_rune_name";
        }

        internal static void Init() {
            PrefabManager.OnVanillaPrefabsAvailable += CreateItem;
            ItemManager.OnItemsRegistered += ApplyRecipe;
            ValConfig.RuneEnabled.SettingChanged += (_, _) => ApplyRecipe();
            ValConfig.RuneRecipe.SettingChanged += (_, _) => ApplyRecipe();
        }

        private static void CreateItem() {
            PrefabManager.OnVanillaPrefabsAvailable -= CreateItem;
            GameObject basePrefab = PrefabManager.Instance.GetPrefab(BasePrefab);
            Sprite baseIcon = basePrefab?.GetComponent<ItemDrop>()?.m_itemData.m_shared.m_icons.FirstOrDefault();
            Sprite[] icons = RuneIcons.Make(baseIcon);

            item = new CustomItem(PrefabName, BasePrefab, new ItemConfig() {
                Name = "$eh_rune_name",
                Description = "$eh_rune_desc",
                CraftingStation = CraftingStations.Workbench,
                MinStationLevel = 1,
                Amount = 1,
                Icons = icons[0] != null ? new[] { icons[0], icons[1] } : null,
                Requirements = ParseRecipe(ValConfig.RuneRecipe.Value).Select(r => new RequirementConfig(r.Key, r.Value)).ToArray(),
                Enabled = ValConfig.RuneEnabled.Value,
            });
            ItemDrop.ItemData.SharedData shared = item.ItemDrop.m_itemData.m_shared;
            shared.m_itemType = ItemDrop.ItemData.ItemType.Misc;
            shared.m_maxStackSize = 1;
            shared.m_maxQuality = 1;
            shared.m_weight = 0.5f;
            shared.m_teleportable = true;
            shared.m_variants = 1;
            shared.m_equipStatusEffect = null;
            shared.m_value = 0;
            // The pendant is a trinket; none of what makes it one belongs to the rune, nor shows in its tooltip.
            shared.m_subtitle = "";
            shared.m_maxAdrenaline = 0f;
            shared.m_fullAdrenalineSE = null;
            shared.m_setStatusEffect = null;
            shared.m_setName = "";
            shared.m_setSize = 0;
            ItemManager.Instance.AddItem(item);

            ItemManager.Instance.AddStatusEffect(new CustomStatusEffect(MakeEffect<StatusEffect>(ReturningEffect, "$eh_se_returning", "$eh_se_returning_tooltip", icons[1]), false));
            ItemManager.Instance.AddStatusEffect(new CustomStatusEffect(MakeEffect<StatusEffect>(SicknessEffect, "$eh_se_sickness", "$eh_se_sickness_tooltip", icons[2]), false));
        }

        private static T MakeEffect<T>(string name, string displayName, string tooltip, Sprite icon) where T : StatusEffect {
            T effect = ScriptableObject.CreateInstance<T>();
            effect.name = name;
            effect.m_name = displayName;
            effect.m_tooltip = tooltip;
            effect.m_icon = icon;
            return effect;
        }

        // "HardAntler:1,Ectoplasm:3" -> (prefab, amount). Malformed parts are skipped with a warning.
        internal static List<KeyValuePair<string, int>> ParseRecipe(string recipe) {
            List<KeyValuePair<string, int>> parts = new List<KeyValuePair<string, int>>();
            foreach (string part in (recipe ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) {
                string[] pair = part.Split(':');
                if (pair.Length != 2 || int.TryParse(pair[1].Trim(), out int amount) == false || amount < 1 || pair[0].Trim().Length == 0) {
                    Logger.LogWarning($"Rune of Returning recipe: '{part.Trim()}' is not prefab:amount; it is left out.");
                    continue;
                }
                parts.Add(new KeyValuePair<string, int>(pair[0].Trim(), amount));
            }
            return parts;
        }

        // Keeps the recipe in step with the settings, which can change while the game runs (or arrive from the
        // server after joining).
        internal static void ApplyRecipe() {
            if (ObjectDB.instance == null || item?.ItemDrop == null) { return; }
            Recipe recipe = ObjectDB.instance.m_recipes.FirstOrDefault(r => r != null && r.m_item != null && r.m_item.name == PrefabName);
            if (recipe == null) { return; }
            List<Piece.Requirement> resources = new List<Piece.Requirement>();
            foreach (KeyValuePair<string, int> part in ParseRecipe(ValConfig.RuneRecipe.Value)) {
                ItemDrop drop = ObjectDB.instance.GetItemPrefab(part.Key)?.GetComponent<ItemDrop>();
                if (drop == null) {
                    Logger.LogWarning($"Rune of Returning recipe: there is no item '{part.Key}'; it is left out.");
                    continue;
                }
                resources.Add(new Piece.Requirement() { m_resItem = drop, m_amount = part.Value, m_amountPerLevel = 0, m_recover = true });
            }
            recipe.m_resources = resources.ToArray();
            recipe.m_enabled = Enabled && resources.Count > 0;
        }
    }

    // The rune's three icons, drawn from the base item's: dormant, glowing, and dimmed for Transference Sickness.
    // A dedicated server has no graphics device to read the base icon with, and draws nothing.
    internal static class RuneIcons {
        // Raidho, in the stone's own units (radius 1, y up).
        private const float StaveX = -0.30f;
        private static readonly Vector2[][] Strokes = {
            new[] { new Vector2(StaveX, 0.62f), new Vector2(StaveX, -0.64f) },
            new[] { new Vector2(StaveX, 0.62f), new Vector2(0.30f, 0.36f) },
            new[] { new Vector2(0.30f, 0.36f), new Vector2(StaveX, 0.06f) },
            new[] { new Vector2(StaveX, 0.06f), new Vector2(0.36f, -0.64f) },
        };
        private const float HalfStroke = 0.11f;
        private static readonly Color Glow = new Color(0.30f, 0.95f, 0.85f);

        internal static Sprite[] Make(Sprite baseIcon) {
            Texture2D source = baseIcon != null && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null ? Readable(baseIcon) : null;
            if (source == null || FindGem(source, out Vector2 center, out float radius) == false) {
                return new[] { baseIcon, baseIcon, baseIcon };
            }
            return new[] {
                ToSprite(Draw(source, center, radius, RuneLook.Dormant)),
                ToSprite(Draw(source, center, radius, RuneLook.Glowing)),
                ToSprite(Draw(source, center, radius, RuneLook.Sick)),
            };
        }

        private enum RuneLook { Dormant, Glowing, Sick }

        // Atlas sprites are not readable: the sprite's rectangle is blitted into a render texture and read back.
        private static Texture2D Readable(Sprite sprite) {
            try {
                Rect rect = sprite.textureRect;
                Texture2D texture = sprite.texture;
                RenderTexture target = RenderTexture.GetTemporary((int)rect.width, (int)rect.height, 0, RenderTextureFormat.ARGB32);
                Graphics.Blit(texture, target, new Vector2(rect.width / texture.width, rect.height / texture.height),
                    new Vector2(rect.x / texture.width, rect.y / texture.height));
                RenderTexture previous = RenderTexture.active;
                RenderTexture.active = target;
                Texture2D copy = new Texture2D((int)rect.width, (int)rect.height, TextureFormat.RGBA32, false);
                copy.ReadPixels(new Rect(0, 0, rect.width, rect.height), 0, 0);
                copy.Apply();
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                return copy;
            } catch (Exception e) {
                Logger.LogWarning($"Could not read the Rune of Returning's base icon, so it uses it as it is: {e.Message}");
                return null;
            }
        }

        // The pendant's red gem, which the rune-stone replaces.
        private static bool FindGem(Texture2D texture, out Vector2 center, out float radius) {
            Color[] pixels = texture.GetPixels();
            int count = 0;
            float sx = 0f, sy = 0f;
            int minX = int.MaxValue, maxX = int.MinValue, minY = int.MaxValue, maxY = int.MinValue;
            for (int y = 0; y < texture.height; y++) {
                for (int x = 0; x < texture.width; x++) {
                    Color c = pixels[y * texture.width + x];
                    if (c.a < 0.5f || c.r < 0.47f || c.g > 0.31f || c.b > 0.31f) { continue; }
                    count++;
                    sx += x;
                    sy += y;
                    minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
                    minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
                }
            }
            center = count > 0 ? new Vector2(sx / count + 0.5f, sy / count + 0.5f) : Vector2.zero;
            radius = count > 0 ? Math.Max(maxX - minX, maxY - minY) * 0.5f + 1.5f : 0f;
            if (count < 20) { Logger.LogWarning("The Rune of Returning's base icon has no gem to carve; it uses the icon as it is."); }
            return count >= 20;
        }

        private static Texture2D Draw(Texture2D source, Vector2 center, float radius, RuneLook look) {
            int width = source.width, height = source.height;
            Color[] pixels = source.GetPixels();
            Color stoneColor = look == RuneLook.Glowing ? new Color(0.27f, 0.33f, 0.36f) : new Color(0.36f, 0.37f, 0.41f);
            for (int y = 0; y < height; y++) {
                for (int x = 0; x < width; x++) {
                    int index = y * width + x;
                    Color color = pixels[index];
                    float dx = x + 0.5f - center.x, dy = y + 0.5f - center.y;
                    float distance = Mathf.Sqrt(dx * dx + dy * dy);
                    float lx = dx / radius, ly = dy / radius;

                    if (look == RuneLook.Glowing && distance > radius) {
                        float halo = Mathf.Pow(Mathf.Max(0f, 1f - (distance - radius) / 5f), 2f) * 0.55f;
                        Color lit = Color.Lerp(color, Glow, halo * (1f - color.a * 0.5f));
                        lit.a = Mathf.Max(color.a, halo);
                        color = lit;
                    }
                    float cover = Mathf.Clamp01(radius - distance + 0.5f);
                    if (cover > 0f) {
                        float light = 1f + 0.28f * (-lx * 0.6f + ly * 0.6f);
                        float rim = Mathf.Clamp01((distance - (radius - 1.6f)) / 1.6f);
                        Color stone = stoneColor * (light * (1f - 0.45f * rim));
                        float strokeDistance = StrokeDistance(lx, ly) * radius;
                        float groove = Mathf.Clamp01(HalfStroke * radius + 0.5f - strokeDistance);
                        if (look == RuneLook.Glowing) {
                            float inner = Mathf.Pow(Mathf.Max(0f, 1f - strokeDistance / (HalfStroke * radius + 2.6f)), 1.5f);
                            stone = Color.Lerp(stone, new Color(0.25f, 0.85f, 0.78f), inner * 0.8f);
                            stone = Color.Lerp(stone, new Color(0.82f, 1f, 0.96f), groove);
                        } else {
                            stone = Color.Lerp(stone, new Color(0.10f, 0.13f, 0.14f), groove * 0.9f);
                        }
                        stone.a = 1f;
                        Color blended = Color.Lerp(color, stone, cover);
                        blended.a = Mathf.Max(color.a, cover);
                        color = blended;
                    }
                    if (look == RuneLook.Sick) {
                        float grey = color.grayscale;
                        Color sick = new Color(grey * 0.85f, grey * 1.0f, grey * 0.7f, color.a);
                        color = Color.Lerp(color, sick, 0.75f);
                    }
                    pixels[index] = color;
                }
            }
            Texture2D result = new Texture2D(width, height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            result.SetPixels(pixels);
            result.Apply();
            return result;
        }

        private static float StrokeDistance(float x, float y) {
            float best = float.MaxValue;
            Vector2 point = new Vector2(x, y);
            foreach (Vector2[] stroke in Strokes) {
                Vector2 a = stroke[0], ab = stroke[1] - stroke[0];
                float t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / ab.sqrMagnitude);
                best = Math.Min(best, Vector2.Distance(point, a + ab * t));
            }
            return best;
        }

        private static Sprite ToSprite(Texture2D texture) {
            return Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f);
        }
    }
}
