using System.Globalization;
using System.Linq;
using System.Text;

using BBDown.Core.Entity;

namespace BBDown.Core.Util;

/// <summary>
/// 稳定流格式标识：由清晰度 id、编码与带宽派生，供 CLI 精确回传选流。
/// DASH 视频/音频使用 v/a 前缀，DURL 使用 durl_&lt;qn&gt;。
/// </summary>
public static class TrackFormatId
{
    public static string ForVideo(Video video)
    {
        ArgumentNullException.ThrowIfNull(video);
        return ForVideo(video.Id, video.Codecs, video.Bandwidth);
    }

    public static string ForVideo(string? qualityId, string? codecs, long bandwidthKbps)
    {
        return $"v{Sanitize(qualityId)}_{CodecSlug(codecs)}_{bandwidthKbps.ToString(CultureInfo.InvariantCulture)}";
    }

    public static string ForAudio(Audio audio)
    {
        ArgumentNullException.ThrowIfNull(audio);
        return ForAudio(audio.Id, audio.Codecs, audio.Bandwidth);
    }

    public static string ForAudio(string? qualityId, string? codecs, long bandwidthKbps)
    {
        return $"a{Sanitize(qualityId)}_{CodecSlug(codecs)}_{bandwidthKbps.ToString(CultureInfo.InvariantCulture)}";
    }

    public static string ForDurl(string? qualityId)
    {
        return $"durl_{Sanitize(qualityId)}";
    }

    /// <summary>从 durl_&lt;qn&gt; 提取 qn；非该形式返回 null。</summary>
    public static string? ParseDurlQuality(string? formatId)
    {
        if (string.IsNullOrWhiteSpace(formatId))
        {
            return null;
        }

        var value = formatId.Trim();
        if (!value.StartsWith("durl_", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var qn = value["durl_".Length..];
        return qn.Length > 0 && qn.All(char.IsAsciiDigit) ? qn : null;
    }

    public static string CodecSlug(string? codecs)
    {
        var raw = (codecs ?? "").Trim();
        if (raw.Length == 0)
        {
            return "unknown";
        }

        var lower = raw.ToLowerInvariant();
        return lower switch
        {
            "avc" or "h264" or "avc1" => "avc",
            "hevc" or "h265" or "hev1" or "hvc1" => "hevc",
            "av1" or "av01" => "av1",
            "m4a" or "aac" or "mp4a.40.2" or "mp4a.40.5" => "m4a",
            "e-ac-3" or "eac3" or "ec-3" or "ac3" or "ac-3" => "eac3",
            "flac" or "fla" => "flac",
            _ => SanitizeToken(lower),
        };
    }

    private static string Sanitize(string? value)
    {
        var raw = (value ?? "").Trim();
        if (raw.Length == 0)
        {
            return "0";
        }

        var builder = new StringBuilder(raw.Length);
        foreach (var ch in raw)
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-' or '_')
            {
                builder.Append(char.ToLowerInvariant(ch));
            }
            else
            {
                builder.Append('_');
            }
        }

        return builder.Length == 0 ? "0" : builder.ToString();
    }

    private static string SanitizeToken(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            if (char.IsAsciiLetterOrDigit(ch))
            {
                builder.Append(ch);
            }
        }

        return builder.Length == 0 ? "unknown" : builder.ToString();
    }
}
