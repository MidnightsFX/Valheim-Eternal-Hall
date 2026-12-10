using BepInEx.Configuration;

#pragma warning disable IDE0130
namespace EternalHall {
#pragma warning restore IDE0130
    internal class ValConfig {
        public static ConfigFile cfg;

        public static ConfigEntry<bool> EnableDebugMode;
        public static ConfigEntry<bool> EnableTerminalColors;
        public static ConfigEntry<float> ConfigPollIntervalSeconds;

        // Islands
        public static ConfigEntry<bool> BossStoneTravel;
        public static ConfigEntry<string> EnabledBossIslands;
        public static ConfigEntry<float> IslandLandRadius;
        public static ConfigEntry<int> LocationsPerIsland;
        public static ConfigEntry<string> IslandLocationAllowList;
        public static ConfigEntry<string> IslandLocationDenyList;
        public static ConfigEntry<bool> RequirePersonalBossKill;

        // World regeneration
        public static ConfigEntry<bool> BackupBeforeRegen;
        public static ConfigEntry<bool> ShutdownAfterRegenRequest;
        public static ConfigEntry<bool> PreserveTombstonesOnRegen;
        public static ConfigEntry<bool> ResetGlobalKeysOnRegen;

        // Rune of Returning
        public static ConfigEntry<bool> RuneEnabled;
        public static ConfigEntry<string> RuneRecipe;
        public static ConfigEntry<float> RuneActivationSeconds;
        public static ConfigEntry<string> RuneItemRules;
        public static ConfigEntry<bool> RuneSickness;
        public static ConfigEntry<float> RuneSicknessSeconds;

        // Anchors
        public static ConfigEntry<bool> AnchorsEnabled;
        public static ConfigEntry<int> AnchorsPerWorld;
        public static ConfigEntry<float> AnchorMinDistance;
        public static ConfigEntry<bool> AnchorMapPin;

        public static readonly string cfgFolder = EternalHall.PluginName;

        public ValConfig(ConfigFile cf) {
            cfg = cf;
            // Every entry is bound before the file is written once, in EternalHall.Awake: saving on every Bind is slow.
            cfg.SaveOnConfigSet = false;
            CreateConfigValues(cf);
        }

