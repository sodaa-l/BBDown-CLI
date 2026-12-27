using System.Net;

using BBDown.Core;
using BBDown.Core.Cli;
using BBDown.Core.Util;

namespace BbdownCli.Tests;

public sealed class TrackFormatIdTests
{
    [Fact]
    public void VideoFormatId_DistinguishesBandwidthAndCodec()
    {
        Assert.Equal("v80_avc_2400", TrackFormatId.ForVideo("80", "AVC", 2400));
        Assert.Equal("v80_avc_3100", TrackFormatId.ForVideo("80", "AVC", 3100));
        Assert.Equal("v80_hevc_2400", TrackFormatId.ForVideo("80", "HEVC", 2400));
        Assert.NotEqual(
            TrackFormatId.ForVideo("80", "AVC", 2400),
            TrackFormatId.ForVideo("80", "AVC", 3100));
    }

    [Fact]
    public void AudioFormatId_UsesNormalizedCodecSlug()
    {
        Assert.Equal("a30280_m4a_192", TrackFormatId.ForAudio("30280", "M4A", 192));
        Assert.Equal("a30250_eac3_448", TrackFormatId.ForAudio("30250", "E-AC-3", 448));
        Assert.Equal("a30251_flac_999", TrackFormatId.ForAudio("30251", "FLAC", 999));
    }

    [Theory]
    [InlineData("durl_80", "80")]
    [InlineData("DURL_127", "127")]
    [InlineData("durl_", null)]
    [InlineData("durl_8a", null)]
    [InlineData("v80_avc_100", null)]
    [InlineData(null, null)]
    public void ParseDurlQuality_OnlyAcceptsDurlWithDigits(string? input, string? expected)
    {
        Assert.Equal(expected, TrackFormatId.ParseDurlQuality(input));
    }

    [Fact]
    public void DurlFormatId_IsStable()
    {
        Assert.Equal("durl_64", TrackFormatId.ForDurl("64"));
    }
}

public sealed class SubtitleConversionTests
{
    private const string SampleJson = """
        {"body":[{"from":1.5,"to":3.25,"content":"第一行\n第二行"},{"from":65,"to":67,"content":"a-->b"},{"from":0,"to":1,"content":"   "}]}
        """;

    [Fact]
    public void ConvertToSrt_EscapesArrowsAndKeepsMultiLineContent()
    {
        var srt = CliSupport.ConvertSubtitleJson(SampleJson, "srt");
        Assert.Contains("1\n00:00:01,500 --> 00:00:03,250\n第一行\n第二行", srt);
        Assert.Contains("00:01:05,000 --> 00:01:07,000\na—>b", srt);
        Assert.DoesNotContain("3\n", srt);
    }

    [Fact]
    public void ConvertToVtt_HasHeaderAndDotMillis()
    {
        var vtt = CliSupport.ConvertSubtitleJson(SampleJson, "vtt");
        Assert.StartsWith("WEBVTT\n\n", vtt, StringComparison.Ordinal);
        Assert.Contains("00:00:01.500 --> 00:00:03.250\n第一行\n第二行", vtt);
        Assert.Contains("00:01:05.000 --> 00:01:07.000\na-->b", vtt);
    }

