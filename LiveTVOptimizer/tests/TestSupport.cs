using System.Reflection;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.MediaInfo;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace LiveTVOptimize.Tests;

public class InterfaceProxy<T> : DispatchProxy where T : class
{
    public Func<MethodInfo, object?[]?, object?> Handler = (_, _) => null;
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => Handler(targetMethod!, args);
    public static T Create(Func<MethodInfo, object?[]?, object?> handler)
    {
        var proxy = DispatchProxy.Create<T, InterfaceProxy<T>>();
        ((InterfaceProxy<T>)(object)proxy).Handler = handler;
        return proxy;
    }
}

internal static class TestSources
{
    public static MediaInfo Info(bool subtitles = false) => new()
    {
        Container = "nut", MediaStreams = new List<MediaStream>
        {
            new() { Index = 0, Type = MediaStreamType.Video, Codec = "h264", Width = 1920, Height = 1080 },
            new() { Index = 1, Type = MediaStreamType.Audio, Codec = "aac", Channels = 2, SampleRate = 48000, Language = "eng" }
        }.Concat(subtitles ? [new MediaStream { Index = 2, Type = MediaStreamType.Subtitle, Codec = "subrip", Language = "spa" }] : []).ToList()
    };
    public static MediaSourceInfo Live() => new()
    {
        Id = "stable-source", Protocol = MediaProtocol.Http, Path = "http://example.invalid/stream?token=secret",
        IsInfiniteStream = true, Container = "nut", LiveStreamId = "opaque-id", OpenToken = "opaque-token", AnalyzeDurationMs = 3000,
        MediaStreams = Info().MediaStreams
    };
    public static IMediaEncoder Encoder(Func<Task<MediaInfo>> probe) => InterfaceProxy<IMediaEncoder>.Create((method, _) =>
        method.Name == "GetMediaInfo" ? probe() : throw new NotSupportedException(method.Name));
}
