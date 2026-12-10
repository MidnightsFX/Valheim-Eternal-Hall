using System;
using System.IO;
using UnityEngine;

#pragma warning disable IDE0130
namespace EternalHall {
#pragma warning restore IDE0130

    // Reloads the mod's BepInEx config file on the server when an admin edits it, so the change is synced to everyone
    // without a restart.
    //
    // Polls the file's write time and length rather than using FileSystemWatcher, which raises several events for one
    // save and raises them off Unity's main thread. The poll runs in the main menu too, where ZNet.instance is null.
    internal class ConfigFileWatcher : MonoBehaviour {
        private string path;
        private DateTime lastWrite;
        private long length;
        private float nextPoll;

        internal static void Watch(string fullPath) {
            GameObject go = new GameObject(EternalHall.PluginName + "_ConfigFileWatcher");
            DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            ConfigFileWatcher watcher = go.AddComponent<ConfigFileWatcher>();
            watcher.path = fullPath;
            watcher.Stamp(out watcher.lastWrite, out watcher.length);
        }

        private void Stamp(out DateTime write, out long size) {
            FileInfo info = new FileInfo(path);
            write = info.Exists ? info.LastWriteTimeUtc : DateTime.MinValue;
            size = info.Exists ? info.Length : 0;
        }

        public void Update() {
            if (Time.unscaledTime < nextPoll) { return; }
            nextPoll = Time.unscaledTime + ValConfig.ConfigPollIntervalSeconds.Value;

            Stamp(out DateTime write, out long size);
            if (write == lastWrite && size == length) { return; }
            lastWrite = write;
            length = size;

            // A client must not reload: Jotunn has already replaced its values with the server's, and a reload would
            // overwrite them with whatever this machine has on disk.
            if (ZNet.instance == null || ZNet.instance.IsServer() == false) { return; }
            Logger.LogInfo("Configuration file has been changed, reloading settings.");
            try {
                ValConfig.cfg.Reload();
            } catch (Exception e) {
                Logger.LogWarning($"Could not reload {path}: {e.Message}");
            }
        }
    }
}
