namespace BbdownCli;

/// <summary>
/// 可测试的 CLI 入口：所有输出通过显式 TextWriter 注入，
/// 便于在不触碰真实控制台/网络的情况下验证帮助、版本、参数错误、JSON 契约与只读行为。
/// </summary>
internal static class CliApp
{
    public static async Task<int> RunAsync(
        string[] args,
        TextWriter stdout,
        TextWriter stderr,
        TextReader stdin,
        CancellationToken ct = default)
    {
        var jsonRequested = args.Any(static a => a == "--json" || a == "-j");
        var remaining = args.ToList( );
        if (remaining.Count == 0)
        {
            stdout.WriteLine(HelpTexts.General);
            return ErrorMapping.Usage;
        }

        var first = remaining[0];
        if (first is "--help" or "-h" or "help")
        {
            var topic = first == "help" && remaining.Count > 1 ? remaining[1] : "";
            stdout.WriteLine(HelpTexts.For(topic));
            return 0;
        }

        if (first is "--version" or "-V" or "version")
        {
            stdout.WriteLine(HelpTexts.VersionLine);
            return 0;
        }

        var command = first;
        remaining.RemoveAt(0);
        if (command is not ("resolve" or "download" or "login" or "skills"))
        {
            var host = new OutputHost(jsonRequested, stdout, stderr);
            host.WriteError(new CliException(ErrorMapping.Usage, "usage", $"未知子命令：{command}（可选 resolve / download / login / skills）"));
            return ErrorMapping.Usage;
        }

        OutputHost? output = null;
        try
        {
            ParsedArgs parsed = command switch
            {
                "resolve" => ArgParser.Parse(remaining, ArgParser.ResolveFlags, ArgParser.ResolveValues),
                "download" => ArgParser.Parse(remaining, ArgParser.DownloadFlags, ArgParser.DownloadValues),
                "login" => ArgParser.Parse(remaining, ArgParser.LoginFlags, ArgParser.LoginValues),
                _ => ArgParser.Parse(remaining, ArgParser.SkillsFlags, ArgParser.SkillsValues),
            };

            if (parsed.HasFlag("help"))
            {
                stdout.WriteLine(HelpTexts.ForCommand(command));
                return 0;
            }

            if (parsed.HasFlag("version"))
            {
                stdout.WriteLine(HelpTexts.VersionLine);
                return 0;
            }

            if (command == "skills")
            {
                if (parsed.HasFlag("json"))
                {
                    throw new CliUsageException("skills 命令输出纯文本，不支持 --json");
                }

                return SkillsCommand.Run(parsed, stdout);
            }

            output = new OutputHost(
                parsed.HasFlag("json"),
                stdout,
                stderr,
                quiet: parsed.HasFlag("quiet"),
                noProgress: parsed.HasFlag("no-progress"));
            output.Start( );

            if (command == "resolve")
            {
                var result = await ResolveCommand.RunAsync(parsed, output, ct, stdin).ConfigureAwait(false);
                if (output.JsonMode)
                {
                    output.WriteStdoutJson(result);
                }
                else
                {
                    WriteResolveHuman(output, result);
                }

                return 0;
            }

            if (command == "download")
            {
                var download = await DownloadCommand.RunAsync(parsed, output, ct, stdin).ConfigureAwait(false);
                if (output.JsonMode)
                {
                    output.WriteStdoutJson(download);
                }
                else
                {
                    WriteDownloadHuman(output, download);
                }

                return 0;
            }

            var login = await LoginCommand.RunAsync(parsed, output, ct).ConfigureAwait(false);
            if (output.JsonMode)
            {
                output.WriteStdoutJson(login);
            }
            else
            {
                output.WriteStdoutLine(login.CookieFile);
            }

            return 0;
        }
        catch (Exception ex)
        {
            var mapped = ErrorMapping.Map(ex, ct);
            output ??= new OutputHost(jsonRequested, stdout, stderr);
            output.WriteError(mapped);
            return mapped.ExitCode;
        }
        finally
        {
            output?.Dispose( );
        }
    }

    private static void WriteResolveHuman(OutputHost host, ResolveResultDto result)
    {
        host.WriteStdoutLine($"resource: {result.Resource.Kind} | {result.Resource.Title}");
        foreach (var page in result.Pages)
        {
            host.WriteStdoutLine($"P{page.Index} [{page.Aid}/{page.Cid}] {page.Title} ({page.DurationSeconds}s)");
            foreach (var video in page.Streams.Video)
            {
                host.WriteStdoutLine($"  video {video.FormatId} {video.QualityName} {video.Codec} {video.BandwidthKbps}kbps {video.Resolution} {video.FrameRate}fps{HdrSuffix(video)}");
            }

            foreach (var audio in page.Streams.Audio)
            {
                host.WriteStdoutLine($"  audio {audio.FormatId} {audio.QualityName} {audio.Codec} {audio.BandwidthKbps}kbps{AudioSuffix(audio)}");
            }

            foreach (var durl in page.Streams.Durl)
            {
                host.WriteStdoutLine($"  durl  {durl.FormatId} {durl.QualityName} {durl.Codec} {durl.SegmentCount} segments {durl.SizeBytes:0} bytes");
            }

            foreach (var subtitle in page.Subtitles)
            {
                host.WriteStdoutLine($"  sub   id={subtitle.Id} lan={subtitle.Lan} name={subtitle.LanDoc} ai={subtitle.IsAi} locked={subtitle.IsLocked} type={subtitle.Type}");
            }
        }
    }

    private static void WriteDownloadHuman(OutputHost host, DownloadResultDto result)
    {
        if (result.MediaFiles.Count == 0 && result.SubtitleFiles.Count == 0 && result.DanmakuFiles.Count == 0)
        {
            host.WriteStdoutLine(result.Title);
            return;
        }

        foreach (var file in result.MediaFiles.Concat(result.SubtitleFiles).Concat(result.DanmakuFiles))
        {
            host.WriteStdoutLine(file);
        }
    }

    private static string HdrSuffix(StreamDto stream)
    {
        var tags = new List<string>( );
        if (stream.Hdr)
        {
            tags.Add("HDR");
        }

        if (stream.DolbyVision)
        {
            tags.Add("DolbyVision");
        }

        return tags.Count == 0 ? "" : " [" + string.Join(',', tags) + "]";
    }

    private static string AudioSuffix(StreamDto stream)
    {
        var tags = new List<string>( );
        if (stream.Dolby)
        {
            tags.Add("Dolby");
        }

        if (stream.HiRes)
        {
            tags.Add("Hi-Res");
        }

        return tags.Count == 0 ? "" : " [" + string.Join(',', tags) + "]";
    }
}