    [Fact]
    public void ConvertToTxt_OneCuePerLine()
    {
        var txt = CliSupport.ConvertSubtitleJson(SampleJson, "txt");
        Assert.Equal("第一行 第二行\na-->b\n", txt.Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    [Fact]
    public void Convert_UnknownFormatThrows()
    {
        Assert.Throws<ArgumentException>(() => CliSupport.ConvertSubtitleJson(SampleJson, "ass"));
    }
}

public sealed class ArgParserTests
{
    [Fact]
    public void Parse_CollectsFlagsValuesAndRepeatedOptions()
    {
        var parsed = ArgParser.Parse(
            ["BV1xx411c7Xg", "--json", "--video-format", "v80_avc_2400", "--subtitle=zh-CN", "--subtitle", "ai-zh", "-o", "out"],
            ArgParser.DownloadFlags,
            ArgParser.DownloadValues);

        Assert.Equal("BV1xx411c7Xg", parsed.RequireInput( ));
        Assert.True(parsed.HasFlag("json"));
        Assert.Equal("v80_avc_2400", parsed.Get("video-format"));
        Assert.Equal("out", parsed.Get("output-dir"));
        Assert.Equal(["zh-CN", "ai-zh"], parsed.GetList("subtitle"));
    }

    [Fact]
    public void Parse_UnknownOptionThrowsUsage()
    {
        var ex = Assert.Throws<CliUsageException>(() => ArgParser.Parse(["--bogus"], ArgParser.ResolveFlags, ArgParser.ResolveValues));
        Assert.Contains("--bogus", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_MissingValueThrowsUsage()
    {
        Assert.Throws<CliUsageException>(() => ArgParser.Parse(["--video-format"], ArgParser.DownloadFlags, ArgParser.DownloadValues));
    }

    [Fact]
    public void SplitCommaList_HandlesCommaAndFullWidthComma()
    {
        Assert.Equal(["zh-CN", "ai-zh", "en"], ArgParser.SplitCommaList(["zh-CN, ai-zh，en"]));
    }
}

public sealed class ErrorMappingTests
{
    [Fact]
    public void ApiAuthError_MapsToExit3()
    {
        var mapped = ErrorMapping.Map(new ApiException(-101, "账号未登录"), CancellationToken.None);
        Assert.Equal(ErrorMapping.AuthRequired, mapped.ExitCode);
        Assert.Equal("auth_required", mapped.Category);
    }

    [Fact]
    public void RiskControl_MapsToExit4()
    {
        var mapped = ErrorMapping.Map(new ApiException(-352, "风控拦截"), CancellationToken.None);
        Assert.Equal(ErrorMapping.RiskControl, mapped.ExitCode);
        Assert.True(mapped.Retryable);
    }

    [Fact]
    public void Http412_MapsToRiskControl()
    {
        var ex = new HttpRequestException("Precondition Failed", null, HttpStatusCode.PreconditionFailed);
        var mapped = ErrorMapping.Map(ex, CancellationToken.None);
        Assert.Equal(ErrorMapping.RiskControl, mapped.ExitCode);
    }

    [Fact]
    public void MissingFfmpeg_MapsToDependencyMissing()
    {
        var mapped = ErrorMapping.Map(new InvalidOperationException("找不到可执行的 ffmpeg 文件"), CancellationToken.None);
        Assert.Equal(ErrorMapping.DependencyMissing, mapped.ExitCode);
    }

    [Fact]
    public void Usage_MapsToExit2()
    {
        var mapped = ErrorMapping.Map(new CliUsageException("缺少输入"), CancellationToken.None);
        Assert.Equal(ErrorMapping.Usage, mapped.ExitCode);
    }

    [Fact]
    public void Cancelled_MapsToExit130()
    {
        using var cts = new CancellationTokenSource( );
        cts.Cancel( );
        var mapped = ErrorMapping.Map(new OperationCanceledException( ), cts.Token);
        Assert.Equal(ErrorMapping.Cancelled, mapped.ExitCode);
        Assert.Equal("cancelled", mapped.Category);
    }

    [Fact]
    public void AggregateWithRestrictedAndPreview_MapsToResourceUnavailable()
    {
        var ex = new AggregateException(
            new BBDown.Core.PreviewOnlyException("试看片段"),
            new InvalidOperationException("其他失败"));
        var mapped = ErrorMapping.Map(ex, CancellationToken.None);
        Assert.Equal(ErrorMapping.ResourceUnavailable, mapped.ExitCode);
    }
}

public sealed class OutputRedactionTests
{
    [Fact]
    public void Redact_MasksCookieAndSecretPairs()
    {
        var host = new OutputHost(false);
        host.SetCookieSecret("SESSDATA=abc123; bili_jct=def456");
        var text = host.Redact("cookie=SESSDATA=abc123; bili_jct=def456 url?access_key=tk&x=1");
        Assert.DoesNotContain("abc123", text, StringComparison.Ordinal);
        Assert.DoesNotContain("def456", text, StringComparison.Ordinal);
        Assert.DoesNotContain("tk", text, StringComparison.Ordinal);
        Assert.Contains("[redacted]", text, StringComparison.Ordinal);
    }
}
