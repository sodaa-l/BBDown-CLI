using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

using BBDown.Core.Entity;
using BBDown.Core.Util;

using static BBDown.Core.Util.Utils;

namespace BBDown.Core.PlayUrl;

/// <summary>
/// playurl 响应节点到轨道实体的装配：备用地址收集、PCDN 规避、编码名归一
/// DASH / FLV / INTL 三条 JSON 路径共用，APP 的 protobuf 路径复用其中的地址与编码工具
/// （本仓库补丁：保留备用地址、宽高/帧率、HDR/杜比标记与稳定 FormatID）
/// </summary>
internal static partial class TrackFactory
{
    /// <summary>
    /// id 为空时取节点自身的 <c>id</c> 字段；intl 接口的清晰度落在兄弟节点 stream_info.quality 上，需显式传入
    /// </summary>
    internal static Video BuildVideo(JsonElement node, int dur, string? id = null)
    {
        id ??= TryReadString(node, "id") ?? "";
        var urls = BuildUrlList(node);
        var baseUrl = PickBaseUrl(urls);
        var codecid = TryReadString(node, "codecid") ?? "";
        var codecs = VideoCodec(codecid);
        var mimeType = TryReadString(node, "mimeType") ?? "";
        var width = TryReadInt(node, "width");
        var height = TryReadInt(node, "height");
        var frameRate = TryReadString(node, "frame_rate") ?? "";
        var bandwidth = ReadLong(node, "bandwidth") / 1000;
        var video = new Video( )
        {
            Dur = dur,
            Id = id,
            Dfn = Config.GetQualityName(id),
            Bandwidth = bandwidth,
            BaseUrl = baseUrl,
            Codecs = codecs,
            Size = ReadDouble(node, "size"),
            BackupUrls = BuildBackupUrls(node),
            Width = width,
            Height = height,
            Fps = frameRate.Length > 0 ? frameRate : null,
            Res = width > 0 && height > 0 ? $"{width}x{height}" : null,
            Hdr = IsHdr(id, codecs, mimeType),
            DolbyVision = IsDolbyVision(id, codecs, mimeType),
        };
        video.FormatID = TrackFormatId.ForVideo(video);
        return video;
    }

    internal static Audio BuildAudio(JsonElement node, int dur, string? codecs = null, string? dfn = null)
    {
        var id = TryReadString(node, "id") ?? "";
        var normalized = codecs ?? TryReadString(node, "codecs") ?? "";
        var qualityName = dfn ?? id;
        var audio = new Audio( )
        {
            Id = id,
            Dfn = qualityName,
            Dur = dur,
            Bandwidth = ReadLong(node, "bandwidth") / 1000,
            BaseUrl = PickBaseUrl(BuildUrlList(node)),
            Codecs = normalized,
            BackupUrls = BuildBackupUrls(node),
            Dolby = id == "30250" || qualityName.Contains("杜比", StringComparison.Ordinal) || normalized.Contains("ec-3", StringComparison.OrdinalIgnoreCase),
            HiRes = id == "30251" || qualityName.Contains("Hi-Res", StringComparison.OrdinalIgnoreCase) || normalized.Equals("flac", StringComparison.OrdinalIgnoreCase) || normalized.Equals("fLaC", StringComparison.OrdinalIgnoreCase),
        };
        audio.FormatID = TrackFormatId.ForAudio(audio);
        return audio;
    }

    internal static List<string> BuildUrlList(JsonElement node)
    {
        var urlList = new List<string>( );
        var baseUrl = TryReadString(node, "base_url");
        if (!string.IsNullOrEmpty(baseUrl))
        {
            urlList.Add(baseUrl);
        }

        if (node.TryGetProperty("backup_url", out var element) && element.ValueKind == JsonValueKind.Array)
        {
            urlList.AddRange(element.EnumerateArray( ).Select(i => i.ToString( )).Where(s => !string.IsNullOrEmpty(s)));
        }

        if (urlList.Count == 0)
        {
            urlList.Add("");
        }

        return urlList;
    }

    internal static IReadOnlyList<string> BuildBackupUrls(JsonElement node)
    {
        var list = new List<string>( );
        if (node.TryGetProperty("backup_url", out var element) && element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray( ))
            {
                var url = item.ToString( );
                if (!string.IsNullOrEmpty(url) && !list.Contains(url, StringComparer.Ordinal))
                {
                    list.Add(url);
                }
            }
        }

        return list;
    }

    internal static string PickBaseUrl(List<string> urlList)
    {
        return urlList.FirstOrDefault(i => !PcdnRegex( ).IsMatch(i), urlList[0]);
    }

    internal static string VideoCodec(string code)
    {
        return code switch
        {
            "13" => "AV1",
            "12" => "HEVC",
            "7" => "AVC",
            _ => "UNKNOWN"
        };
    }

    internal static string NormalizeAudioCodec(string codecs)
    {
        return codecs switch
        {
            "mp4a.40.2" => "M4A",
            "mp4a.40.5" => "M4A",
            "ec-3" => "E-AC-3",
            "fLaC" => "FLAC",
            _ => codecs
        };
    }

    private static bool IsHdr(string id, string codecs, string mimeType)
    {
        return id is "125" or "129"
               || codecs.Contains("hdr", StringComparison.OrdinalIgnoreCase)
               || mimeType.Contains("hdr", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsDolbyVision(string id, string codecs, string mimeType)
    {
        return id == "126"
               || codecs.Contains("dvhe", StringComparison.OrdinalIgnoreCase)
               || codecs.Contains("dvh1", StringComparison.OrdinalIgnoreCase)
               || mimeType.Contains("dolby", StringComparison.OrdinalIgnoreCase)
               || mimeType.Contains("dvh", StringComparison.OrdinalIgnoreCase);
    }

    private static string? TryReadString(JsonElement node, string name)
    {
        if (!node.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString( ),
            JsonValueKind.Number => value.GetRawText( ),
            _ => null,
        };
    }

    private static long ReadLong(JsonElement node, string name)
    {
        if (!node.TryGetProperty(name, out var value))
        {
            return 0;
        }

        if (value.ValueKind == JsonValueKind.Number)
        {
            if (value.TryGetInt64(out var number))
            {
                return number;
            }

            if (value.TryGetDouble(out var real))
            {
                return (long) real;
            }
        }
        else if (value.ValueKind == JsonValueKind.String
                 && long.TryParse(value.GetString( ), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        return 0;
    }

    private static int TryReadInt(JsonElement node, string name)
    {
        var value = ReadLong(node, name);
        return value is > int.MaxValue or < int.MinValue ? 0 : (int) value;
    }

    private static double ReadDouble(JsonElement node, string name)
    {
        if (!node.TryGetProperty(name, out var value))
        {
            return 0;
        }

        if (value.ValueKind == JsonValueKind.Number)
        {
            return value.TryGetDouble(out var real) ? real : 0;
        }

        if (value.ValueKind == JsonValueKind.String
            && double.TryParse(value.GetString( ), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        return 0;
    }
}
