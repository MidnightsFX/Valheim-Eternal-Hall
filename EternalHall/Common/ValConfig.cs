using BepInEx;
using BepInEx.Configuration;
using Jotunn.Entities;
using Jotunn.Managers;
using Jotunn.Utils;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;

#pragma warning disable IDE0130
namespace EternalHall {
#pragma warning restore IDE0130
    internal class ValConfig {
        public static ConfigFile cfg;
        
        // Add Client sided config entries under here
        public static ConfigEntry<bool> EnableDebugMode;
        public static ConfigEntry<bool> EnableTerminalColors;

        // Add Server synced config entries under here
        public static ConfigEntry<int> InMemoryModificationsPerTick;
        public static ConfigEntry<float> ConfigApplyDelay;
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

        // Derived from the plugin rather than written out, because scripts/RenameSolution.ps1 only
        // rewrites the .sln, .cs, .csproj and AssemblyInfo.cs -- it never touches Common/. A hardcoded
        // literal here means every mod copied from this template ships with its config folder still
        // called "EternalHall". PluginName is rewritten, so deriving it fixes that for free.
        public static readonly string cfgFolder = EternalHall.PluginName;

        public ValConfig(ConfigFile cf) {
            // ensure all the config values are created
            cfg = cf;
            cfg.SaveOnConfigSet = true;
            CreateConfigValues(cf);
            Logger.SetDebugLogging(EnableDebugMode.Value);

            // Watch #1. Registering before ConfigFileWatcher.Initialize() only touches a dictionary, so
            // ordering against YamlConfigManager.Init() does not matter.
            ConfigFileWatcher.Register(cfg.ConfigFilePath, OnMainConfigFileChanged);
        }

        // A client must not reload: Jotunn has already replaced its in-memory values with the server's,
        // and a reload would clobber them with whatever this machine happens to have on disk.
        //
        // Not routed through ConfigChangeDebouncer -- Reload raises SettingChanged per entry, and those
        // are already debounced individually by whichever handler is attached to them.
        private static void OnMainConfigFileChanged(string _) {
            if (ZNet.instance == null || ZNet.instance.IsServer() == false) { return; }
            Logger.LogInfo("Configuration file has been changed, reloading settings.");
            cfg.Reload();
        }

        public static void SaveOnSet(bool enabled) {
            cfg.SaveOnConfigSet = enabled;
            cfg.Save();
        }

        private void CreateConfigValues(ConfigFile Config) {
            // Debugmode
            EnableDebugMode = Config.Bind("Client config", "EnableDebugMode", false,
                new ConfigDescription("Enables Debug logging.",
                null,
                new ConfigurationManagerAttributes { IsAdvanced = true }));
            EnableDebugMode.SettingChanged += Logger.EnableDebugLogging;
            Logger.CheckEnableDebugLogging();

            // Read by TerminalOutput. Only affects what the console shows; the BepInEx log is always
            // written as plain text.
            EnableTerminalColors = Config.Bind("Client config", "EnableTerminalColors", true,
                new ConfigDescription("Colours this mod's console command output by severity.",
                null,
                new ConfigurationManagerAttributes { }));

            // Instantiate server synced config entries here
            InMemoryModificationsPerTick = BindServerConfig("Config", "Updates Per Tick", 20, "Number of updates per tick that are applied when modifying items or pieces.", true, 1, 150);
            ConfigApplyDelay = BindServerConfig("Config", "Config Apply Delay", 1f, "Delay in seconds before a changed config entry is applied in-game. Coalesces a burst of rapid edits (typing, file reloads, server sync) into a single apply. Set to 0 to apply instantly.", true, 0f, 10f);

            // Read by Common/Config/ConfigFileWatcher every frame, so it is bound rather than hardcoded:
            // an admin editing yaml wants a short interval, a busy server wants a long one.
            ConfigPollIntervalSeconds = BindServerConfig("Config", "Config Poll Interval", 30f, "Seconds between checks for edits to this mod's yaml config files and its BepInEx config file. Lower reacts faster to a hand edit, higher does less disk work.", true, 1f, 300f);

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
        }

        // Every overload below marks the entry IsAdminOnly, which is what makes Jotunn's
        // SynchronizationManager push the server's value to every client. Use cfg.Bind directly for
        // anything that is genuinely per-machine (UI, logging, client-side toggles).
        //
        // The numeric overloads come in two shapes: pass a min and max for the common bounded case, or
        // pass an AcceptableValueBase (null for unbounded) when a range is wrong for the setting.

        /// <summary>
        /// Binds a server-synced float array within a shared range.
        /// </summary>
        /// <param name="category">Config file section.</param>
        /// <param name="key">Entry name within the section.</param>
        /// <param name="value">Default value.</param>
        /// <param name="description">Shown in the config file and the Configuration Manager.</param>
        /// <param name="advanced">Hides the entry behind the Advanced toggle.</param>
        /// <param name="valMin">Lowest accepted value.</param>
        /// <param name="valMax">Highest accepted value.</param>
        public static ConfigEntry<float[]> BindServerConfig(string category, string key, float[] value, string description, bool advanced = false, float valMin = 0, float valMax = 150) {
            return cfg.Bind(category, key, value,
                new ConfigDescription(description,
                new AcceptableValueRange<float>(valMin, valMax),
                new ConfigurationManagerAttributes { IsAdminOnly = true, IsAdvanced = advanced })
                );
        }

