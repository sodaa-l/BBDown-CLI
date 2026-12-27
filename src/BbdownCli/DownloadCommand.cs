using System.Globalization;
using System.Text;

using BBDown.Core;
using BBDown.Core.Cli;
using BBDown.Core.Download;
using BBDown.Core.Entity;
using BBDown.Core.Logging;
using BBDown.Core.Pipeline;
using BBDown.Core.Util;

namespace BbdownCli;

internal static class DownloadCommand
{
    private sealed class CaptureState
    {
        public VInfo? VInfo;
        public List<string> Saved { get; } = [];

        public void AddSaved(string path)
        {
            lock (Saved)
            {
                Saved.Add(path);
            }
        }

        public List<string> SnapshotSaved( )
        {
            lock (Saved)
            {
                return [.. Saved];
            }
        }
    }

    public static async Task<DownloadResultDto> RunAsync(ParsedArgs args, OutputHost host, CancellationToken ct, TextReader? stdin = null)
    {
        var input = args.RequireInput( );
        var api = CliCommon.ParseApi(args.Get("api"));

        var outputDirRaw = args.Get("output-dir");
        if (outputDirRaw is not null && string.IsNullOrWhiteSpace(outputDirRaw))
        {
            throw new CliUsageException("--output-dir 不能为空");
        }

        var videoOnly = args.HasFlag("video-only");
        var audioOnly = args.HasFlag("audio-only");
        var noMedia = args.HasFlag("no-media");
        if (videoOnly && audioOnly)
        {
            throw new CliUsageException("--video-only 与 --audio-only 不能同时指定");
        }

        var videoFormat = (args.Get("video-format") ?? "").Trim( );
        var audioFormat = (args.Get("audio-format") ?? "").Trim( );
        var durlFormat = (args.Get("durl-format") ?? "").Trim( );
        if (durlFormat.Length > 0)
        {
            if (TrackFormatId.ParseDurlQuality(durlFormat) is null)
            {
                throw new CliUsageException($"无效的 --durl-format：{durlFormat}（应为 durl_<qn>，如 durl_80）");
            }

            if (videoFormat.Length > 0 || audioFormat.Length > 0)
            {
                throw new CliUsageException("--durl-format 不能与 --video-format/--audio-format 同时使用");
            }

            if (videoOnly || audioOnly)
            {
                throw new CliUsageException("--durl-format 下载整段文件，不能与 --video-only/--audio-only 同时使用");
            }

            if (api != ApiType.Web)
            {
                throw new CliUsageException("--durl-format 目前仅支持 --api web");
            }
        }

        var muxRaw = args.GetOrDefault("mux", "mpeg4");
        var mux = MuxModeUtil.TryParse(muxRaw)
                  ?? throw new CliUsageException($"无效的 --mux 值：{muxRaw}（可选 mpeg4/mkv/mp4box/none）");

        var subtitleSelectors = ArgParser.SplitCommaList(args.GetList("subtitle")).ToList( );
        if (args.GetList("subtitle").Count > 0 && subtitleSelectors.Count == 0)
        {
            throw new CliUsageException("--subtitle 不能为空");
        }

        var subtitleFormats = NormalizeFormats(args.GetOrDefault("subtitle-format", "srt"), ["srt", "vtt", "txt"], "--subtitle-format");
        var danmakuMode = ParseDanmakuMode(args.Get("danmaku"));
        var danmakuFormats = NormalizeFormats(args.GetOrDefault("danmaku-format", "xml,ass"), ["xml", "ass"], "--danmaku-format");
        var assOptions = new DanmakuAssOptions(
            ParsePositiveInt(args.GetOrDefault("danmaku-width", "1920"), "--danmaku-width", 16, 16384),
            ParsePositiveInt(args.GetOrDefault("danmaku-height", "1080"), "--danmaku-height", 16, 16384),
            args.GetOrDefault("danmaku-font", "黑体").Trim( ),
            ParsePositiveInt(args.GetOrDefault("danmaku-font-size", "40"), "--danmaku-font-size", 6, 512),
            SkipAdvancedModes: true);
        if (assOptions.FontName.Length == 0)
        {
            assOptions = assOptions with { FontName = "黑体" };
        }

        var needSubtitles = subtitleSelectors.Count > 0;
        var needDanmaku = danmakuMode != DanmakuMode.None;
        if (noMedia)
        {
            if (videoOnly || audioOnly)
            {
                throw new CliUsageException("--no-media 仅导出字幕/弹幕，不能与 --video-only/--audio-only 同时使用");
            }

            if (videoFormat.Length > 0 || audioFormat.Length > 0 || durlFormat.Length > 0)
            {
                throw new CliUsageException("--no-media 仅导出字幕/弹幕，不能与 --video-format/--audio-format/--durl-format 同时使用");
            }

            if (!needSubtitles && !needDanmaku)
            {
                throw new CliUsageException("--no-media 需要至少指定一种字幕或弹幕输出（--subtitle 或 --danmaku d|D）");
            }
        }

        var retry = CliCommon.ParseIntOption(args.Get("retry"), "--retry", 3, 0, 20);
        var delayPerPage = CliCommon.ParseIntOption(args.Get("delay-per-page"), "--delay-per-page", 0, 0, 3600);
        var userAgent = ResolveCommand.ResolveUserAgent(args);

        string outputDir;
        try
        {
            outputDir = Path.GetFullPath(string.IsNullOrWhiteSpace(outputDirRaw) ? Directory.GetCurrentDirectory( ) : outputDirRaw);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new CliUsageException($"无效的 --output-dir 路径：{outputDirRaw}（{ex.Message}）");
        }

        // 全部参数校验通过后再读取 Cookie 并创建输出目录，避免非法调用产生任何目录/IO 副作用
        var cookie = CliCommon.LoadCookie(args, stdin);
        host.SetCookieSecret(cookie);

        try
        {
            Directory.CreateDirectory(outputDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new CliException(ErrorMapping.Io, "io_error", $"无法创建输出目录：{ex.Message}");
        }

        var content = DownloadContent.None;
        if (audioOnly)
        {
            content |= DownloadContent.Audio;
        }
        else if (videoOnly)
        {
            content |= DownloadContent.Video;
        }
        else
        {
            content |= DownloadContent.Video | DownloadContent.Audio;
        }

        if (durlFormat.Length > 0)
        {
            content = DownloadContent.Video | DownloadContent.Audio;
        }

        if (args.HasFlag("embed-metadata"))
        {
            content |= DownloadContent.MuxMetadata;
        }

        if (noMedia)
        {
            content = DownloadContent.None;
        }

        var baseReq = new DownloadRequest
        {
            Url = input,
            Api = api,
            Cookie = cookie,
            AccessToken = "",
            IgnoreCredentialFile = true,
            Content = content,
            Mux = mux,
            WorkDir = outputDir,
            FFmpegPath = args.GetOrDefault("ffmpeg-path", ""),
            Mp4boxPath = args.GetOrDefault("mp4box-path", ""),
            Aria2cPath = args.GetOrDefault("aria2c-path", ""),
            Aria2cArgs = args.GetOrDefault("aria2c-args", ""),
            UseAria2c = args.HasFlag("use-aria2c"),
            SingleThread = args.HasFlag("single-thread"),
            NoForceHttp = args.HasFlag("no-force-http"),
            StopOnError = args.HasFlag("stop-on-error"),
            EncodingPriority = args.GetOrDefault("encoding-priority", ""),
            DfnPriority = args.GetOrDefault("dfn-priority", ""),
            AudioQuality = args.GetOrDefault("audio-quality", ""),
            DelayPerPage = delayPerPage,
            FilePattern = args.GetOrDefault("file-pattern", ""),
            MultiFilePattern = args.GetOrDefault("multi-file-pattern", ""),
            VideoFormatId = videoFormat,
            AudioFormatId = audioFormat,
            DurlFormatId = durlFormat,
            MaxRetry = retry,
            UserAgent = userAgent,
            AllowPreview = false,
            SaveArchivesToFile = false,
            Debug = false,
            OnlyShowInfo = false,
            InteractivePages = false,
            InteractiveQuality = false,
        };

        // 非视频管道资源（直播/专栏/文集/空间等）直接分发给 WorkerDispatcher，不做精确流选择与页面预取；
        // --no-media 仅面向视频/番剧/课程的字幕与弹幕导出，始终走视频元数据预取路径。
        if (!noMedia && InputResolver.TryDispatch(input, out _))
        {
            var dispatchCfg = WorkSetup.ResolveConfig(baseReq, api);
            var resourceId = await InputResolver.ResolveIdAsync(input, dispatchCfg, ct).ConfigureAwait(false);
            var capture = new CaptureState( );
            var sink = new PipelineSink(
                meta => capture.VInfo = meta,
                saved => capture.AddSaved(saved));
            using (MessageBus.BeginScope("task"))
            {
                await WorkerDispatcher.RunAsync(resourceId, baseReq, sink, null, ct).ConfigureAwait(false);
            }

            CliCommon.CleanupEmptyTempDirs(outputDir);
            var firstPage = capture.VInfo?.PagesInfo.FirstOrDefault( );
            return new DownloadResultDto
            {
                Input = input,
                Api = CliCommon.ApiName(api),
                Bvid = firstPage?.Bvid ?? "",
                Aid = firstPage?.Aid ?? "",
                EpId = firstPage?.EpId ?? "",
                OwnerName = firstPage?.OwnerName ?? "",
                OwnerMid = firstPage?.OwnerMid ?? "",
                Title = capture.VInfo?.Title ?? "",
                OutputDir = outputDir,
                MediaFiles = capture.SnapshotSaved( ),
            };
        }

        // 预取视频信息与 WBI/凭据配置：用于决定默认分 P、取字幕/弹幕配置与输出标题。
        // --no-media 时不校验/不使用 ffmpeg、mp4box、aria2c，也不进入媒体下载管道。
        var preReq = BuildPrefetchRequest(baseReq, noMedia);
        var preRunCfg = WorkSetup.Build(preReq);
        var (effectivePre, preFetch) = await VideoInfo.FetchAsync(preReq, preRunCfg, ct).ConfigureAwait(false);

        var pagesSpec = args.Get("pages");
        if (string.IsNullOrWhiteSpace(pagesSpec))
        {
            pagesSpec = CliCommon.DefaultPageSpec(effectivePre.Url, preFetch.VInfo);
        }

        var pageReq = effectivePre with { Pages = pagesSpec.Trim( ) };
        var selectedPages = CliSupport.SelectPages(pageReq, preFetch.VInfo, pageReq.Url);
        if (selectedPages.Count == 0)
        {
            CliCommon.CleanupEmptyTempDirs(outputDir, preFetch.VInfo.PagesInfo);
            throw new CliException(ErrorMapping.ResourceUnavailable, "resource_unavailable", $"没有匹配的分 P：{pagesSpec}");
        }

        try
        {
            var savedPaths = new List<string>( );
            string title;
            if (noMedia)
            {
                title = preFetch.VInfo.Title;
            }
            else
            {
                var downloadReq = effectivePre with
                {
                    Content = content,
                    Mux = mux,
                    Pages = pagesSpec.Trim( ),
                    FFmpegPath = baseReq.FFmpegPath,
                    Mp4boxPath = baseReq.Mp4boxPath,
                    VideoFormatId = videoFormat,
                    AudioFormatId = audioFormat,
                    DurlFormatId = durlFormat,
                };

                var captureState = new CaptureState( );
                var downloadSink = new PipelineSink(
                    meta => captureState.VInfo = meta,
                    saved => captureState.AddSaved(saved));

                using (MessageBus.BeginScope("task"))
                {
                    await DownloadPipeline.RunAsync(downloadReq, downloadSink, null, ct).ConfigureAwait(false);
                }

                savedPaths = captureState.SnapshotSaved( );
                title = captureState.VInfo?.Title ?? preFetch.VInfo.Title;
            }

            var metaPage = selectedPages[0];
            var fallbackPage = preFetch.VInfo.PagesInfo.FirstOrDefault( );
            var result = new DownloadResultDto
            {
                Input = input,
                Api = CliCommon.ApiName(effectivePre.Api),
                Bvid = metaPage.Bvid,
                Aid = metaPage.Aid,
                EpId = metaPage.EpId,
                OwnerName = metaPage.OwnerName ?? fallbackPage?.OwnerName ?? "",
                OwnerMid = metaPage.OwnerMid ?? fallbackPage?.OwnerMid ?? "",
                Title = title,
                OutputDir = outputDir,
                MediaFiles = savedPaths,
            };

            if (!needSubtitles && !needDanmaku)
            {
                return result;
            }

            var subtitleMatchCount = 0;
            for (var i = 0; i < selectedPages.Count; i++)
            {
                ct.ThrowIfCancellationRequested( );
                var page = selectedPages[i];
                var basePath = CliCommon.BaseMediaPath(savedPaths, selectedPages, i, outputDir, title);

                if (needSubtitles)
                {
                    var tracks = await CliSupport.ListSubtitleTracksAsync(page, preFetch.Cfg, ct).ConfigureAwait(false);
                    var seenKeys = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var track in tracks)
                    {
                        if (!subtitleSelectors.Any(selector => MatchesTrack(track, selector)))
                        {
                            continue;
                        }

                        var key = $"{track.Id}|{track.IdStr}|{track.Lan}|{track.Url}";
                        if (!seenKeys.Add(key))
                        {
                            continue;
                        }

                        subtitleMatchCount++;
                        foreach (var format in subtitleFormats)
                        {
                            var text = await CliSupport.FetchSubtitleTextAsync(track, preFetch.Cfg, format, ct).ConfigureAwait(false);
                            var path = CliCommon.UniquePath(CliCommon.SubtitleOutputPath(basePath, track.Lan, format));
                            await CliCommon.WriteTextFileAtomicAsync(path, text, ct).ConfigureAwait(false);
                            result.SubtitleFiles.Add(path);
                        }
                    }
                }

                if (needDanmaku)
                {
                    var files = await CliSupport.DownloadDanmakuAsync(
                        page,
                        preFetch.Cfg,
                        full: danmakuMode == DanmakuMode.Full,
                        danmakuFormats,
                        assOptions,
                        basePath + ".danmaku",
                        ct).ConfigureAwait(false);
                    result.DanmakuFiles.AddRange(files);
                }
            }

            if (needSubtitles && subtitleMatchCount == 0)
            {
                throw new CliException(
                    ErrorMapping.ResourceUnavailable,
                    "subtitle_not_found",
                    $"未找到匹配的字幕轨道：{string.Join(", ", subtitleSelectors)}");
            }

            return result;
        }
        finally
        {
            CliCommon.CleanupEmptyTempDirs(outputDir, selectedPages);
        }
    }

