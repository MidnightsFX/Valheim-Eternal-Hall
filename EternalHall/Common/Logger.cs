using BepInEx.Logging;

#pragma warning disable IDE0130
namespace EternalHall {
#pragma warning restore IDE0130
    internal class Logger {
        public static LogLevel Level = LogLevel.Info;

        public static void SetDebugLogging(bool state) {
            Level = state ? LogLevel.Debug : LogLevel.Info;
        }

        public static void LogDebug(string message) {
            if (Level >= LogLevel.Debug) {
                EternalHall.Log.LogInfo("[DEBUG]" + message);
            }
        }

        public static void LogInfo(string message) {
            if (Level >= LogLevel.Info) {
                EternalHall.Log.LogInfo(message);
            }
        }

        public static void LogWarning(string message) {
            if (Level >= LogLevel.Warning) {
                EternalHall.Log.LogWarning(message);
            }
        }

        public static void LogError(string message) {
            if (Level >= LogLevel.Error) {
                EternalHall.Log.LogError(message);
            }
        }
    }
}
