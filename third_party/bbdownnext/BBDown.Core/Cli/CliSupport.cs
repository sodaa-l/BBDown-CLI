using System.Globalization;
using System.Text;
using System.Text.Json;

using BBDown.Core.Download;
using BBDown.Core.Entity;
using BBDown.Core.Media;
using BBDown.Core.Pipeline;
using BBDown.Core.Util;

using static BBDown.Core.Logger;

namespace BBDown.Core.Cli;

/// <summary>字幕轨道元数据（CC/AI、语言、锁定状态与原始下载地址）。</summary>
/// <param name="AiStatus">播放器接口 ai_status（未知/回退来源为 0）</param>
/// <param name="AiType">播放器接口 ai_type（未知/回退来源为 0）</param>
public sealed record SubtitleTrackInfo(
    long Id,
    string IdStr,
    string Lan,
    string LanDoc,
    bool IsAi,
    bool IsLocked,
    int Type,
    long AuthorMid,
    string Url,
    int AiStatus = 0,
    int AiType = 0);

/// <summary>ASS 弹幕渲染参数。</summary>
public sealed record DanmakuAssOptions(int Width, int Height, string FontName, int FontSize, bool SkipAdvancedModes = true)
{
    public static DanmakuAssOptions Default { get; } = new(1920, 1080, "黑体", 40, true);
}

/// <summary>
/// CLI 宿主使用的薄门面：集中封装 vendored Core 的内部类型，
/// 让宿主只依赖 <see cref="BBDown.Core"/> 的公开契约即可完成解析清单、字幕与弹幕导出。
/// </summary>
public static class CliSupport
{
    /// <summary>
    /// 解析选中的分 P。<paramref name="request.Pages"/> 语法同 BBDownNext；
    /// 返回 null 选择表示全部分 P，本方法统一展开为列表（空表示没有匹配项）。
    /// </summary>
    public static List<Page> SelectPages(DownloadRequest request, VInfo vInfo, string input)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(vInfo);
        var selected = PageSelect.Resolve(request, vInfo, input);
        if (selected is null)
        {
            return [.. vInfo.PagesInfo];
        }