        private void CreateConfigValues(ConfigFile Config) {
            EnableDebugMode = Config.Bind("Client config", "EnableDebugMode", false,
                new ConfigDescription("Enables Debug logging.",
                null,
                new ConfigurationManagerAttributes { IsAdvanced = true }));
            EnableDebugMode.SettingChanged += (_, _) => Logger.SetDebugLogging(EnableDebugMode.Value);
            Logger.SetDebugLogging(EnableDebugMode.Value);

            EnableTerminalColors = Config.Bind("Client config", "EnableTerminalColors", true,
                new ConfigDescription("Colours this mod's console command output by severity.",
                null,
                new ConfigurationManagerAttributes { }));

            ConfigPollIntervalSeconds = BindServerConfig("Config", "Config Poll Interval", 30f, "Seconds between checks for edits to this config file. The server reloads an edited file and sends it to everyone.", true, 1f, 300f);

            // Off by default so islands can be handed out only by other mods (see API/) or admins. Gates
            // the stone itself, not islands: existing islands, their monuments and admin travel all keep
            // working when it is off.
            BossStoneTravel = BindServerConfig("Islands", "Boss Stone Travel", false,
                "Using an activated boss stone at the Sacrificial Stones takes the player to their own island of that boss's biome. When off, boss stones read as vanilla.");
            EnabledBossIslands = BindServerConfig("Islands", "Enabled Boss Islands", "Eikthyr,TheElder,Bonemass,DragonQueen,Yagluth,TheQueen,Fader",
                "Comma separated boss stones that unlock an island when Boss Stone Travel is on. Valid: Eikthyr, TheElder, Bonemass, DragonQueen, Yagluth, TheQueen, Fader.");
            // Only read when an island is created. Each island stores its own radius, so changing this
            // never reshapes land someone has already built on.
            IslandLandRadius = BindServerConfig("Islands", "Land Radius", 160f,
                "Radius in meters of the buildable land on newly created islands. 160 is roughly 20 zones. Existing islands keep the radius they were created with.", false, 80f, 220f);
            // Only read when an island is created. A mod requesting an island through the API can ask for its own
            // locations instead; the deny list still applies to those.
            LocationsPerIsland = BindServerConfig("Islands", "Locations Per Island", 0,
                "How many of the island biome's points of interest (dungeons, camps, ruins) are placed on a newly created island, besides its monument. 0 places none. Each needs a free zone on the island's land, so only a few fit. Existing islands are not changed.", false, 0, 8);
            IslandLocationAllowList = BindServerConfig("Islands", "Location Allow List", "",
                "Comma separated location prefab names that new islands pick their locations from, such as Runestone_Boars,TrollCave02. Each island only takes the ones of its own biome. Empty picks from every location of the island's biome that is not denied.");
            IslandLocationDenyList = BindServerConfig("Islands", "Location Deny List",
                "Eikthyrnir,GDKing,Bonemass,Dragonqueen,GoblinKing,Mistlands_DvergrBossEntrance1,FaderLocation,Vendor_BlackForest,BogWitch_Camp,Mistlands_Excavation1,Mistlands_Excavation2,Mistlands_Excavation3",
                "Comma separated location prefab names that are never placed on islands. Boss altars and traders belong in the main world. The Sacrificial Stones (with the boss stones), Hildir's locations and unique locations are never placed on islands whatever this says.", null, true);
            RequirePersonalBossKill = BindServerConfig("Islands", "Require Personal Boss Kill", false,
                "When enabled a player must have personally defeated the boss (not just have the trophy hung) before its island opens for them.");

            BackupBeforeRegen = BindServerConfig("World Regeneration", "Backup Before Regen", true,
                "Copies the world save into BepInEx/config/EternalHall/Backups before a seed change is applied.");
            ShutdownAfterRegenRequest = BindServerConfig("World Regeneration", "Shutdown After Request", false,
                "Saves and shuts the server down after a regeneration is scheduled, so a host that restarts automatically applies it right away.");
            PreserveTombstonesOnRegen = BindServerConfig("World Regeneration", "Preserve Tombstones", true,
                "Main world tombstones survive a regeneration and are moved next to the new Sacrificial Stones.");
            ResetGlobalKeysOnRegen = BindServerConfig("World Regeneration", "Reset Global Keys", false,
                "Clears world progression keys (defeated bosses and similar) when the world is regenerated.");

            // Read whenever a rune is used or its recipe is shown, so changes apply at once. The item itself is
            // always registered, so turning it off never makes runes vanish from chests.
            RuneEnabled = BindServerConfig("Rune of Returning", "Enabled", true,
                "The Rune of Returning can be crafted at a workbench, and runes work. Off removes the recipe and silences runes already made.");
            RuneRecipe = BindServerConfig("Rune of Returning", "Recipe", "HardAntler:1,Ectoplasm:3,Stone:10,TrophyFrostTroll:1",
                "What a Rune of Returning costs at a workbench, as comma separated prefab:amount pairs.");
            RuneActivationSeconds = BindServerConfig("Rune of Returning", "Activation Seconds", 5f,
                "Seconds the rune pulls before it takes the player away. Taking any damage in that time breaks the pull. 0 is at once.", false, 0f, 60f);
            RuneItemRules = BindServerConfig("Rune of Returning", "Item Rules", RuneRuleEverything,
                $"What a player may carry through the rune. {RuneRuleEverything}: anything, ores and metals too. {RuneRulePortal}: the same as a portal, which turns away ores and metals unless the world lets everything through portals.",
                new AcceptableValueList<string>(RuneRuleEverything, RuneRulePortal));
            RuneSickness = BindServerConfig("Rune of Returning", "Transference Sickness", true,
                "Going to an island and back by rune makes the player sick, and no rune will work for them until it passes.");
            RuneSicknessSeconds = BindServerConfig("Rune of Returning", "Sickness Seconds", 300f,
                "How long Transference Sickness lasts, in seconds.", false, 1f, 3600f);

            // How many anchors a world gets and how far apart is fixed when its locations are generated: a new
            // world, an admin's genloc, or a regeneration. Read at startup, when the location is registered.
            AnchorsEnabled = BindServerConfig("Anchors", "Enabled", true,
                "Anchors, rare standing stones in the main world, are placed in newly generated worlds, and players can attune to them so a Rune of Returning can take them there. Off leaves the stones silent.");
            AnchorsPerWorld = BindServerConfig("Anchors", "Anchors Per World", 20,
                "How many anchors a newly generated world gets. Applies after a restart, to worlds whose locations are generated from then on.", false, 0, 200);
            AnchorMinDistance = BindServerConfig("Anchors", "Min Distance", 800f,
                "Meters between anchors. Applies after a restart, to worlds whose locations are generated from then on.", false, 100f, 5000f);
            AnchorMapPin = BindServerConfig("Anchors", "Map Pin", true,
                "Attuning to an anchor puts a pin on the player's map.");
        }

        internal const string RuneRuleEverything = "Everything";
        internal const string RuneRulePortal = "PortalRules";

        // IsAdminOnly is what makes Jotunn sync the server's value to every client.
        private static ConfigEntry<bool> BindServerConfig(string category, string key, bool value, string description) {
            return cfg.Bind(category, key, value,
                new ConfigDescription(description, null, new ConfigurationManagerAttributes { IsAdminOnly = true }));
        }

        private static ConfigEntry<int> BindServerConfig(string category, string key, int value, string description, bool advanced, int valMin, int valMax) {
            return cfg.Bind(category, key, value,
                new ConfigDescription(description,
                new AcceptableValueRange<int>(valMin, valMax),
                new ConfigurationManagerAttributes { IsAdminOnly = true, IsAdvanced = advanced }));
        }

        private static ConfigEntry<float> BindServerConfig(string category, string key, float value, string description, bool advanced, float valMin, float valMax) {
            return cfg.Bind(category, key, value,
                new ConfigDescription(description,
                new AcceptableValueRange<float>(valMin, valMax),
                new ConfigurationManagerAttributes { IsAdminOnly = true, IsAdvanced = advanced }));
        }

        private static ConfigEntry<string> BindServerConfig(string category, string key, string value, string description, AcceptableValueList<string> acceptableValues = null, bool advanced = false) {
            return cfg.Bind(category, key, value,
                new ConfigDescription(description,
                acceptableValues,
                new ConfigurationManagerAttributes { IsAdminOnly = true, IsAdvanced = advanced }));
        }
    }
}
