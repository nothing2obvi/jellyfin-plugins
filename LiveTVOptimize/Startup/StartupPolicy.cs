using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Jellyfin.Plugin.LiveTVOptimize.Configuration;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.MediaInfo;

namespace Jellyfin.Plugin.LiveTVOptimize.Startup;

internal static class StartupPolicy
{
    public static bool SupportedVersion(Version version) => version.Major == 12 && version.Minor == 4;
    public static bool ContainsChannel(string? ids, Guid id) =>
        (ids ?? string.Empty).Split([',', ';', '\r', '\n', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Any(s => Guid.TryParse(s, out var parsed) && parsed == id);

    public static bool HttpLiveSource(MediaSourceInfo? source) => source is
        { IsInfiniteStream: true, Protocol: MediaProtocol.Http } && !source.RequiresLooping;

    public static bool CompleteMetadata(MediaSourceInfo source) =>
        !string.IsNullOrWhiteSpace(source.Container)
        && source.MediaStreams.Any(s => s.Type == MediaStreamType.Video && !string.IsNullOrWhiteSpace(s.Codec) && s.Width > 0 && s.Height > 0)
        && source.MediaStreams.Any(s => s.Type == MediaStreamType.Audio && !string.IsNullOrWhiteSpace(s.Codec) && s.SampleRate > 0 && s.Channels > 0);

    public static bool FastAnalysisEligible(MediaSourceInfo source) => HttpLiveSource(source) && CompleteMetadata(source)
        && source.Container?.Split(',').Any(c => c is "nut" or "mpegts" or "ts") == true
        && source.MediaStreams.Where(s => s.Type == MediaStreamType.Video).All(s => s.Codec is "h264" or "hevc")
        && source.MediaStreams.Count(s => s.Type == MediaStreamType.Video) == 1
        && source.MediaStreams.Count(s => s.Type == MediaStreamType.Audio) == 1
        // TS program maps/track indexes may change; stock cached metadata intentionally has unknown indexes.
        // NUT carries its stream descriptors in headers. TS needs an actually known layout as well.
        && (source.Container == "nut" || source.MediaStreams.All(s => s.Index >= 0))
        && !source.MediaStreams.Any(s => s.Type == MediaStreamType.Subtitle);

    public static bool CompatibleClient(string userAgent, bool otherClients)
    {
        if (otherClients) return true;
        if (userAgent.Contains("iPhone", StringComparison.OrdinalIgnoreCase)
            || userAgent.Contains("iPad", StringComparison.OrdinalIgnoreCase)
            || userAgent.Contains("AppleTV", StringComparison.OrdinalIgnoreCase)) return false;
        return new[] { "Chrome/", "Chromium/", "Firefox/", "Edg/" }.Any(s => userAgent.Contains(s, StringComparison.OrdinalIgnoreCase));
    }

    public static int Shorter(int? original, int requested, int maximum) => original is > 0
        ? Math.Min(original.Value, Math.Clamp(requested, 1, maximum)) : Math.Clamp(requested, 1, maximum);

    public static string Key(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    // Touch only standalone numeric options, never headers, URLs, timestamps, codecs or mapping.
    public static string LimitAnalysis(string arguments, PluginConfiguration config)
    {
        arguments = LimitOption(arguments, "analyzeduration", Math.Clamp(config.AnalyzeDurationMs, 250, 10000) * 1000L);
        return LimitOption(arguments, "probesize", Math.Clamp(config.ProbeSizeBytes, 32768, 100_000_000));
    }

    private static string LimitOption(string arguments, string name, long limit)
    {
        // Tokenize quotes so a header's contents cannot be mistaken for an FFmpeg option.
        var tokens = Regex.Matches(arguments, "\"(?:\\\\.|[^\"\\\\])*\"|'[^']*'|[^\\s]+", RegexOptions.CultureInvariant);
        for (var i = 0; i + 1 < tokens.Count; i++)
        {
            if (tokens[i].Value != "-" + name) continue;
            var token = tokens[i + 1];
            if (!TryBudget(token.Value, out var existing)) return arguments;
            if (existing > 0 && existing <= limit) return arguments;
            return arguments[..token.Index] + limit.ToString(CultureInfo.InvariantCulture) + arguments[(token.Index + token.Length)..];
        }
        return arguments + " -" + name + " " + limit.ToString(CultureInfo.InvariantCulture);
    }

    private static bool TryBudget(string value, out double result)
    {
        result = 0;
        if (value.Length == 0) return false;
        var suffix = value[^1];
        var factor = suffix switch { 'k' => 1000d, 'K' => 1000d, 'M' => 1_000_000d, 'G' => 1_000_000_000d, _ => 1d };
        var number = factor == 1 ? value : value[..^1];
        if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out result) || !double.IsFinite(result) || result < 0) return false;
        result *= factor;
        return true;
    }
}
