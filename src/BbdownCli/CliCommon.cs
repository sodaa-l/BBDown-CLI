using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

using BBDown.Core;
using BBDown.Core.Download;
using BBDown.Core.Entity;

namespace BbdownCli;

internal static partial class CliCommon
{
    public const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36";

    public static ApiType ParseApi(string? raw)
    {
        var value = (raw ?? "web").Trim( ).ToLowerInvariant( );
        return value switch
        {
            "web" => ApiType.Web,
            "tv" => ApiType.Tv,
            "app" => ApiType.App,
            "intl" => ApiType.Intl,
            _ => throw new CliUsageException($"无效的 --api 值：{raw}（可选 web/tv/app/intl）"),
        };
    }

    public static string LoadCookie(ParsedArgs args, TextReader? stdin = null)
    {
        return LoadCookie(
            args,
            Environment.GetEnvironmentVariable,
            ( ) => (stdin ?? Console.In).ReadToEnd( ),
            File.Exists,
            path => File.ReadAllText(path, Encoding.UTF8));
    }

    internal static string LoadCookie(
        ParsedArgs args,
        Func<string, string?> getEnv,
        Func<string> readStdin,
        Func<string, bool> fileExists,
        Func<string, string> readFile)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(getEnv);
        ArgumentNullException.ThrowIfNull(readStdin);
        ArgumentNullException.ThrowIfNull(fileExists);
        ArgumentNullException.ThrowIfNull(readFile);

        var file = args.Get("cookie-file");
        var envName = args.Get("cookie-env");
        var stdin = args.HasFlag("cookie-stdin");
        var sources = (file is not null ? 1 : 0) + (envName is not null ? 1 : 0) + (stdin ? 1 : 0);
        if (sources > 1)
        {
            throw new CliUsageException("--cookie-file、--cookie-env 与 --cookie-stdin 只能同时指定一个");
        }

        string raw;
        try
        {
            if (file is not null)
            {
                if (string.IsNullOrWhiteSpace(file))
                {
                    throw new CliException(ErrorMapping.Usage, "usage", "Cookie 文件路径不能为空");
                }

                if (!fileExists(file))
                {
                    throw new CliException(ErrorMapping.Usage, "usage", $"Cookie 文件不存在：{file}");
                }

                raw = readFile(file);
            }
            else if (envName is not null)
            {
                if (string.IsNullOrWhiteSpace(envName))
                {
                    throw new CliException(ErrorMapping.Usage, "usage", "--cookie-env 环境变量名不能为空");
                }

                var value = getEnv(envName);
                if (string.IsNullOrWhiteSpace(value))
                {
                    throw new CliException(ErrorMapping.Usage, "usage", $"环境变量未设置或为空：{envName}");
                }

                raw = value;
            }
            else if (stdin)
            {
                raw = readStdin( );
            }
            else
            {
                raw = getEnv("BBDOWN_COOKIE") ?? "";
            }
        }
        catch (IOException ex)
        {
            throw new CliException(ErrorMapping.Io, "io_error", $"读取 Cookie 失败：{ex.Message}");
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new CliException(ErrorMapping.Io, "io_error", $"读取 Cookie 失败：{ex.Message}");
        }