        /// <summary>
        /// Binds a server-synced bool.
        /// </summary>
        /// <param name="category">Config file section.</param>
        /// <param name="key">Entry name within the section.</param>
        /// <param name="value">Default value.</param>
        /// <param name="description">Shown in the config file and the Configuration Manager.</param>
        /// <param name="acceptableValues">Optional constraint. Normally null for a bool.</param>
        /// <param name="advanced">Hides the entry behind the Advanced toggle.</param>
        public static ConfigEntry<bool> BindServerConfig(string category, string key, bool value, string description, AcceptableValueBase acceptableValues = null, bool advanced = false) {
            return cfg.Bind(category, key, value,
                new ConfigDescription(description,
                    acceptableValues,
                new ConfigurationManagerAttributes { IsAdminOnly = true, IsAdvanced = advanced })
                );
        }

        /// <summary>
        /// Binds a server-synced int constrained to a range.
        /// </summary>
        /// <param name="category">Config file section.</param>
        /// <param name="key">Entry name within the section.</param>
        /// <param name="value">Default value.</param>
        /// <param name="description">Shown in the config file and the Configuration Manager.</param>
        /// <param name="advanced">Hides the entry behind the Advanced toggle.</param>
        /// <param name="valMin">Lowest accepted value.</param>
        /// <param name="valMax">Highest accepted value.</param>
        public static ConfigEntry<int> BindServerConfig(string category, string key, int value, string description, bool advanced = false, int valMin = 0, int valMax = 150) {
            return cfg.Bind(category, key, value,
                new ConfigDescription(description,
                new AcceptableValueRange<int>(valMin, valMax),
                new ConfigurationManagerAttributes { IsAdminOnly = true, IsAdvanced = advanced })
                );
        }

        /// <summary>
        /// Binds a server-synced int with an explicit constraint. Pass null for an unbounded value.
        /// </summary>
        /// <param name="category">Config file section.</param>
        /// <param name="key">Entry name within the section.</param>
        /// <param name="value">Default value.</param>
        /// <param name="description">Shown in the config file and the Configuration Manager.</param>
        /// <param name="acceptableValues">Constraint to apply, or null for no constraint.</param>
        /// <param name="advanced">Hides the entry behind the Advanced toggle.</param>
        public static ConfigEntry<int> BindServerConfig(string category, string key, int value, string description, AcceptableValueBase acceptableValues, bool advanced = false) {
            return cfg.Bind(category, key, value,
                new ConfigDescription(description,
                acceptableValues,
                new ConfigurationManagerAttributes { IsAdminOnly = true, IsAdvanced = advanced })
                );
        }

        /// <summary>
        /// Binds a server-synced float constrained to a range.
        /// </summary>
        /// <param name="category">Config file section.</param>
        /// <param name="key">Entry name within the section.</param>
        /// <param name="value">Default value.</param>
        /// <param name="description">Shown in the config file and the Configuration Manager.</param>
        /// <param name="advanced">Hides the entry behind the Advanced toggle.</param>
        /// <param name="valMin">Lowest accepted value.</param>
        /// <param name="valMax">Highest accepted value.</param>
        public static ConfigEntry<float> BindServerConfig(string category, string key, float value, string description, bool advanced = false, float valMin = 0, float valMax = 150) {
            return cfg.Bind(category, key, value,
                new ConfigDescription(description,
                new AcceptableValueRange<float>(valMin, valMax),
                new ConfigurationManagerAttributes { IsAdminOnly = true, IsAdvanced = advanced })
                );
        }

        /// <summary>
        /// Binds a server-synced float with an explicit constraint. Pass null for an unbounded value.
        /// </summary>
        /// <param name="category">Config file section.</param>
        /// <param name="key">Entry name within the section.</param>
        /// <param name="value">Default value.</param>
        /// <param name="description">Shown in the config file and the Configuration Manager.</param>
        /// <param name="acceptableValues">Constraint to apply, or null for no constraint.</param>
        /// <param name="advanced">Hides the entry behind the Advanced toggle.</param>
        public static ConfigEntry<float> BindServerConfig(string category, string key, float value, string description, AcceptableValueBase acceptableValues, bool advanced = false) {
            return cfg.Bind(category, key, value,
                new ConfigDescription(description,
                acceptableValues,
                new ConfigurationManagerAttributes { IsAdminOnly = true, IsAdvanced = advanced })
                );
        }

        /// <summary>
        /// Binds a server-synced string, optionally restricted to a fixed list of values.
        /// </summary>
        /// <param name="category">Config file section.</param>
        /// <param name="key">Entry name within the section.</param>
        /// <param name="value">Default value.</param>
        /// <param name="description">Shown in the config file and the Configuration Manager.</param>
        /// <param name="acceptableValues">Allowed values, or null to accept anything.</param>
        /// <param name="advanced">Hides the entry behind the Advanced toggle.</param>
        public static ConfigEntry<string> BindServerConfig(string category, string key, string value, string description, AcceptableValueList<string> acceptableValues = null, bool advanced = false) {
            return cfg.Bind(category, key, value,
                new ConfigDescription(
                    description,
                    acceptableValues,
                new ConfigurationManagerAttributes { IsAdminOnly = true, IsAdvanced = advanced })
                );
        }
    }
}