    /// <summary>
    /// 构造元数据/字幕/弹幕预取请求：始终 Mux=None 以避免 ffmpeg 校验；
    /// noMedia 时进一步清空外部工具路径与 aria2c 开关，保证 --no-media 不依赖/不调用任何媒体工具。
    /// </summary>
    internal static DownloadRequest BuildPrefetchRequest(DownloadRequest baseReq, bool noMedia)
    {
        var req = baseReq with { Mux = MuxMode.None, Pages = "" };
        return noMedia
            ? req with { FFmpegPath = "", Mp4boxPath = "", Aria2cPath = "", Aria2cArgs = "", UseAria2c = false, Content = DownloadContent.None }
            : req;
    }

    private static bool MatchesTrack(SubtitleTrackInfo track, string selector)
    {
        var token = selector.Trim( );
        if (token.Length == 0)
        {
            return false;
        }

        if (token.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return token.Equals(track.Lan, StringComparison.OrdinalIgnoreCase)
               || token.Equals(track.LanDoc, StringComparison.OrdinalIgnoreCase)
               || (track.Id > 0 && token.Equals(track.Id.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))
               || (track.IdStr.Length > 0 && token.Equals(track.IdStr, StringComparison.OrdinalIgnoreCase));
    }

    internal enum DanmakuMode
    {
        None,
        Sample,
        Full,
    }

    internal static DanmakuMode ParseDanmakuMode(string? raw)
    {
        var value = (raw ?? "").Trim( );
        if (value == "D")
        {
            return DanmakuMode.Full;
        }

        return value.ToLowerInvariant( ) switch
        {
            "" or "none" => DanmakuMode.None,
            "d" or "sample" or "web" => DanmakuMode.Sample,
            "full" or "all" => DanmakuMode.Full,
            _ => throw new CliUsageException($"无效的 --danmaku 值：{raw}（可选 none/d/D）"),
        };
    }

    private static List<string> NormalizeFormats(string raw, string[] allowed, string optionName)
    {
        var values = raw.Split([',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(value => value.ToLowerInvariant( ))
            .Distinct(StringComparer.Ordinal)
            .ToList( );
        if (values.Count == 0)
        {
            throw new CliUsageException($"{optionName} 不能为空");
        }

        foreach (var value in values)
        {
            if (!allowed.Contains(value, StringComparer.Ordinal))
            {
                throw new CliUsageException($"无效的 {optionName} 值：{value}（可选：{string.Join('/', allowed)}）");
            }
        }

        return values;
    }

    private static int ParsePositiveInt(string raw, string optionName, int min, int max)
    {
        if (!int.TryParse(raw.Trim( ), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value < min || value > max)
        {
            throw new CliUsageException($"无效的 {optionName} 值：{raw}（应为 {min}–{max} 的整数）");
        }

        return value;
    }
}
