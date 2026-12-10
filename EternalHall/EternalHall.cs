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

        public void Awake() {
            Log = this.Logger;
            cfg = new ValConfig(Config);
            Localization = LocalizationManager.Instance.GetLocalization();
            LocalizationLoader.AddLocalizations();

            // Registered here rather than from a Terminal or Console hook, so the command table also
            // exists on a dedicated server, which never builds either.
            TerminalManager.Init();

            IslandMonument.Init();
            modules.Rune.RuneItem.Init();
            modules.Anchors.AnchorLocation.Init();
            modules.Anchors.AnchorRegistry.Init();

            Harmony.CreateAndPatchAll(Assembly.GetExecutingAssembly(), PluginGUID);

            Config.SaveOnConfigSet = true;
            Config.Save();
            ConfigFileWatcher.Watch(Config.ConfigFilePath);
        }
    }
}
