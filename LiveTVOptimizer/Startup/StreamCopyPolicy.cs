using System.Globalization;
using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.LiveTVOptimize.Startup;

internal static class StreamCopyPolicy
{
    public static string InitialBurst(string arguments, int seconds)
    {
        var tokens = Regex.Matches(arguments, "\"(?:\\\\.|[^\"\\\\])*\"|'[^']*'|[^\\s]+", RegexOptions.CultureInvariant)
            .Select(m => m.Value).ToArray();
        if (tokens.Contains("-readrate_initial_burst")) return arguments;
        var readrate = Array.IndexOf(tokens, "-readrate");
        if (readrate >= 0)
        {
            if (readrate + 1 >= tokens.Length || !double.TryParse(tokens[readrate + 1], NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var rate) || rate != 1) return arguments;
        }
        else if (!tokens.Contains("-re")) return arguments;
        // Keep native steady-state pacing, catchup, timestamps, codec selection and mappings.
        return arguments + " -readrate_initial_burst " + Math.Clamp(seconds, 1, 6).ToString(CultureInfo.InvariantCulture);
    }
}
