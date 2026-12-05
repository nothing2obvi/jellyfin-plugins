using System.Text.Json;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.Dlna;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.LiveTVOptimize.Startup;

internal static class FreshProbePolicy
{
    public static MediaInfoRequest? Prepare(MediaInfoRequest request, int budgetMs)
    {
        var source = request.MediaSource;
        if (request.MediaType != DlnaProfileType.Video || request.ExtractChapters || !StartupPolicy.HttpLiveSource(source)) return null;
        // A .nut path is a candidate, never proof of its contents. Validate the actual probe
        // result before core can cache or normalize it; another format falls back normally.
        var nut = string.Equals(source.Container, "nut", StringComparison.OrdinalIgnoreCase)
            || (string.IsNullOrEmpty(source.Container) && Uri.TryCreate(source.Path, UriKind.Absolute, out var uri)
                && uri.Scheme is "http" or "https" && uri.AbsolutePath.EndsWith(".nut", StringComparison.OrdinalIgnoreCase));
        if (!nut) return null;
        var budget = Math.Clamp(budgetMs, 250, 3000);
        if (source.AnalyzeDurationMs is > 0 && source.AnalyzeDurationMs <= budget) return null;
        var input = JsonSerializer.Deserialize<MediaSourceInfo>(JsonSerializer.Serialize(source))!;
        input.AnalyzeDurationMs = budget;
        return new MediaInfoRequest { MediaSource = input, MediaType = request.MediaType, ExtractChapters = request.ExtractChapters };
    }

    public static void Validate(MediaSourceInfo result, MediaSourceInfo expected)
    {
        if (!string.Equals(result.Container, "nut", StringComparison.OrdinalIgnoreCase)
            || !StartupPolicy.CompleteMetadata(result)
            || result.MediaStreams.Any(s => s.Index < 0 || string.IsNullOrWhiteSpace(s.Codec)
                || (s.Type == MediaStreamType.Video && (s.Width is not > 0 || s.Height is not > 0 || s.Codec is not ("h264" or "hevc")))
                || (s.Type == MediaStreamType.Audio && (s.Channels is not > 0 || s.SampleRate is not > 0))))
            throw new InvalidDataException("Fast NUT probe returned unsupported or incomplete metadata");
        foreach (var group in expected.MediaStreams.GroupBy(s => s.Type))
            if (result.MediaStreams.Count(s => s.Type == group.Key) < group.Count())
                throw new InvalidDataException("Fast NUT probe did not retain the advertised track count");
        foreach (var stream in expected.MediaStreams.Where(s => s.Index >= 0 && !string.IsNullOrWhiteSpace(s.Codec)))
            if (!result.MediaStreams.Any(s => s.Index == stream.Index && s.Type == stream.Type && s.Codec == stream.Codec))
                throw new InvalidDataException("Fast NUT probe did not retain an advertised track");
        // NUT declares tracks in its headers. Keep the full returned result, including
        // alternate audio, subtitles and attachments. Never synthesize absent tracks.
    }
}
