using BepInEx;
using BepInEx.Logging;
using EternalHall.Common;
using EternalHall.modules.Islands;
using HarmonyLib;
using Jotunn.Entities;
using Jotunn.Managers;
using Jotunn.Utils;
using System.Reflection;

namespace EternalHall
{
    [BepInPlugin(PluginGUID, PluginName, PluginVersion)]
    [BepInDependency(Jotunn.Main.ModGuid)]
    // Island terrain is generated on every machine from the shared island registry, so a client without
    // the mod would see an empty ocean where everyone else sees land.
    [NetworkCompatibility(CompatibilityLevel.EveryoneMustHaveMod, VersionStrictness.Minor)]
    internal class EternalHall : BaseUnityPlugin
    {
        public const string PluginGUID = "MidnightsFX.EternalHall";
        public const string PluginName = "EternalHall";
        public const string PluginVersion = "0.1.0";

        internal static ManualLogSource Log;
        internal ValConfig cfg;
        // Assigned in Awake, not a static initializer: Jotunn attributes a localization (and anything
        // registered alongside it) to whichever mod is loading when it is created, and a static
        // initializer can run while Jotunn itself is still the one loading.
        public static CustomLocalization Localization;
        // No asset bundle ships yet; the island monument is cloned from vanilla. Kept for the template's
        // piece and item helpers, which load from it.
        public static UnityEngine.AssetBundle EmbeddedResourceBundle;

        public void Awake() {
            Log = this.Logger;
            cfg = new ValConfig(Config);
            Localization = LocalizationManager.Instance.GetLocalization();

            // All startup hooks should go after the config & Logger have been wired up
            LocalizationLoader.AddLocalizations();

            // Console commands. Registered here rather than from a Terminal/Console hook so the command
            // table also exists on a dedicated server, which never builds either. See Common/Terminal.
            TerminalManager.Init();

            // Yaml configs. After ValConfig, which owns cfgFolder and the poll/apply intervals this reads.
            YamlConfigManager.Init();

            // The monument prefab and its location wrapper need vanilla prefabs to clone from.
            IslandMonument.Init();

            Harmony.CreateAndPatchAll(Assembly.GetExecutingAssembly(), PluginGUID);

            // Configs are not written until after they are all wired up, they exist in memory before this.
            // Flushing all of the configs at once is a significant speedup in mod load time
            ValConfig.SaveOnSet(true);
        }
    }
}
