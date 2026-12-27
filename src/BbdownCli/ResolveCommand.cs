using System.Globalization;

using BBDown.Core;
using BBDown.Core.Cli;
using BBDown.Core.Download;
using BBDown.Core.Entity;
using BBDown.Core.Pipeline;
using BBDown.Core.Util;

namespace BbdownCli;

internal static class ResolveCommand
{
    public static async Task<ResolveResultDto> RunAsync(ParsedArgs args, OutputHost host, CancellationToken ct, TextReader? stdin = null)
    {
        var input = args.RequireInput( );
        var api = CliCommon.ParseApi(args.Get("api"));
        if (args.HasFlag("include-durl") && api != ApiType.Web)
        {
            throw new CliUsageException("--include-durl 目前仅支持 --api web");
        }

        var durlQnRaw = (args.Get("durl-qn") ?? "127").Trim( );
        if (!int.TryParse(durlQnRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var durlQnValue) || durlQnValue <= 0)
        {
            throw new CliUsageException("--durl-qn 必须是正整数清晰度 id（如 80 / 127）");
        }

        var durlQn = durlQnValue.ToString(CultureInfo.InvariantCulture);

        var retry = CliCommon.ParseIntOption(args.Get("retry"), "--retry", 3, 0, 20);
        var userAgent = ResolveUserAgent(args);

        var cookie = CliCommon.LoadCookie(args, stdin);
        host.SetCookieSecret(cookie);
        var baseReq = new DownloadRequest
        {
            Url = input,
            Api = api,
            Cookie = cookie,
            AccessToken = "",
            IgnoreCredentialFile = true,
            Content = DownloadContent.Video | DownloadContent.Audio,
            Mux = MuxMode.None,
            MaxRetry = retry,
            UserAgent = userAgent,
        };

        var runConfig = WorkSetup.Build(baseReq);
        var (effective, fetch) = await VideoInfo.FetchAsync(baseReq, runConfig, ct).ConfigureAwait(false);
        var pagesSpec = args.Get("pages");
        if (string.IsNullOrWhiteSpace(pagesSpec))
        {
            pagesSpec = CliCommon.DefaultPageSpec(effective.Url, fetch.VInfo);
        }

        var pageReq = effective with { Pages = pagesSpec.Trim( ) };
        var selectedPages = CliSupport.SelectPages(pageReq, fetch.VInfo, pageReq.Url);
        if (selectedPages.Count == 0)
        {
            throw new CliException(ErrorMapping.ResourceUnavailable, "resource_unavailable", $"没有匹配的分 P：{pagesSpec}");
        }

        var vInfo = fetch.VInfo;
        var firstPage = vInfo.PagesInfo.FirstOrDefault( );
        var result = new ResolveResultDto
        {
            Input = input,
            Api = CliCommon.ApiName(fetch.ApiType),
            Resource = new ResourceDto
            {
                Kind = CliCommon.ResourceKind(fetch.FetchedId),
                Bvid = firstPage?.Bvid ?? "",
                Aid = firstPage?.Aid ?? "",
                EpId = firstPage?.EpId ?? "",
                Title = vInfo.Title,
                Description = vInfo.Desc,
                CoverUrl = vInfo.Pic,
                PubTime = vInfo.PubTime,
                IsBangumi = vInfo.IsBangumi,
                IsCheese = vInfo.IsCheese,
                IsInteractive = vInfo.IsSteinGate,
                OwnerName = firstPage?.OwnerName ?? "",
                OwnerMid = firstPage?.OwnerMid ?? "",
                Pages = [.. vInfo.PagesInfo.Select(ToPageDto)],
            },
        };

        var includeSubtitles = !args.HasFlag("no-subtitles");
        var includeDurl = args.HasFlag("include-durl");
        foreach (var page in selectedPages)
        {
            ct.ThrowIfCancellationRequested( );
            var tracks = await CliSupport.ExtractTracksAsync(
                fetch.FetchedId, page, fetch.ApiType, "", "0", fetch.Cfg, forceDurl: false, ct).ConfigureAwait(false);

            var resolved = new ResolvedPageDto
            {
                Index = page.Index,
                Bvid = page.Bvid,
                Aid = page.Aid,
                Cid = page.Cid,
                EpId = page.EpId,
                Title = page.Title,
                DurationSeconds = page.Dur,
                ParsedDurationSeconds = tracks.Duration,
                Streams = new StreamsDto
                {
                    Video = [.. tracks.VideoTracks.Select(ToVideoStreamDto)],
                    Audio = [.. tracks.AudioTracks.Select(ToAudioStreamDto)],
                    Durl = BuildDurlStreams(tracks),
                },
            };

            if (includeDurl)
            {
                var durlTracks = await CliSupport.ExtractTracksAsync(
                    fetch.FetchedId, page, fetch.ApiType, "", durlQn, fetch.Cfg, forceDurl: true, ct).ConfigureAwait(false);
                foreach (var durl in BuildDurlStreams(durlTracks))
                {
                    if (!resolved.Streams.Durl.Any(existing => existing.FormatId == durl.FormatId))
                    {
                        resolved.Streams.Durl.Add(durl);
                    }
                }
            }

            if (includeSubtitles)
            {
                var subtitleTracks = await CliSupport.ListSubtitleTracksAsync(page, fetch.Cfg, ct).ConfigureAwait(false);
                resolved.Subtitles = [.. subtitleTracks.Select(ToSubtitleDto)];
            }

            result.Pages.Add(resolved);
        }

        return result;
    }

