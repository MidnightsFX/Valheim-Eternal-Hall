using Jotunn.Entities;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

namespace EternalHall.Common {
    internal static class LocalizationLoader {

        internal static string LocalizationFolder = "Localizations";

        // Loads the embedded Localizations/<Language>.json files, named as Jotunn's language list names them. Each is
        // also written to BepInEx/config/EternalHall/Localizations, where a server owner can edit the text: an edited
        // file is kept, gaining keys an update adds and losing keys it drops.
        internal static void AddLocalizations() {
            CustomLocalization Localization = EternalHall.Localization;

            var translationFolder = Path.Combine(BepInEx.Paths.ConfigPath, ValConfig.cfgFolder, LocalizationFolder);
            Directory.CreateDirectory(translationFolder);
            foreach (string embeddedResource in Assembly.GetExecutingAssembly().GetManifestResourceNames()) {
                if (!embeddedResource.Contains(LocalizationFolder)) { continue; }

                string localization = ReadEmbeddedResourceFile(embeddedResource);
                // The files may hold // comments, which are not JSON.
                string cleaned_localization = Regex.Replace(localization, @"\/\/.*", "");
                Dictionary<string, string> internal_localization = SimpleJson.SimpleJson.DeserializeObject<Dictionary<string, string>>(cleaned_localization);
                // EternalHall.Localizations.English.json
                var localization_name = embeddedResource.Split('.');
                if (File.Exists($"{translationFolder}/{localization_name[2]}.json")) {
                    string cached_translation_file = File.ReadAllText($"{translationFolder}/{localization_name[2]}.json");
                    try {
                        Dictionary<string, string> cached_localization = SimpleJson.SimpleJson.DeserializeObject<Dictionary<string, string>>(cached_translation_file);
                        UpdateLocalizationWithMissingKeys(internal_localization, cached_localization);
                        Logger.LogDebug($"Reading {translationFolder}/{localization_name[2]}.json");
                        File.WriteAllText($"{translationFolder}/{localization_name[2]}.json", SimpleJson.SimpleJson.SerializeObject(cached_localization));
                        string updated_local_translation = File.ReadAllText($"{translationFolder}/{localization_name[2]}.json");
                        Localization.AddJsonFile(localization_name[2], updated_local_translation);
                    } catch {
                        File.WriteAllText($"{translationFolder}/{localization_name[2]}.json", cleaned_localization);
                        Logger.LogDebug($"Reading {embeddedResource}");
                        Localization.AddJsonFile(localization_name[2], cleaned_localization);
                    }
                } else {
                    File.WriteAllText($"{translationFolder}/{localization_name[2]}.json", cleaned_localization);
                    Logger.LogDebug($"Reading {embeddedResource}");
                    Localization.AddJsonFile(localization_name[2], cleaned_localization);
                }
                Logger.LogDebug($"Added localization: '{localization_name[2]}'");
            }
        }

        private static Dictionary<string, string> UpdateLocalizationWithMissingKeys(Dictionary<string, string> internal_localization, Dictionary<string, string> cached_localization) {
            if (internal_localization.Keys != cached_localization.Keys) {
                List<string> extra_keys = cached_localization.Keys.ToList();
                foreach (KeyValuePair<string, string> entry in internal_localization) {
                    extra_keys.Remove(entry.Key);
                    if (!cached_localization.ContainsKey(entry.Key)) {
                        Logger.LogDebug($"Adding missing localization key {entry.Key}");
                        cached_localization.Add(entry.Key, entry.Value);
                    }
                }
                if (extra_keys.Count > 0) {
                    Logger.LogDebug($"Removing extra keys {string.Join(",", extra_keys)}.");
                    foreach (string key in extra_keys) {
                        cached_localization.Remove(key);
                    }
                }
            }
            return cached_localization;
        }

        private static string ReadEmbeddedResourceFile(string filename) {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(filename);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
    }
}