        var set = new HashSet<string>(selected, StringComparer.Ordinal);
        return [.. vInfo.PagesInfo.Where(page => set.Contains(page.Index.ToString(CultureInfo.InvariantCulture)))];
    }

    /// <summary>解析指定分 P 的轨道；<paramref name="forceDurl"/> 强制以 fnval=1 取 DURL/FLV 响应。</summary>
    public static Task<ParsedResult> ExtractTracksAsync(
        ResourceId id,
        Page page,
        ApiType api,
        string encoding,
        string qn,
        AppConfig cfg,
        bool forceDurl,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(cfg);
        return Parser.ExtractTracksAsync(
            id,
            page.Aid,
            page.Cid,
            page.EpId,
            api,
            encoding,
            cfg,
            qn,
            ct,
            forceDurl: forceDurl);
    }

    /// <summary>
    /// 列出一条分 P 的字幕轨道。优先使用 x/player/wbi/v2（保留完整元数据），
    /// 匿名或播放器未给清单时回退到 SubUtil 的现有候选链（APP / WBI / view）。
    /// </summary>
    public static async Task<List<SubtitleTrackInfo>> ListSubtitleTracksAsync(Page page, AppConfig cfg, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(cfg);
        try
        {
            var player = await PlayerV2.FetchAsync(page.Cid, page.Aid, cfg, ct).ConfigureAwait(false);
            if (player.Subtitles is { Count: > 0 } refs)
            {
                return [.. refs.Select(ToTrackInfo)];
            }

            // player.Subtitles == null：响应没有字幕节点（失败/旧接口），走候选链；
            // 匿名（无 Cookie）时即使 player 给出空列表也走 APP 接口（未登录只有 APP 能拿字幕）
            if (player.Subtitles is not null && !(player.Subtitles.Count == 0 && cfg.Cookie.Length == 0))
            {
                return [];
            }

            var fallback = await SubUtil.GetSubtitlesAsync(page.Aid, page.Cid, page.EpId, page.Index, false, cfg, playerSubtitles: null, ct).ConfigureAwait(false);
            return [.. fallback.Select(ToTrackInfo)];
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogDebug("列出字幕轨道失败：{0}", ex.Message);
            return [];
        }
    }

    /// <summary>拉取一条字幕轨道并转换为 srt / vtt / txt 文本。</summary>
    public static async Task<string> FetchSubtitleTextAsync(SubtitleTrackInfo track, AppConfig cfg, string format, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(track);
        ArgumentNullException.ThrowIfNull(cfg);
        var normalizedFormat = format.Trim( ).ToLowerInvariant( );
        if (normalizedFormat is not ("srt" or "vtt" or "txt"))
        {
            throw new ArgumentException($"不支持的字幕格式：{format}（可选 srt/vtt/txt）");
        }

        var url = NormalizeSubtitleUrl(track.Url);
        if (url.Length == 0)
        {
            throw new InvalidOperationException($"字幕轨道 {track.Lan} 没有可用下载地址");
        }

        var raw = await HTTPUtil.GetWebSourceAsync(url, cfg, null, ct).ConfigureAwait(false);
        if (!raw.TrimStart( ).StartsWith('{'))
        {
            // INTL 等非 JSON 字幕通常直接下发成品 ASS，无法转换成结构化格式时仅 srt 原样保留
            if (normalizedFormat == "srt")
            {
                return raw;
            }

            throw new InvalidOperationException($"字幕 {track.Lan} 不是 B 站 JSON 字幕格式，无法导出为 {normalizedFormat}");
        }

        return ConvertSubtitleJson(raw, normalizedFormat);
    }

    /// <summary>把 B 站 JSON 字幕（body[{from,to,content}]）转换为 srt / vtt / txt 文本。</summary>
    public static string ConvertSubtitleJson(string json, string format)
    {
        var normalizedFormat = format.Trim( ).ToLowerInvariant( );
        if (normalizedFormat is not ("srt" or "vtt" or "txt"))
        {
            throw new ArgumentException($"不支持的字幕格式：{format}（可选 srt/vtt/txt）");
        }

        var cues = ParseSubtitleCues(json);
        return RenderSubtitle(cues, normalizedFormat);
    }

    /// <summary>下载弹幕：<paramref name="full"/> 为 true 时走 APP 分段接口（D），否则取网页采样 XML（d）。</summary>
    public static async Task<List<string>> DownloadDanmakuAsync(
        Page page,
        AppConfig cfg,
        bool full,
        IReadOnlyCollection<string> requestedFormats,
        DanmakuAssOptions assOptions,
        string outputBasePath,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(cfg);
        var formats = new HashSet<string>(
            requestedFormats.Select(f => f.Trim( ).ToLowerInvariant( )).Where(f => f.Length > 0),
            StringComparer.Ordinal);
        if (formats.Count == 0)
        {
            return [];
        }

        if (formats.Any(f => f is not ("xml" or "ass")))
        {
            throw new ArgumentException("弹幕格式仅支持 xml、ass");
        }

        var written = new List<string>( );
        var xmlPath = outputBasePath + ".xml";
        var assPath = outputBasePath + ".ass";
        DanmakuUtil.DanmakuItem[]? items;

        if (full)
        {
            items = await DanmakuFetcher.FetchAsync(page.Aid, page.Cid, page.Dur, cfg, ct).ConfigureAwait(false);
            if (items.Length == 0)
            {
                return written;
            }

            if (formats.Contains("xml"))
            {
                await WriteAtomicAsync(xmlPath, temp => DanmakuUtil.SaveAsXmlAsync(items, temp, ct)).ConfigureAwait(false);
                written.Add(xmlPath);
            }
        }
        else
        {
            var xml = await HTTPUtil.GetWebSourceAsync($"https://comment.bilibili.com/{page.Cid}.xml", cfg, null, ct).ConfigureAwait(false);
            if (xml.Length == 0)
            {
                return written;
            }

            if (formats.Contains("xml"))
            {
                await WriteAtomicAsync(xmlPath, temp => File.WriteAllTextAsync(temp, xml, new UTF8Encoding(false), ct)).ConfigureAwait(false);
                written.Add(xmlPath);
            }

            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
            items = DanmakuUtil.ParseXml(stream);
        }

        if (items is { Length: > 0 } && formats.Contains("ass"))
        {
            await WriteAtomicAsync(
                assPath,
                temp => DanmakuUtil.SaveAsAssAsync(
                    items,
                    temp,
                    assOptions.Width,
                    assOptions.Height,
                    assOptions.FontName,
                    assOptions.FontSize,
                    assOptions.SkipAdvancedModes,
                    ct)).ConfigureAwait(false);
            written.Add(assPath);
        }

        return written;
    }

    // 弹幕文件先写同目录临时文件再原子落位，取消/失败不留下半截 XML/ASS 或临时残件
    private static async Task WriteAtomicAsync(string path, Func<string, Task> writeAsync)
    {
        var dir = Path.GetDirectoryName(path) ?? "";
        var temp = Path.Combine(dir, $".{Path.GetFileName(path)}.{Guid.NewGuid( ):N}.tmp");
        try
        {
            await writeAsync(temp).ConfigureAwait(false);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(temp))
                {
                    File.Delete(temp);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 清理临时文件失败不掩盖主流程异常
            }
        }
    }

    private static SubtitleTrackInfo ToTrackInfo(PlayerSubtitleRef item)
    {
        return new SubtitleTrackInfo(
            item.Id,
            item.IdStr,
            item.Lan,
            item.LanDoc,
            item.IsAi,
            item.IsLock,
            item.Type,
            item.AuthorMid,
            NormalizeSubtitleUrl(item.Url),
            item.AiStatus,
            item.AiType);
    }

    private static SubtitleTrackInfo ToTrackInfo(Subtitle item)
    {
        var ai = item.Lan.StartsWith("ai-", StringComparison.OrdinalIgnoreCase);
        var doc = SubUtil.GetSubtitleCode(item.Lan).Name;
        return new SubtitleTrackInfo(
            0,
            "",
            item.Lan,
            doc,
            ai,
            false,
            ai ? 1 : 0,
            0,
            NormalizeSubtitleUrl(item.Url));
    }

    private static string NormalizeSubtitleUrl(string? url)
    {
        var value = (url ?? "").Replace("\\\\/", "/").Trim( );
        if (value.StartsWith("//", StringComparison.Ordinal))
        {
            value = "https:" + value;
        }

        return value;
    }

    private readonly record struct SubtitleCue(double From, double To, string Content);

    private static List<SubtitleCue> ParseSubtitleCues(string json)
    {
        var cues = new List<SubtitleCue>( );
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("body", out var body) || body.ValueKind != JsonValueKind.Array)
        {
            return cues;
        }

        foreach (var item in body.EnumerateArray( ))
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var from = ReadSeconds(item, "from");
            var to = ReadSeconds(item, "to");
            var content = item.TryGetProperty("content", out var contentElement) && contentElement.ValueKind == JsonValueKind.String
                ? contentElement.GetString( ) ?? ""
                : "";
            if (from < 0 || to < from || double.IsNaN(from) || double.IsNaN(to) || double.IsInfinity(from) || double.IsInfinity(to))
            {
                continue;
            }

            cues.Add(new SubtitleCue(from, to, content));
        }

        return cues;
    }

    private static double ReadSeconds(JsonElement item, string name)
    {
        if (!item.TryGetProperty(name, out var value))
        {
            return double.NaN;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number))
        {
            return number;
        }

        return value.ValueKind == JsonValueKind.String
               && double.TryParse(value.GetString( ), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : double.NaN;
    }

    private static string RenderSubtitle(List<SubtitleCue> cues, string format)
    {
        var builder = new StringBuilder( );
        if (format == "vtt")
        {
            builder.Append("WEBVTT\n\n");
        }

        var index = 1;
        foreach (var cue in cues)
        {
            var text = cue.Content.Replace("\r\n", "\n").Replace('\r', '\n');
            if (string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            switch (format)
            {
                case "srt":
                    builder.Append(index.ToString(CultureInfo.InvariantCulture)).Append('\n');
                    builder.Append(FormatTime(cue.From, ',')).Append(" --> ").Append(FormatTime(cue.To, ',')).Append('\n');
                    builder.Append(text.Replace("-->", "—>", StringComparison.Ordinal)).Append("\n\n");
                    break;
                case "vtt":
                    builder.Append(FormatTime(cue.From, '.')).Append(" --> ").Append(FormatTime(cue.To, '.')).Append('\n');
                    builder.Append(text).Append("\n\n");
                    break;
                default:
                    builder.Append(text.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal)).Append('\n');
                    break;
            }

            index++;
        }

        return builder.ToString( );
    }

    private static string FormatTime(double seconds, char millisecondSeparator)
    {
        if (seconds < 0 || double.IsNaN(seconds) || double.IsInfinity(seconds))
        {
            seconds = 0;
        }

        var totalMillis = (long) Math.Round(seconds * 1000, MidpointRounding.AwayFromZero);
        var span = TimeSpan.FromMilliseconds(totalMillis);
        return $"{(int) span.TotalHours:00}:{span.Minutes:00}:{span.Seconds:00}{millisecondSeparator}{span.Milliseconds:000}";
    }
}