    internal static string ResolveUserAgent(ParsedArgs args)
    {
        var raw = args.Get("user-agent");
        var value = raw is null ? CliCommon.UserAgent : raw.Trim( );
        if (value.Length == 0)
        {
            throw new CliUsageException("--user-agent 不能为空");
        }

        return value;
    }

    private static PageDto ToPageDto(Page page)
    {
        return new PageDto
        {
            Index = page.Index,
            Bvid = page.Bvid,
            Aid = page.Aid,
            Cid = page.Cid,
            EpId = page.EpId,
            Title = page.Title,
            DurationSeconds = page.Dur,
            Resolution = page.Res,
            OwnerName = page.OwnerName ?? "",
            OwnerMid = page.OwnerMid ?? "",
        };
    }

    internal static StreamDto ToVideoStreamDto(Video video)
    {
        return new StreamDto
        {
            Kind = "video",
            FormatId = video.FormatID,
            QualityId = video.Id,
            QualityName = video.Dfn,
            Codec = video.Codecs,
            BandwidthKbps = video.Bandwidth,
            Url = video.BaseUrl,
            BackupUrls = [.. video.BackupUrls],
            Width = video.Width,
            Height = video.Height,
            Resolution = video.Res ?? (video.Width > 0 && video.Height > 0 ? $"{video.Width}x{video.Height}" : ""),
            FrameRate = video.Fps ?? "",
            DurationSeconds = video.Dur,
            SizeBytes = video.Size,
            Hdr = video.Hdr,
            DolbyVision = video.DolbyVision,
        };
    }

    internal static StreamDto ToAudioStreamDto(Audio audio)
    {
        return new StreamDto
        {
            Kind = "audio",
            FormatId = audio.FormatID,
            QualityId = audio.Id,
            QualityName = audio.Dfn,
            Codec = audio.Codecs,
            BandwidthKbps = audio.Bandwidth,
            Url = audio.BaseUrl,
            BackupUrls = [.. audio.BackupUrls],
            DurationSeconds = audio.Dur,
            Dolby = audio.Dolby,
            HiRes = audio.HiRes,
        };
    }

    private static List<StreamDto> BuildDurlStreams(ParsedResult parsed)
    {
        var list = new List<StreamDto>( );
        if (parsed.Clips.Count == 0 || parsed.VideoTracks.Count == 0)
        {
            return list;
        }

        foreach (var video in parsed.VideoTracks)
        {
            var formatId = string.IsNullOrEmpty(video.FormatID) ? TrackFormatId.ForDurl(video.Id) : video.FormatID;
            list.Add(new StreamDto
            {
                Kind = "durl",
                FormatId = formatId,
                QualityId = video.Id,
                QualityName = video.Dfn,
                Codec = video.Codecs,
                DurationSeconds = video.Dur,
                SizeBytes = video.Size,
                SegmentCount = parsed.Clips.Count,
                SegmentUrls = [.. parsed.Clips],
                Hdr = video.Hdr,
                DolbyVision = video.DolbyVision,
            });
        }

        return list;
    }

    internal static SubtitleTrackDto ToSubtitleDto(SubtitleTrackInfo info)
    {
        return new SubtitleTrackDto
        {
            Id = info.Id,
            IdStr = info.IdStr,
            Lan = info.Lan,
            LanDoc = info.LanDoc,
            IsAi = info.IsAi,
            IsLocked = info.IsLocked,
            Type = info.Type,
            AiStatus = info.AiStatus,
            AiType = info.AiType,
            AuthorMid = info.AuthorMid,
            Url = info.Url,
        };
    }
}
