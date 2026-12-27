using System.Text.Json.Serialization;

namespace BbdownCli;

internal sealed class StreamDto
{
    public string Kind { get; set; } = "";
    public string FormatId { get; set; } = "";
    public string QualityId { get; set; } = "";
    public string QualityName { get; set; } = "";
    public string Codec { get; set; } = "";
    public long BandwidthKbps { get; set; }
    public string Url { get; set; } = "";
    public List<string> BackupUrls { get; set; } = [];
    public int Width { get; set; }
    public int Height { get; set; }
    public string Resolution { get; set; } = "";
    public string FrameRate { get; set; } = "";
    public double DurationSeconds { get; set; }
    public double SizeBytes { get; set; }
    public bool Hdr { get; set; }
    public bool DolbyVision { get; set; }
    public bool Dolby { get; set; }
    public bool HiRes { get; set; }
    public int SegmentCount { get; set; }
    public List<string> SegmentUrls { get; set; } = [];
}

internal sealed class SubtitleTrackDto
{
    public long Id { get; set; }
    public string IdStr { get; set; } = "";
    public string Lan { get; set; } = "";
    public string LanDoc { get; set; } = "";
    public bool IsAi { get; set; }
    public bool IsLocked { get; set; }
    public int Type { get; set; }
    public int AiStatus { get; set; }
    public int AiType { get; set; }
    public long AuthorMid { get; set; }
    public string Url { get; set; } = "";
}

internal sealed class StreamsDto
{
    public List<StreamDto> Video { get; set; } = [];
    public List<StreamDto> Audio { get; set; } = [];
    public List<StreamDto> Durl { get; set; } = [];
}

internal sealed class PageDto
{
    public int Index { get; set; }
    public string Bvid { get; set; } = "";
    public string Aid { get; set; } = "";
    public string Cid { get; set; } = "";
    public string EpId { get; set; } = "";
    public string Title { get; set; } = "";
    public int DurationSeconds { get; set; }
    public string Resolution { get; set; } = "";
    public string OwnerName { get; set; } = "";
    public string OwnerMid { get; set; } = "";
}

internal sealed class ResolvedPageDto
{
    public int Index { get; set; }
    public string Bvid { get; set; } = "";
    public string Aid { get; set; } = "";
    public string Cid { get; set; } = "";
    public string EpId { get; set; } = "";
    public string Title { get; set; } = "";
    public int DurationSeconds { get; set; }
    public int ParsedDurationSeconds { get; set; }
    public StreamsDto Streams { get; set; } = new( );
    public List<SubtitleTrackDto> Subtitles { get; set; } = [];
}

internal sealed class ResourceDto
{
    public string Kind { get; set; } = "";
    public string Bvid { get; set; } = "";
    public string Aid { get; set; } = "";
    public string EpId { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string CoverUrl { get; set; } = "";
    public long PubTime { get; set; }
    public bool IsBangumi { get; set; }
    public bool IsCheese { get; set; }
    public bool IsInteractive { get; set; }
    public string OwnerName { get; set; } = "";
    public string OwnerMid { get; set; } = "";
    public List<PageDto> Pages { get; set; } = [];
}

internal sealed class ResolveResultDto
{
    public int SchemaVersion { get; set; } = 1;
    public string Command { get; set; } = "resolve";
    public string Input { get; set; } = "";
    public string Api { get; set; } = "";
    public ResourceDto Resource { get; set; } = new( );
    public List<ResolvedPageDto> Pages { get; set; } = [];
}

internal sealed class DownloadResultDto
{
    public int SchemaVersion { get; set; } = 1;
    public string Command { get; set; } = "download";
    public string Input { get; set; } = "";
    public string Api { get; set; } = "";
    public string Bvid { get; set; } = "";
    public string Aid { get; set; } = "";
    public string EpId { get; set; } = "";
    public string OwnerName { get; set; } = "";
    public string OwnerMid { get; set; } = "";
    public string Title { get; set; } = "";
    public string OutputDir { get; set; } = "";
    public List<string> MediaFiles { get; set; } = [];
    public List<string> SubtitleFiles { get; set; } = [];
    public List<string> DanmakuFiles { get; set; } = [];
}

internal sealed class LoginResultDto
{
    public int SchemaVersion { get; set; } = 1;
    public string Command { get; set; } = "login";
    public string Channel { get; set; } = "web";
    public string CookieFile { get; set; } = "";
}

internal sealed class LogEventDto
{
    public string Type { get; set; } = "log";
    public string Level { get; set; } = "info";
    public string Message { get; set; } = "";
}

internal sealed class ProgressEventDto
{
    public string Type { get; set; } = "progress";
    public string Event { get; set; } = "";
    public string Stage { get; set; } = "";
    public string Scope { get; set; } = "";
    public double? Ratio { get; set; }
    public long? TotalBytes { get; set; }
    public double? Speed { get; set; }
    public string? Detail { get; set; }
}

internal sealed class ErrorInfoDto
{
    public int ExitCode { get; set; }
    public string Category { get; set; } = "";
    public string Message { get; set; } = "";
    public bool Retryable { get; set; }
}

internal sealed class ErrorEventDto
{
    public int SchemaVersion { get; set; } = 1;
    public string Type { get; set; } = "error";
    public ErrorInfoDto Error { get; set; } = new( );
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ResolveResultDto))]
[JsonSerializable(typeof(DownloadResultDto))]
[JsonSerializable(typeof(LoginResultDto))]
[JsonSerializable(typeof(LogEventDto))]
[JsonSerializable(typeof(ProgressEventDto))]
[JsonSerializable(typeof(ErrorEventDto))]
internal sealed partial class CliJsonContext : JsonSerializerContext;
