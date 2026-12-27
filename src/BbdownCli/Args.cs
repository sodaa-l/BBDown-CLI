namespace BbdownCli;

/// <summary>CLI 参数错误（退出码 2）。</summary>
internal sealed class CliUsageException(string message) : Exception(message);

/// <summary>CLI 自身分类错误（退出码由调用方指定）。</summary>
internal sealed class CliException(int exitCode, string category, string message, bool retryable = false) : Exception(message)
{
    public int ExitCode { get; } = exitCode;
    public string Category { get; } = category;
    public bool Retryable { get; } = retryable;
}

internal sealed class ParsedArgs
{
    public List<string> Positionals { get; } = [];
    public Dictionary<string, string> Single { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, List<string>> Multi { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Flags { get; } = new(StringComparer.Ordinal);

    public bool HasFlag(string name) => Flags.Contains(name);

    public string? Get(string name) => Single.TryGetValue(name, out var value) ? value : null;

    public string GetOrDefault(string name, string fallback) => Single.TryGetValue(name, out var value) && value.Length > 0 ? value : fallback;

    public List<string> GetList(string name)
    {
        return Multi.TryGetValue(name, out var values) ? values : [];
    }

    public string RequireInput()
    {
        if (Positionals.Count == 0)
        {
            throw new CliUsageException("缺少输入地址或 BV/av/ep/ss 编号");
        }

        if (Positionals.Count > 1)
        {
            throw new CliUsageException($"多余的位置参数：{string.Join(' ', Positionals.Skip(1))}");
        }

        var input = Positionals[0].Trim( );
        if (input.Length == 0)
        {
            throw new CliUsageException("输入不能为空");
        }

        return input;
    }
}

internal static class ArgParser
{
    private static readonly HashSet<string> GlobalFlags = new(StringComparer.Ordinal)
    {
        "json", "help", "version", "quiet", "no-progress",
    };

    private static readonly HashSet<string> GlobalValues = new(StringComparer.Ordinal)
    {
        // 子命令各自声明需要接受的全局值，避免 login 等命令静默忽略无意义选项
    };

    private static readonly Dictionary<string, string> ShortAliases = new(StringComparer.Ordinal)
    {
        ["-h"] = "--help",
        ["-V"] = "--version",
        ["-j"] = "--json",
        ["-q"] = "--quiet",
        ["-o"] = "--output-dir",
        ["-p"] = "--pages",
    };

    public static readonly HashSet<string> ResolveFlags = new(StringComparer.Ordinal)
    {
        "json", "help", "version", "quiet", "no-progress", "cookie-stdin", "include-durl", "no-subtitles",
    };

    public static readonly HashSet<string> ResolveValues = new(StringComparer.Ordinal)
    {
        "api", "cookie-file", "cookie-env", "pages", "durl-qn", "user-agent", "retry",
    };

    public static readonly HashSet<string> DownloadFlags = new(StringComparer.Ordinal)
    {
        "json", "help", "version", "quiet", "no-progress", "cookie-stdin",
        "video-only", "audio-only", "no-media", "embed-metadata", "use-aria2c", "single-thread", "no-force-http", "stop-on-error",
    };

    public static readonly HashSet<string> DownloadValues = new(StringComparer.Ordinal)
    {
        "api", "cookie-file", "cookie-env", "pages", "output-dir", "video-format", "audio-format",
        "durl-format", "mux", "ffmpeg-path", "mp4box-path", "subtitle", "subtitle-format",
        "danmaku", "danmaku-format", "danmaku-width", "danmaku-height", "danmaku-font", "danmaku-font-size",
        "user-agent", "retry", "aria2c-path", "aria2c-args", "encoding-priority", "dfn-priority", "audio-quality",
        "delay-per-page", "file-pattern", "multi-file-pattern",
    };

    public static readonly HashSet<string> LoginFlags = new(StringComparer.Ordinal)
    {
        "json", "help", "version", "quiet", "no-progress",
    };

    public static readonly HashSet<string> LoginValues = new(StringComparer.Ordinal)
    {
        "out", "qr-out",
    };

    public static readonly HashSet<string> SkillsFlags = new(StringComparer.Ordinal)
    {
        "full",
    };

    public static readonly HashSet<string> SkillsValues = new(StringComparer.Ordinal)
    {
        "ref",
    };

    public static ParsedArgs Parse(IEnumerable<string> rawArgs, HashSet<string> allowedFlags, HashSet<string> allowedValues)
    {
        var args = rawArgs.ToList( );
        var result = new ParsedArgs( );

        for (var i = 0; i < args.Count; i++)
        {
            var token = args[i];
            if (token == "--")
            {
                result.Positionals.AddRange(args.Skip(i + 1));
                break;
            }

            if (ShortAliases.TryGetValue(token, out var alias))
            {
                token = alias;
            }

            if (token.StartsWith("--", StringComparison.Ordinal))
            {
                var name = token[2..];
                string? inlineValue = null;
                var eq = name.IndexOf('=');
                if (eq >= 0)
                {
                    inlineValue = name[(eq + 1)..];
                    name = name[..eq];
                }

                if (name.Length == 0)
                {
                    throw new CliUsageException("无效的空选项");
                }

                if (GlobalFlags.Contains(name) || allowedFlags.Contains(name))
                {
                    if (inlineValue is not null)
                    {
                        throw new CliUsageException($"选项 --{name} 不接受值");
                    }

                    result.Flags.Add(name);
                    continue;
                }

                if (!GlobalValues.Contains(name) && !allowedValues.Contains(name))
                {
                    throw new CliUsageException($"未识别的选项：--{name}");
                }

                string value;
                if (inlineValue is not null)
                {
                    value = inlineValue;
                }
                else
                {
                    if (i + 1 >= args.Count)
                    {
                        throw new CliUsageException($"选项 --{name} 缺少值");
                    }

                    value = args[++i];
                }

                if (name is "subtitle" or "ref")
                {
                    if (!result.Multi.TryGetValue(name, out var list))
                    {
                        list = [];
                        result.Multi[name] = list;
                    }

                    list.Add(value);
                }
                else
                {
                    if (!result.Single.TryAdd(name, value))
                    {
                        throw new CliUsageException($"选项 --{name} 重复指定");
                    }
                }

                continue;
            }

            if (token.StartsWith('-') && token.Length > 1)
            {
                throw new CliUsageException($"未识别的选项：{token}");
            }

            result.Positionals.Add(token);
        }

        return result;
    }

    public static IEnumerable<string> SplitCommaList(IEnumerable<string> values)
    {
        foreach (var value in values)
        {
            foreach (var part in value.Split([',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                yield return part;
            }
        }
    }
}
