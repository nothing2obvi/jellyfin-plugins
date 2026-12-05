using Jellyfin.Plugin.LiveTVOptimize.Configuration;
using Jellyfin.Plugin.LiveTVOptimize.Startup;
using MediaBrowser.Model.Entities;

namespace LiveTVOptimize.Tests;

public sealed class PolicyTests
{
    [Theory]
    [InlineData("12.4.0", true)]
    [InlineData("12.4.1", true)]
    [InlineData("12.3.0", false)]
    [InlineData("13.0.0", false)]
    public void VersionGateIsNarrow(string version, bool allowed) => Assert.Equal(allowed, StartupPolicy.SupportedVersion(new(version)));

    [Theory]
    [InlineData("Mozilla Chrome/158.0 Safari/537", true)]
    [InlineData("Firefox/145.0", true)]
    [InlineData("Version/18.0 Safari/605.1", false)]
    [InlineData("iPhone CriOS/158.0", false)]
    [InlineData("unknown", false)]
    public void DefaultClientPolicyProtectsNativePlayers(string agent, bool allowed) => Assert.Equal(allowed, StartupPolicy.CompatibleClient(agent, false));

    [Fact]
    public void AnalysisOptionsPreserveHeadersAndOtherArguments()
    {
        const string input = "-analyzeduration 3000000 -probesize 1G -headers \"X-Test: -probesize 99 -analyzeduration 99\" -re -fflags +genpts";
        var output = StartupPolicy.LimitAnalysis(input, new());
        Assert.Equal("-analyzeduration 1000000 -probesize 1048576 -headers \"X-Test: -probesize 99 -analyzeduration 99\" -re -fflags +genpts", output);
        Assert.Equal(output, StartupPolicy.LimitAnalysis(output, new()));
    }

    [Fact]
    public void QuotedHeadersAreNotParsedAsOptions()
    {
        var output = StartupPolicy.LimitAnalysis("-headers \"X-Token: -probesize 99\"", new());
        Assert.Contains("\"X-Token: -probesize 99\"", output);
        Assert.EndsWith("-analyzeduration 1000000 -probesize 1048576", output);
    }

    [Fact]
    public void ExistingLowerAndUnknownBudgetsRemainUnchanged()
    {
        const string input = "-analyzeduration 500000 -probesize 128K";
        Assert.Equal(input, StartupPolicy.LimitAnalysis(input, new()));
        Assert.Contains("-probesize invalid", StartupPolicy.LimitAnalysis("-probesize invalid", new()));
    }

    [Fact]
    public void MultiTrackAndSubtitleSourcesKeepNormalInputAnalysis()
    {
        var source = TestSources.Live();
        Assert.True(StartupPolicy.FastAnalysisEligible(source));
        source.MediaStreams = TestSources.Info(true).MediaStreams;
        Assert.False(StartupPolicy.FastAnalysisEligible(source));
        source.MediaStreams = TestSources.Info().MediaStreams.Concat([new MediaBrowser.Model.Entities.MediaStream
            { Index = 2, Type = MediaStreamType.Audio, Codec = "aac", Channels = 2, SampleRate = 48000 }]).ToList();
        Assert.False(StartupPolicy.FastAnalysisEligible(source));
        source.IsInfiniteStream = false;
        Assert.False(StartupPolicy.FastAnalysisEligible(source));
    }

    [Fact]
    public void ChannelListsMatchGuidIdentityOnly()
    {
        var id = Guid.NewGuid();
        Assert.True(StartupPolicy.ContainsChannel("bad,\n" + id.ToString("N"), id));
        Assert.False(StartupPolicy.ContainsChannel("http://example/" + id, id));
    }

    [Fact]
    public void UnknownTsIndexesKeepNormalAnalysis()
    {
        var source = TestSources.Live();
        source.Container = "mpegts";
        source.MediaStreams[0].Index = -1;
        Assert.False(StartupPolicy.FastAnalysisEligible(source));
        source.MediaStreams[0].Index = 0;
        Assert.True(StartupPolicy.FastAnalysisEligible(source));
    }
}
