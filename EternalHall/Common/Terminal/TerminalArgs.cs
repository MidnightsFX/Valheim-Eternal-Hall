using System.Linq;

#pragma warning disable IDE0130
namespace EternalHall {
#pragma warning restore IDE0130

    internal static class TerminalArgs {
        internal static string GetString(this string[] args, int index, string fallback = "") {
            if (args == null || args.Length <= index) { return fallback; }
            return args[index];
        }

        // Everything from `index` on, joined back together, for a trailing argument with spaces in it.
        internal static string GetStringFrom(this string[] args, int index, string fallback = "") {
            if (args == null || args.Length <= index) { return fallback; }
            return string.Join(" ", args.Skip(index));
        }
    }
}