        return NormalizeCookie(raw);
    }

    public static string NormalizeCookie(string raw)
    {
        var value = (raw ?? "").Trim( ).TrimStart('\uFEFF').Trim( );
        if (value.StartsWith("Cookie:", StringComparison.OrdinalIgnoreCase))
        {
            value = value["Cookie:".Length..].Trim( );
        }

        if (value.Length == 0)
        {
            return "";
        }

        var parts = value
            .Split(['\r', '\n', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(part => part.Length > 0)
            .ToList( );
        return string.Join("; ", parts);
    }

    public static int ParseIntOption(string? raw, string optionName, int fallback, int min, int max)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        if (!int.TryParse(raw.Trim( ), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value < min || value > max)
        {
            throw new CliUsageException($"无效的 {optionName} 值：{raw}（应为 {min}–{max} 的整数）");
        }

        return value;
    }

    public static string DefaultPageSpec(string input, VInfo vInfo)
    {
        if (!string.IsNullOrWhiteSpace(vInfo.Index))
        {
            return vInfo.Index.Trim( );
        }

        var p = GetQueryPage(input);
        return p is > 0 ? p.Value.ToString(CultureInfo.InvariantCulture) : "1";
    }

    public static int? GetQueryPage(string input)
    {
        if (Uri.TryCreate(input, UriKind.Absolute, out var uri))
        {
            var match = QueryPageRegex( ).Match(uri.Query);
            if (match.Success && int.TryParse(match.Groups[1].Value, out var value) && value > 0)
            {
                return value;
            }
        }

        var fallback = InlinePageRegex( ).Match(input);
        return fallback.Success && int.TryParse(fallback.Groups[1].Value, out var p) && p > 0 ? p : null;
    }

    public static string SanitizeToken(string value)
    {
        var builder = new StringBuilder( );
        foreach (var ch in value.Trim( ))
        {
            builder.Append(char.IsAsciiLetterOrDigit(ch) || ch is '.' or '-' or '_' ? char.ToLowerInvariant(ch) : '_');
        }

        return builder.Length == 0 ? "und" : builder.ToString( );
    }

    public static string SanitizeFilename(string value)
    {
        var invalid = Path.GetInvalidFileNameChars( );
        var builder = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            builder.Append(ch < 32 || invalid.Contains(ch) ? '_' : ch);
        }

        var result = builder.ToString( ).Trim( ).TrimEnd('.');
        if (result.Length == 0)
        {
            result = "bbdown";
        }

        return result.Length > 120 ? result[..120] : result;
    }

    public static string SubtitleOutputPath(string basePath, string lan, string format)
    {
        return basePath + "." + SanitizeToken(lan) + "." + format;
    }

    public static string UniquePath(string path)
    {
        if (!File.Exists(path))
        {
            return path;
        }

        var dir = Path.GetDirectoryName(path) ?? "";
        var stem = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (var i = 1; i < 10000; i++)
        {
            var candidate = Path.Combine(dir, $"{stem}_{i}{ext}");
            if (!File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new IOException($"无法生成不覆盖已有文件的路径：{path}");
    }

    /// <summary>
    /// 原子写文件：同目录临时文件写完并落位后才替换目标，失败/取消时清理临时文件。
    /// 用于 Cookie、二维码与字幕等宿主直接写出的产物，避免留下半成品或程序目录外的意外文件。
    /// </summary>
    public static Task WriteTextFileAtomicAsync(string path, string content, CancellationToken ct, bool securePermissions = false)
    {
        return WriteBytesFileAtomicAsync(path, new UTF8Encoding(false).GetBytes(content), ct, securePermissions);
    }

    public static async Task WriteBytesFileAtomicAsync(string path, byte[] bytes, CancellationToken ct, bool securePermissions = false)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(bytes);
        var full = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tmp = Path.Combine(dir ?? "", $".{Path.GetFileName(full)}.{Guid.NewGuid( ):N}.tmp");
        try
        {
            await File.WriteAllBytesAsync(tmp, bytes, ct).ConfigureAwait(false);
            if (securePermissions)
            {
                if (OperatingSystem.IsWindows( ))
                {
                    RestrictWindowsFilePermissions(tmp);
                }
                else
                {
                    try
                    {
                        File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
                    }
                    catch
                    {
                        // 权限收紧失败不影响写入（与 Core 凭据保存策略一致）
                    }
                }
            }

            File.Move(tmp, full, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(tmp))
                {
                    File.Delete(tmp);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 清理临时文件失败不掩盖主流程异常
            }
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void RestrictWindowsFilePermissions(string path)
    {
        try
        {
            var currentUser = System.Security.Principal.WindowsIdentity.GetCurrent( ).User;
            if (currentUser is null)
            {
                return;
            }

            var security = new System.Security.AccessControl.FileSecurity( );
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(
                currentUser,
                System.Security.AccessControl.FileSystemRights.FullControl,
                System.Security.AccessControl.AccessControlType.Allow));
            System.IO.FileSystemAclExtensions.SetAccessControl(new FileInfo(path), security);
        }
        catch
        {
            // 权限收紧失败不影响写入（与 Core 凭据保存策略一致）
        }
    }

    /// <summary>
    /// 成功下载后清理 Core 可能留下的空临时目录（&lt;outputDir&gt;/.covers 与 &lt;outputDir&gt;/&lt;aid&gt;）。
    /// 只删除空目录，绝不删除用户文件或仍用于续传的非空分片目录。
    /// </summary>
    public static void CleanupEmptyTempDirs(string outputDir, IEnumerable<Page>? pages = null)
    {
        if (string.IsNullOrWhiteSpace(outputDir))
        {
            return;
        }

        try
        {
            TryDeleteEmptyDirectory(Path.Combine(outputDir, ".covers"));
            if (pages is not null)
            {
                foreach (var aid in pages.Select(page => page.Aid).Where(aid => !string.IsNullOrWhiteSpace(aid)).Distinct(StringComparer.Ordinal))
                {
                    TryDeleteEmptyDirectory(Path.Combine(outputDir, aid));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // 清理只是收尾优化，失败不影响已完成的下载结果
        }
    }

    private static void TryDeleteEmptyDirectory(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        if (!Directory.EnumerateFileSystemEntries(path).Any( ))
        {
            Directory.Delete(path);
        }
    }

    public static string ResourceKind(ResourceId id)
    {
        return id switch
        {
            ResourceId.Av => "av",
            ResourceId.Ep => "ep",
            ResourceId.Season => "season",
            ResourceId.CheeseEp => "cheese_ep",
            ResourceId.CheeseSeason => "cheese_season",
            ResourceId.Fav => "fav",
            ResourceId.MediaList => "media_list",
            ResourceId.Series => "series",
            ResourceId.Space => "space",
            ResourceId.WatchLater => "watch_later",
            ResourceId.LiveRoom => "live",
            ResourceId.OpusArticle => "opus",
            ResourceId.ReadList => "read_list",
            ResourceId.SpaceOpus => "space_opus",
            ResourceId.SpaceAudio => "space_audio",
            ResourceId.SpaceDynamic => "space_dynamic",
            ResourceId.Audio => "audio",
            _ => "unknown",
        };
    }

    public static string ApiName(ApiType api)
    {
        return api switch
        {
            ApiType.Web => "web",
            ApiType.Tv => "tv",
            ApiType.App => "app",
            ApiType.Intl => "intl",
            _ => "web",
        };
    }

    public static string BaseMediaPath(IReadOnlyList<string> savedPaths, IReadOnlyList<Page> selectedPages, int pageIndex, string outputDir, string title)
    {
        string? saved = null;
        if (savedPaths.Count == selectedPages.Count && pageIndex < savedPaths.Count)
        {
            saved = savedPaths[pageIndex];
        }
        else if (selectedPages.Count == 1 && savedPaths.Count > 0)
        {
            saved = savedPaths[0];
        }

        if (!string.IsNullOrEmpty(saved))
        {
            var dir = Path.GetDirectoryName(saved);
            var stem = Path.GetFileNameWithoutExtension(saved);
            return Path.Combine(string.IsNullOrEmpty(dir) ? outputDir : dir, stem);
        }

        var suffix = selectedPages.Count > 1 ? $" - P{selectedPages[pageIndex].Index}" : "";
        return Path.Combine(outputDir, SanitizeFilename(title + suffix));
    }

    [GeneratedRegex(@"[?&]p=(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex QueryPageRegex( );

    [GeneratedRegex(@"[?&]p=(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex InlinePageRegex( );
}
