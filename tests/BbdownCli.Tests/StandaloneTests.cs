using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

using BBDown.Core.Download;
using BBDown.Core.Entity;
using BBDown.Core.Logging;
using BBDown.Core.Pipeline;
using BBDown.Core.Workflow;

namespace BbdownCli.Tests;

internal static class CliTestHelpers
{
    public static async Task<(int ExitCode, string Stdout, string Stderr)> RunCliAsync(params string[] args)
    {
        var stdout = new StringWriter( );
        var stderr = new StringWriter( );
        var code = await CliApp.RunAsync(args, stdout, stderr, new StringReader(""), CancellationToken.None);
        return (code, stdout.ToString( ), stderr.ToString( ));
    }

    public static string CreateTempDir( )
    {
        var dir = Path.Combine(Path.GetTempPath( ), "bbdown-cli-tests", Guid.NewGuid( ).ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static void DeleteTempDir(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch
        {
            // 测试清理失败不掩盖断言
        }
    }

    public static JsonDocument ParseLastJsonLine(string stderr)
    {
        var line = stderr.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Last( );
        return JsonDocument.Parse(line);
    }

    public static string[] KeysOf(JsonElement element)
    {
        return [.. element.EnumerateObject( ).Select(property => property.Name).OrderBy(name => name, StringComparer.Ordinal)];
    }
}

public sealed class CliAppContractTests
{
    [Fact]
    public async Task Version_UsesAssemblyVersionAndWritesStdoutOnly()
    {
        var (code, stdout, stderr) = await CliTestHelpers.RunCliAsync("--version");

        Assert.Equal(0, code);
        Assert.Equal($"bbdown-cli {HelpTexts.Version}", stdout.Trim( ));
        Assert.Equal("", stderr);
        Assert.Matches(new Regex(@"^\d+\.\d+\.\d+$"), HelpTexts.Version);
        Assert.Equal("0.1.0", HelpTexts.Version);
    }

    [Theory]
    [InlineData("--help", "bbdown-cli")]
    [InlineData("-h", "用法")]
    [InlineData("help", "login")]
    [InlineData("help resolve", "schema_version=1")]
    [InlineData("resolve --help", "--include-durl")]
    [InlineData("download -h", "--video-format")]
    [InlineData("login --help", "--out <path>")]
    [InlineData("help skills", "bbdown-cli skills list")]
    [InlineData("skills --help", "--ref")]
    public async Task HelpTopics_ExitZeroAndWriteStdout(string arguments, string expected)
    {
        var args = arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var (code, stdout, stderr) = await CliTestHelpers.RunCliAsync(args);

        Assert.Equal(0, code);
        Assert.Contains(expected, stdout, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("", stderr);
    }

    [Fact]
    public async Task SkillsList_PrintsBuiltinSkillsToStdoutOnly()
    {
        var (code, stdout, stderr) = await CliTestHelpers.RunCliAsync("skills", "list");

        Assert.Equal(0, code);
        Assert.Contains("core\t", stdout, StringComparison.Ordinal);
        Assert.Contains("resolve/download/login", stdout, StringComparison.Ordinal);
        Assert.Equal("", stderr);
    }

    [Fact]
    public async Task SkillsGetCore_PrintsEmbeddedVersionMatchedGuide()
    {
        var (code, stdout, stderr) = await CliTestHelpers.RunCliAsync("skills", "get", "core");

        Assert.Equal(0, code);
        Assert.Contains("# bbdown-cli 核心指南", stdout, StringComparison.Ordinal);
        Assert.Contains("bbdown-cli skills get core --ref commands", stdout, StringComparison.Ordinal);
        Assert.Contains("--no-media", stdout, StringComparison.Ordinal);
        Assert.Equal("", stderr);
    }

    [Fact]
    public async Task SkillsGetCore_SupportsReferenceAliasesAndMultipleRefs()
    {
        var single = await CliTestHelpers.RunCliAsync("skills", "get", "core", "--ref", "json-contract");
        Assert.Equal(0, single.ExitCode);
        Assert.Contains("# JSON 契约", single.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("# 命令与选项速查", single.Stdout, StringComparison.Ordinal);
        Assert.Equal("", single.Stderr);

        var alias = await CliTestHelpers.RunCliAsync("skills", "get", "core", "--ref", "references/commands.md");
        Assert.Equal(0, alias.ExitCode);
        Assert.Contains("# 命令与选项速查", alias.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("# JSON 契约", alias.Stdout, StringComparison.Ordinal);

        var multiple = await CliTestHelpers.RunCliAsync("skills", "get", "core", "--ref", "commands", "--ref", "workflows");
        Assert.Equal(0, multiple.ExitCode);
        Assert.Contains("# 命令与选项速查", multiple.Stdout, StringComparison.Ordinal);
        Assert.Contains("# 常见工作流与安全规则", multiple.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("# JSON 契约", multiple.Stdout, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SkillsGetCoreFull_PrintsMainGuideAndAllReferences()
    {
        var (code, stdout, stderr) = await CliTestHelpers.RunCliAsync("skills", "get", "core", "--full");

        Assert.Equal(0, code);
        Assert.Contains("# bbdown-cli 核心指南", stdout, StringComparison.Ordinal);
        Assert.Contains("# 命令与选项速查", stdout, StringComparison.Ordinal);
        Assert.Contains("# JSON 契约", stdout, StringComparison.Ordinal);
        Assert.Contains("# 常见工作流与安全规则", stdout, StringComparison.Ordinal);
        Assert.Contains("<!-- reference: references/commands.md -->", stdout, StringComparison.Ordinal);
        Assert.Equal("", stderr);
    }

    [Theory]
    [InlineData("skills")]
    [InlineData("skills bogus")]
    [InlineData("skills get")]
    [InlineData("skills get nope")]
    [InlineData("skills get core extra")]
    [InlineData("skills get core --ref nope")]
    [InlineData("skills get core --ref commands --full")]
    [InlineData("skills list --full")]
    [InlineData("skills list extra")]
    [InlineData("skills list --bogus")]
    public async Task SkillsErrors_ReturnUsageWithoutStdout(string arguments)
    {
        var args = arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var (code, stdout, stderr) = await CliTestHelpers.RunCliAsync(args);

        Assert.Equal(ErrorMapping.Usage, code);
        Assert.Equal("", stdout);
        Assert.Contains("[error] usage:", stderr, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SkillsJson_IsRejectedWithStructuredErrorAndNoSideEffects()
    {
        var (code, stdout, stderr) = await CliTestHelpers.RunCliAsync("skills", "get", "core", "--json");

        Assert.Equal(ErrorMapping.Usage, code);
        Assert.Equal("", stdout);
        using var doc = CliTestHelpers.ParseLastJsonLine(stderr);
        Assert.Equal("error", doc.RootElement.GetProperty("type").GetString( ));
        Assert.Equal("usage", doc.RootElement.GetProperty("error").GetProperty("category").GetString( ));
        Assert.Contains("不支持 --json", doc.RootElement.GetProperty("error").GetProperty("message").GetString( )!, StringComparison.Ordinal);

        var jsonFlag = await CliTestHelpers.RunCliAsync("skills", "list", "--json");
        Assert.Equal(ErrorMapping.Usage, jsonFlag.ExitCode);
        Assert.Equal("", jsonFlag.Stdout);
        using var jsonDoc = CliTestHelpers.ParseLastJsonLine(jsonFlag.Stderr);
        Assert.Contains("不支持 --json", jsonDoc.RootElement.GetProperty("error").GetProperty("message").GetString( )!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoArgs_PrintsGeneralHelpAndReturnsUsageExitCode()
    {
        var (code, stdout, stderr) = await CliTestHelpers.RunCliAsync();

        Assert.Equal(ErrorMapping.Usage, code);
        Assert.Contains("用法：", stdout, StringComparison.Ordinal);
        Assert.Equal("", stderr);
    }

    [Fact]
    public async Task UnknownSubcommand_HumanAndJsonErrorContract()
    {
        var human = await CliTestHelpers.RunCliAsync("bogus");
        Assert.Equal(ErrorMapping.Usage, human.ExitCode);
        Assert.Equal("", human.Stdout);
        Assert.Contains("[error] usage:", human.Stderr, StringComparison.Ordinal);

        var json = await CliTestHelpers.RunCliAsync("bogus", "--json");
        Assert.Equal(ErrorMapping.Usage, json.ExitCode);
        Assert.Equal("", json.Stdout);
        using var doc = CliTestHelpers.ParseLastJsonLine(json.Stderr);
        Assert.Equal(1, doc.RootElement.GetProperty("schema_version").GetInt32( ));
        Assert.Equal("error", doc.RootElement.GetProperty("type").GetString( ));
        var error = doc.RootElement.GetProperty("error");
        Assert.Equal(ErrorMapping.Usage, error.GetProperty("exit_code").GetInt32( ));
        Assert.Equal("usage", error.GetProperty("category").GetString( ));
        Assert.False(error.GetProperty("retryable").GetBoolean( ));
        Assert.Contains("bogus", error.GetProperty("message").GetString( )!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ResolveMissingInput_JsonErrorOnStderrAndEmptyStdout()
    {
        var (code, stdout, stderr) = await CliTestHelpers.RunCliAsync("resolve", "--json");

        Assert.Equal(ErrorMapping.Usage, code);
        Assert.Equal("", stdout);
        using var doc = CliTestHelpers.ParseLastJsonLine(stderr);
        Assert.Equal("error", doc.RootElement.GetProperty("type").GetString( ));
        Assert.Equal("usage", doc.RootElement.GetProperty("error").GetProperty("category").GetString( ));
        Assert.Contains("缺少输入", doc.RootElement.GetProperty("error").GetProperty("message").GetString( )!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnknownOption_JsonErrorOnStderrAndDoesNotTouchNetwork()
    {
        var (code, stdout, stderr) = await CliTestHelpers.RunCliAsync("download", "BV1xx411c7Xg", "--bogus", "--json");

        Assert.Equal(ErrorMapping.Usage, code);
        Assert.Equal("", stdout);
        using var doc = CliTestHelpers.ParseLastJsonLine(stderr);
        Assert.Equal("usage", doc.RootElement.GetProperty("error").GetProperty("category").GetString( ));
        Assert.Contains("--bogus", doc.RootElement.GetProperty("error").GetProperty("message").GetString( )!, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--mux bogus")]
    [InlineData("--video-only --audio-only")]
    [InlineData("--durl-format bad")]
    [InlineData("--durl-format durl_80 --api tv")]
    [InlineData("--durl-format durl_80 --video-format v32_avc_48")]
    [InlineData("--subtitle-format ass")]
    [InlineData("--danmaku x")]
    [InlineData("--danmaku-width 0")]
    [InlineData("--subtitle \"\"")]
    [InlineData("--user-agent \"\"")]
    [InlineData("--retry 99")]
    [InlineData("--delay-per-page -1")]
    [InlineData("--output-dir \"\"")]
    [InlineData("--no-media")]
    [InlineData("--no-media --danmaku none")]
    [InlineData("--no-media --subtitle \"\"")]
    [InlineData("--no-media --subtitle zh-CN --video-format v32_avc_48")]
    [InlineData("--no-media --subtitle zh-CN --audio-format a30216_m4a_67")]
    [InlineData("--no-media --subtitle zh-CN --durl-format durl_80")]
    [InlineData("--no-media --subtitle zh-CN --video-only")]
    [InlineData("--no-media --subtitle zh-CN --audio-only")]
    public async Task DownloadValidationErrors_ReturnUsageAndDoNotCreateOutputDir(string optionText)
    {
        var tempRoot = CliTestHelpers.CreateTempDir( );
        var outputDir = Path.Combine(tempRoot, "out");
        try
        {
            var extra = SplitArgs(optionText);
            var args = new List<string> { "download", "BV1xx411c7Xg", "--output-dir", outputDir, "--json" };
            args.AddRange(extra);
            var (code, stdout, stderr) = await CliTestHelpers.RunCliAsync([.. args]);

            Assert.Equal(ErrorMapping.Usage, code);
            Assert.Equal("", stdout);
            using var doc = CliTestHelpers.ParseLastJsonLine(stderr);
            Assert.Equal("usage", doc.RootElement.GetProperty("error").GetProperty("category").GetString( ));
            Assert.False(Directory.Exists(outputDir), $"非法参数不应创建输出目录：{optionText}");
        }
        finally
        {
            CliTestHelpers.DeleteTempDir(tempRoot);
        }
    }

    [Fact]
    public async Task DownloadMissingCookieFile_ReturnsUsageBeforeCreatingOutputDir()
    {
        var tempRoot = CliTestHelpers.CreateTempDir( );
        var outputDir = Path.Combine(tempRoot, "out");
        try
        {
            var missing = Path.Combine(tempRoot, "missing-cookie.txt");
            var (code, stdout, stderr) = await CliTestHelpers.RunCliAsync(
                "download", "BV1xx411c7Xg", "--output-dir", outputDir, "--cookie-file", missing, "--json");

            Assert.Equal(ErrorMapping.Usage, code);
            Assert.Equal("", stdout);
            using var doc = CliTestHelpers.ParseLastJsonLine(stderr);
            Assert.Equal("usage", doc.RootElement.GetProperty("error").GetProperty("category").GetString( ));
            Assert.False(Directory.Exists(outputDir));
        }
        finally
        {
            CliTestHelpers.DeleteTempDir(tempRoot);
        }
    }

    [Fact]
    public async Task DownloadInvalidArgs_DoNotReadStdinEvenWithCookieStdin()
    {
        var tempRoot = CliTestHelpers.CreateTempDir( );
        try
        {
            var stdout = new StringWriter( );
            var stderr = new StringWriter( );
            var stdin = new ThrowingTextReader( );
            var code = await CliApp.RunAsync(
                ["download", "BV1xx411c7Xg", "--cookie-stdin", "--mux", "bogus", "--output-dir", Path.Combine(tempRoot, "out"), "--json"],
                stdout,
                stderr,
                stdin,
                CancellationToken.None);

            Assert.Equal(ErrorMapping.Usage, code);
            Assert.False(stdin.WasRead);
            Assert.False(Directory.Exists(Path.Combine(tempRoot, "out")));
        }
        finally
        {
            CliTestHelpers.DeleteTempDir(tempRoot);
        }
    }

    [Fact]
    public async Task LoginMissingOut_ReturnsUsageJsonWithoutNetworkOrFiles()
    {
        var before = SnapshotProgramDir( );
        var (code, stdout, stderr) = await CliTestHelpers.RunCliAsync("login", "--json");

        Assert.Equal(ErrorMapping.Usage, code);
        Assert.Equal("", stdout);
        using var doc = CliTestHelpers.ParseLastJsonLine(stderr);
        Assert.Equal("usage", doc.RootElement.GetProperty("error").GetProperty("category").GetString( ));
        Assert.Contains("--out", doc.RootElement.GetProperty("error").GetProperty("message").GetString( )!, StringComparison.Ordinal);
        Assert.Equal(before, SnapshotProgramDir( ));
        AssertProgramDirHasNoCredentialFiles( );
    }

    [Fact]
    public async Task LoginConflictingOrDirectoryPaths_ReturnUsageWithoutNetwork()
    {
        var tempRoot = CliTestHelpers.CreateTempDir( );
        try
        {
            var same = Path.Combine(tempRoot, "same.txt");
            var conflict = await CliTestHelpers.RunCliAsync("login", "--out", same, "--qr-out", same, "--json");
            Assert.Equal(ErrorMapping.Usage, conflict.ExitCode);
            Assert.False(File.Exists(same));

            var dirOut = await CliTestHelpers.RunCliAsync("login", "--out", tempRoot, "--json");
            Assert.Equal(ErrorMapping.Usage, dirOut.ExitCode);
            Assert.Empty(Directory.GetFiles(tempRoot));
        }
        finally
        {
            CliTestHelpers.DeleteTempDir(tempRoot);
        }
    }

    private static string[] SplitArgs(string text)
    {
        var result = new List<string>( );
        var current = new StringBuilder( );
        var quoted = false;
        foreach (var ch in text)
        {
            if (ch == '"')
            {
                quoted = !quoted;
                continue;
            }

            if (ch == ' ' && !quoted)
            {
                if (current.Length > 0)
                {
                    result.Add(current.ToString( ));
                    current.Clear( );
                }

                continue;
            }

            current.Append(ch);
        }

        if (current.Length > 0)
        {
            result.Add(current.ToString( ));
        }

        return [.. result];
    }

    private static string[] SnapshotProgramDir( )
    {
        return [.. Directory.GetFileSystemEntries(AppContext.BaseDirectory)
            .Select(Path.GetFileName)
            .Where(name => name is not null)
            .Select(name => name!)
            .OrderBy(name => name, StringComparer.Ordinal)];
    }

    private static void AssertProgramDirHasNoCredentialFiles( )
    {
        Assert.False(File.Exists(Path.Combine(AppContext.BaseDirectory, "BBDown.data")));
        Assert.False(File.Exists(Path.Combine(AppContext.BaseDirectory, "BBDown.config")));
        Assert.False(File.Exists(Path.Combine(AppContext.BaseDirectory, "BBDown.archives")));
        Assert.False(File.Exists(Path.Combine(AppContext.BaseDirectory, "qrcode.png")));
    }

    private sealed class ThrowingTextReader : TextReader
    {
        public bool WasRead { get; private set; }

        public override int Read( )
        {
            WasRead = true;
            throw new InvalidOperationException("不应读取 stdin");
        }

        public override string ReadToEnd( )
        {
            WasRead = true;
            throw new InvalidOperationException("不应读取 stdin");
        }
    }
}

public sealed class OutputHostStandaloneTests
{
    [Fact]
    public void Quiet_SuppressesInfoButStillWritesErrors()
    {
        var stdout = new StringWriter( );
        var stderr = new StringWriter( );
        var host = new OutputHost(false, stdout, stderr, quiet: true);
        host.LogInfo("隐藏日志");
        host.WriteError(new CliException(ErrorMapping.Usage, "usage", "仍然显示"));

        Assert.Equal("", stdout.ToString( ));
        Assert.DoesNotContain("隐藏日志", stderr.ToString( ), StringComparison.Ordinal);
        Assert.Contains("仍然显示", stderr.ToString( ), StringComparison.Ordinal);
    }

    [Fact]
    public void HumanProgress_EmitsReadableSampleAndHonorsNoProgress()
    {
        var stdout = new StringWriter( );
        var stderr = new StringWriter( );
        var host = new OutputHost(false, stdout, stderr);
        host.Start( );
        try
        {
            using var scope = MessageBus.BeginScope("human-progress-test");
            using (ProgressBus.BeginStage("下载"))
            {
                ProgressBus.Publish(0.5, 1024, 2048, "片内");
            }
        }
        finally
        {
            host.Dispose( );
        }

        var text = stderr.ToString( );
        Assert.Contains("[progress] start 下载", text, StringComparison.Ordinal);
        Assert.Contains("50.0%", text, StringComparison.Ordinal);
        Assert.Contains("1.0 KB", text, StringComparison.Ordinal);
        Assert.Contains("[progress] end", text, StringComparison.Ordinal);

        var quietErr = new StringWriter( );
        var quietHost = new OutputHost(false, new StringWriter( ), quietErr, noProgress: true);
        quietHost.Start( );
        try
        {
            using var scope = MessageBus.BeginScope("no-progress-test");
            using (ProgressBus.BeginStage("下载"))
            {
                ProgressBus.Publish(0.5, 1024, 2048, "detail");
            }
        }
        finally
        {
            quietHost.Dispose( );
        }

        Assert.DoesNotContain("[progress]", quietErr.ToString( ), StringComparison.Ordinal);
    }

    [Fact]
    public void JsonProgress_KeepsSchemaFieldsAndSupportsNoProgress()
    {
        var stderr = new StringWriter( );
        var host = new OutputHost(true, new StringWriter( ), stderr);
        host.Start( );
        try
        {
            using var scope = MessageBus.BeginScope("json-progress-test");
            using (ProgressBus.BeginStage("下载"))
            {
                ProgressBus.Publish(0.25, 512, 1024);
            }
        }
        finally
        {
            host.Dispose( );
        }

        var lines = stderr.ToString( ).Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        JsonDocument? sample = null;
        foreach (var line in lines)
        {
            var doc = JsonDocument.Parse(line);
            if (doc.RootElement.TryGetProperty("type", out var type) && type.GetString( ) == "progress"
                && doc.RootElement.GetProperty("event").GetString( ) == "sample")
            {
                sample = doc;
                break;
            }

            doc.Dispose( );
        }

        Assert.NotNull(sample);
        Assert.Equal("progress", sample.RootElement.GetProperty("type").GetString( ));
        Assert.Equal(0.25, sample.RootElement.GetProperty("ratio").GetDouble( ));
        Assert.Equal(512, sample.RootElement.GetProperty("total_bytes").GetInt64( ));
        Assert.Equal(1024, sample.RootElement.GetProperty("speed").GetDouble( ));
        Assert.False(sample.RootElement.TryGetProperty("detail", out _));
        sample.Dispose( );

        var noProgressErr = new StringWriter( );
        var noProgressHost = new OutputHost(true, new StringWriter( ), noProgressErr, noProgress: true);
        noProgressHost.Start( );
        try
        {
            using var scope = MessageBus.BeginScope("json-no-progress-test");
            using (ProgressBus.BeginStage("下载"))
            {
                ProgressBus.Publish(0.25, 512, 1024);
            }
        }
        finally
        {
            noProgressHost.Dispose( );
        }

        Assert.Equal("", noProgressErr.ToString( ));
    }
}

public sealed class CookieInjectionTests
{
    [Fact]
    public void CookieFile_ReadsAndNormalizesWithoutReadingStdinOrEnv()
    {
        var args = Parse(["--cookie-file", "cookie.txt"]);
        var envCalled = false;
        var stdinCalled = false;
        var cookie = CliCommon.LoadCookie(
            args,
            name => { envCalled = true; return "OTHER=x"; },
            ( ) => { stdinCalled = true; return "cookieStdinSecret"; },
            path => path == "cookie.txt",
            path => "\uFEFFCookie: cookieFileSecret\r\nbili_jct=csrfToken\r\n");

        Assert.Equal("cookieFileSecret; bili_jct=csrfToken", cookie);
        Assert.False(envCalled);
        Assert.False(stdinCalled);
    }

    [Fact]
    public void CookieEnv_ReadsNamedVariableAndRejectsMissingOrEmpty()
    {
        var args = Parse(["--cookie-env", "MY_COOKIE"]);
        var cookie = CliCommon.LoadCookie(
            args,
            name => name == "MY_COOKIE" ? "cookieEnvSecret" : null,
            ( ) => throw new InvalidOperationException("不应读取 stdin"),
            _ => false,
            _ => "");
        Assert.Equal("cookieEnvSecret", cookie);

        foreach (var value in new[] { null, "", "   " })
        {
            var ex = Assert.Throws<CliException>(() => CliCommon.LoadCookie(
                args,
                _ => value,
                ( ) => "",
                _ => false,
                _ => ""));
            Assert.Equal(ErrorMapping.Usage, ex.ExitCode);
            Assert.Equal("usage", ex.Category);
            Assert.Contains("MY_COOKIE", ex.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void CookieStdin_ReadsOnlyWhenExplicitAndFallbackUsesBbdownCookie()
    {
        var stdinArgs = Parse(["--cookie-stdin"]);
        var cookie = CliCommon.LoadCookie(
            stdinArgs,
            _ => "BBDOWN_COOKIE=x",
            ( ) => "cookieStdinSecret",
            _ => false,
            _ => "");
        Assert.Equal("cookieStdinSecret", cookie);

        var fallbackArgs = Parse([]);
        var envName = "";
        var stdinCalled = false;
        var fallback = CliCommon.LoadCookie(
            fallbackArgs,
            name => { envName = name; return "cookieFallbackSecret"; },
            ( ) => { stdinCalled = true; return "cookieStdinSecret"; },
            _ => false,
            _ => "");
        Assert.Equal("BBDOWN_COOKIE", envName);
        Assert.Equal("cookieFallbackSecret", fallback);
        Assert.False(stdinCalled);
    }

    [Fact]
    public void CookieSources_AreMutuallyExclusive()
    {
        var args = Parse(["--cookie-file", "cookie.txt", "--cookie-env", "BBDOWN_COOKIE"]);
        var ex = Assert.Throws<CliUsageException>(() => CliCommon.LoadCookie(args, _ => "", ( ) => "", _ => false, _ => ""));
        Assert.Contains("只能同时指定一个", ex.Message, StringComparison.Ordinal);

        var args2 = Parse(["--cookie-env", "A", "--cookie-stdin"]);
        Assert.Throws<CliUsageException>(() => CliCommon.LoadCookie(args2, _ => "", ( ) => "", _ => false, _ => ""));
    }

    [Fact]
    public void CookieFile_MissingOrIoFailureMapsUsageAndIo()
    {
        var args = Parse(["--cookie-file", "missing.txt"]);
        var missing = Assert.Throws<CliException>(() => CliCommon.LoadCookie(args, _ => "", ( ) => "", _ => false, _ => ""));
        Assert.Equal(ErrorMapping.Usage, missing.ExitCode);
        Assert.Equal("usage", missing.Category);

        var io = Assert.Throws<CliException>(() => CliCommon.LoadCookie(
            args,
            _ => "",
            ( ) => "",
            _ => true,
            _ => throw new IOException("disk error")));
        Assert.Equal(ErrorMapping.Io, io.ExitCode);
        Assert.Equal("io_error", io.Category);

        var denied = Assert.Throws<CliException>(() => CliCommon.LoadCookie(
            args,
            _ => "",
            ( ) => "",
            _ => true,
            _ => throw new UnauthorizedAccessException("denied")));
        Assert.Equal(ErrorMapping.Io, denied.ExitCode);
        Assert.Equal("io_error", denied.Category);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData("cookieRaw", "cookieRaw")]
    [InlineData("Cookie: cookieRaw", "cookieRaw")]
    [InlineData("cookieRaw;;  bili_jct=b ; ", "cookieRaw; bili_jct=b")]
    [InlineData("cookieRaw\r\nbili_jct=b\n", "cookieRaw; bili_jct=b")]
    public void NormalizeCookie_TrimsPrefixAndSeparators(string raw, string expected)
    {
        Assert.Equal(expected, CliCommon.NormalizeCookie(raw));
    }

    [Fact]
    public void ParseIntOption_ValidatesBounds()
    {
        Assert.Equal(3, CliCommon.ParseIntOption(null, "--retry", 3, 0, 20));
        Assert.Equal(0, CliCommon.ParseIntOption("0", "--retry", 3, 0, 20));
        Assert.Equal(20, CliCommon.ParseIntOption(" 20 ", "--retry", 3, 0, 20));
        Assert.Throws<CliUsageException>(() => CliCommon.ParseIntOption("-1", "--retry", 3, 0, 20));
        Assert.Throws<CliUsageException>(() => CliCommon.ParseIntOption("abc", "--retry", 3, 0, 20));
    }

    [Fact]
    public void Redact_MasksAdditionalCookieKeysAndFullSecret()
    {
        var host = new OutputHost(false);
        host.SetCookieSecret("cookieRaw; bili_jct=def");
        var redacted = host.Redact("DedeUserID=12345; cookieRaw; bili_jct=def; access_key=tk");
        Assert.DoesNotContain("12345", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("cookieRaw", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("bili_jct=def", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("access_key=tk", redacted, StringComparison.Ordinal);
    }

    private static ParsedArgs Parse(string[] args)
    {
        return ArgParser.Parse(args, ArgParser.ResolveFlags, ArgParser.ResolveValues);
    }
}

public sealed class LoginCommandTests
{
    [Fact]
    public async Task ExplicitOutAndQr_WritesOnlyExplicitFilesAndRedactsSecret()
    {
        var tempRoot = CliTestHelpers.CreateTempDir( );
        try
        {
            var outPath = Path.Combine(tempRoot, "cookies", "bili-cookie.txt");
            var qrPath = Path.Combine(tempRoot, "qr.png");
            var args = ArgParser.Parse(["--out", outPath, "--qr-out", qrPath], ArgParser.LoginFlags, ArgParser.LoginValues);
            var stdout = new StringWriter( );
            var stderr = new StringWriter( );
            var host = new OutputHost(true, stdout, stderr);
            var loginCalled = false;
            WebLoginDelegate fake = async (showQr, _, token) =>
            {
                loginCalled = true;
                Assert.NotNull(showQr);
                await showQr!("https://account.bilibili.com/h5/scan?qr=test");
                return ("Cookie: cookieLoginSecret\r\nbili_jct=csrfToken", "refresh-token-value");
            };

            var result = await LoginCommand.RunAsync(args, host, fake, CancellationToken.None);

            Assert.True(loginCalled);
            Assert.Equal(1, result.SchemaVersion);
            Assert.Equal("login", result.Command);
            Assert.Equal("web", result.Channel);
            Assert.Equal(Path.GetFullPath(outPath), result.CookieFile);
            Assert.Equal("cookieLoginSecret; bili_jct=csrfToken", await File.ReadAllTextAsync(outPath, TestContext.Current.CancellationToken));
            var qrBytes = await File.ReadAllBytesAsync(qrPath, TestContext.Current.CancellationToken);
            Assert.True(qrBytes.Length > 8);
            Assert.Equal((byte) 0x89, qrBytes[0]);
            Assert.Equal((byte) 0x50, qrBytes[1]);
            Assert.Equal((byte) 0x4E, qrBytes[2]);
            Assert.Equal((byte) 0x47, qrBytes[3]);

            var stderrText = stderr.ToString( );
            Assert.Contains("█", stderrText, StringComparison.Ordinal);
            Assert.DoesNotContain("cookieLoginSecret", stderrText, StringComparison.Ordinal);
            Assert.DoesNotContain("csrfToken", stderrText, StringComparison.Ordinal);
            Assert.DoesNotContain("cookieLoginSecret", stdout.ToString( ), StringComparison.Ordinal);
            Assert.DoesNotContain("csrfToken", stdout.ToString( ), StringComparison.Ordinal);
            foreach (var line in stderrText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                using var json = JsonDocument.Parse(line);
                Assert.Equal("log", json.RootElement.GetProperty("type").GetString( ));
            }

            var files = Directory.GetFiles(tempRoot, "*", SearchOption.AllDirectories);
            Assert.DoesNotContain(files, file => file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(files, file => Path.GetFileName(file) == "BBDown.data");
            Assert.Single(files, file => file == Path.GetFullPath(qrPath));
            Assert.Single(files, file => file == Path.GetFullPath(outPath));
        }
        finally
        {
            CliTestHelpers.DeleteTempDir(tempRoot);
        }
    }

    [Fact]
    public async Task WithoutQrOut_DoesNotWriteQrOrCredentialFilesByDefault()
    {
        var tempRoot = CliTestHelpers.CreateTempDir( );
        try
        {
            var outPath = Path.Combine(tempRoot, "cookie.txt");
            var args = ArgParser.Parse(["--out", outPath], ArgParser.LoginFlags, ArgParser.LoginValues);
            var stderr = new StringWriter( );
            var host = new OutputHost(false, new StringWriter( ), stderr);
            WebLoginDelegate fake = async (showQr, _, _) =>
            {
                await showQr!("https://account.bilibili.com/h5/scan?qr=test");
                return ("cookieOnly", null);
            };

            await LoginCommand.RunAsync(args, host, fake, CancellationToken.None);

            var files = Directory.GetFiles(tempRoot, "*", SearchOption.AllDirectories);
            Assert.Equal(Path.GetFullPath(outPath), Assert.Single(files));
            Assert.Contains("█", stderr.ToString( ), StringComparison.Ordinal);
        }
        finally
        {
            CliTestHelpers.DeleteTempDir(tempRoot);
        }
    }

    [Fact]
    public async Task ExpiredOrCancelledLogin_ReturnsAuthRequiredAndWritesNoCredential()
    {
        var tempRoot = CliTestHelpers.CreateTempDir( );
        try
        {
            var outPath = Path.Combine(tempRoot, "cookie.txt");
            var qrPath = Path.Combine(tempRoot, "qr.png");
            var args = ArgParser.Parse(["--out", outPath, "--qr-out", qrPath], ArgParser.LoginFlags, ArgParser.LoginValues);
            WebLoginDelegate expired = async (showQr, _, _) =>
            {
                Assert.NotNull(showQr);
                await showQr!("https://account.bilibili.com/h5/scan?qr=expired");
                return (null, null);
            };

            var ex = await Assert.ThrowsAsync<CliException>(() =>
                LoginCommand.RunAsync(args, new OutputHost(false, new StringWriter( ), new StringWriter( )), expired, CancellationToken.None));
            Assert.Equal(ErrorMapping.AuthRequired, ex.ExitCode);
            Assert.Equal("auth_required", ex.Category);
            Assert.False(File.Exists(outPath));
            Assert.False(File.Exists(qrPath));

            using var cts = new CancellationTokenSource( );
            WebLoginDelegate cancelNow = async (showQr, _, token) =>
            {
                await showQr!("https://account.bilibili.com/h5/scan?qr=cancelled");
                throw new OperationCanceledException(token);
            };
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                LoginCommand.RunAsync(args, new OutputHost(false, new StringWriter( ), new StringWriter( )), cancelNow, cts.Token));
            Assert.False(File.Exists(outPath));
            Assert.False(File.Exists(qrPath));
            Assert.Empty(Directory.GetFileSystemEntries(tempRoot));
        }
        finally
        {
            CliTestHelpers.DeleteTempDir(tempRoot);
        }
    }

    [Fact]
    public async Task Login_ValidatesExplicitOutputPathBeforeCallingNetwork()
    {
        var tempRoot = CliTestHelpers.CreateTempDir( );
        try
        {
            var called = false;
            WebLoginDelegate fake = (_, _, _) =>
            {
                called = true;
                return Task.FromResult<(string?, string?)>((null, null));
            };

            foreach (var args in new[]
            {
                ArgParser.Parse([], ArgParser.LoginFlags, ArgParser.LoginValues),
                ArgParser.Parse(["--out", ""], ArgParser.LoginFlags, ArgParser.LoginValues),
                ArgParser.Parse(["--out", tempRoot], ArgParser.LoginFlags, ArgParser.LoginValues),
                ArgParser.Parse(["--out", Path.Combine(tempRoot, "a"), "--qr-out", Path.Combine(tempRoot, "a")], ArgParser.LoginFlags, ArgParser.LoginValues),
            })
            {
                await Assert.ThrowsAsync<CliUsageException>(() =>
                    LoginCommand.RunAsync(args, new OutputHost(false, new StringWriter( ), new StringWriter( )), fake, CancellationToken.None));
            }

            Assert.False(called);
            Assert.Empty(Directory.GetFileSystemEntries(tempRoot));
        }
        finally
        {
            CliTestHelpers.DeleteTempDir(tempRoot);
        }
    }

    [Fact]
    public async Task Login_WriteFailureMapsToIoAndLeavesNoTempFile()
    {
        var tempRoot = CliTestHelpers.CreateTempDir( );
        try
        {
            var blocker = Path.Combine(tempRoot, "blocker");
            await File.WriteAllTextAsync(blocker, "file, not directory", TestContext.Current.CancellationToken);
            var outPath = Path.Combine(blocker, "cookie.txt");
            var args = ArgParser.Parse(["--out", outPath], ArgParser.LoginFlags, ArgParser.LoginValues);
            WebLoginDelegate fake = (_, _, _) => Task.FromResult<(string?, string?)>(("cookieWriteFail", null));

            var ex = await Assert.ThrowsAsync<CliException>(() =>
                LoginCommand.RunAsync(args, new OutputHost(false, new StringWriter( ), new StringWriter( )), fake, CancellationToken.None));
            Assert.Equal(ErrorMapping.Io, ex.ExitCode);
            Assert.Equal("io_error", ex.Category);
            Assert.Equal(blocker, Assert.Single(Directory.GetFileSystemEntries(tempRoot)));
            Assert.DoesNotContain("cookieWriteFail", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            CliTestHelpers.DeleteTempDir(tempRoot);
        }
    }

    [Fact]
    public void RenderAsciiQr_ReturnsNonEmptyArt()
    {
        var art = LoginCommand.RenderAsciiQr("https://example.invalid/qr");
        Assert.Contains("█", art, StringComparison.Ordinal);
        Assert.True(art.Split('\n').Length > 5);
    }
}

public sealed class ContractSerializationTests
{
    [Fact]
    public void ResolveDto_SerializesSchemaVersion1WithStableSnakeCaseFields()
    {
        var dto = new ResolveResultDto
        {
            Input = "BV1xx411c7Xg",
            Api = "web",
            Resource = new ResourceDto
            {
                Kind = "av",
                Bvid = "BV1xx411c7Xg",
                Aid = "271",
                EpId = "",
                Title = "中文标题",
                OwnerName = "UP",
                OwnerMid = "2",
                Pages = [new PageDto { Index = 1, Bvid = "BV1xx411c7Xg", Aid = "271", Cid = "3659795", Title = "", DurationSeconds = 1213 }],
            },
            Pages =
            [
                new ResolvedPageDto
                {
                    Index = 1,
                    Bvid = "BV1xx411c7Xg",
                    Aid = "271",
                    Cid = "3659795",
                    DurationSeconds = 1213,
                    ParsedDurationSeconds = 1213,
                    Streams = new StreamsDto
                    {
                        Video =
                        [
                            new StreamDto
                            {
                                Kind = "video",
                                FormatId = "v32_avc_48",
                                QualityId = "32",
                                QualityName = "480P 清晰",
                                Codec = "AVC",
                                BandwidthKbps = 48,
                                Url = "https://example.invalid/video",
                                Width = 640,
                                Height = 480,
                                Resolution = "640x480",
                                FrameRate = "20",
                            },
                        ],
                        Audio =
                        [
                            new StreamDto
                            {
                                Kind = "audio",
                                FormatId = "a30216_m4a_67",
                                QualityId = "30216",
                                QualityName = "64K",
                                Codec = "M4A",
                                BandwidthKbps = 67,
                                Url = "https://example.invalid/audio",
                            },
                        ],
                        Durl =
                        [
                            new StreamDto
                            {
                                Kind = "durl",
                                FormatId = "durl_64",
                                QualityId = "64",
                                SegmentCount = 1,
                                SegmentUrls = ["https://example.invalid/clip"],
                            },
                        ],
                    },
                    Subtitles =
                    [
                        new SubtitleTrackDto
                        {
                            Id = 123,
                            IdStr = "123",
                            Lan = "zh-CN",
                            LanDoc = "中文（简体）",
                            AiStatus = 2,
                            AiType = 3,
                            Url = "https://example.invalid/sub",
                        },
                    ],
                },
            ],
        };

        var json = CliJson.Serialize(dto);
        Assert.Contains("\"中文标题\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\\u4e2d", json, StringComparison.OrdinalIgnoreCase);

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        Assert.Equal(1, root.GetProperty("schema_version").GetInt32( ));
        Assert.Equal("resolve", root.GetProperty("command").GetString( ));
        Assert.Equal(
            ["api", "command", "input", "pages", "resource", "schema_version"],
            CliTestHelpers.KeysOf(root));
        Assert.Equal(
            ["aid", "bvid", "cover_url", "description", "ep_id", "is_bangumi", "is_cheese", "is_interactive", "kind", "owner_mid", "owner_name", "pages", "pub_time", "title"],
            CliTestHelpers.KeysOf(root.GetProperty("resource")));
        Assert.Equal(
            ["aid", "bvid", "cid", "duration_seconds", "ep_id", "index", "parsed_duration_seconds", "streams", "subtitles", "title"],
            CliTestHelpers.KeysOf(root.GetProperty("pages")[0]));
        Assert.Equal(
            ["backup_urls", "bandwidth_kbps", "codec", "dolby", "dolby_vision", "duration_seconds", "format_id", "frame_rate", "hdr", "height", "hi_res", "kind", "quality_id", "quality_name", "resolution", "segment_count", "segment_urls", "size_bytes", "url", "width"],
            CliTestHelpers.KeysOf(root.GetProperty("pages")[0].GetProperty("streams").GetProperty("video")[0]));
        Assert.Equal(
            ["ai_status", "ai_type", "author_mid", "id", "id_str", "is_ai", "is_locked", "lan", "lan_doc", "type", "url"],
            CliTestHelpers.KeysOf(root.GetProperty("pages")[0].GetProperty("subtitles")[0]));
        Assert.Equal("BV1xx411c7Xg", root.GetProperty("resource").GetProperty("bvid").GetString( ));
        Assert.Equal("271", root.GetProperty("resource").GetProperty("aid").GetString( ));
        Assert.Equal("BV1xx411c7Xg", root.GetProperty("pages")[0].GetProperty("bvid").GetString( ));
        var subtitle = root.GetProperty("pages")[0].GetProperty("subtitles")[0];
        Assert.Equal(2, subtitle.GetProperty("ai_status").GetInt32( ));
        Assert.Equal(3, subtitle.GetProperty("ai_type").GetInt32( ));
    }

    [Fact]
    public void DownloadLoginErrorAndEventDtos_KeepStableFields()
    {
        var download = CliJson.Serialize(new DownloadResultDto
        {
            Input = "BV1xx411c7Xg",
            Api = "web",
            Bvid = "BV1xx411c7Xg",
            Aid = "271",
            EpId = "",
            OwnerName = "UP",
            OwnerMid = "2",
            Title = "标题",
            OutputDir = "D:\\out",
            MediaFiles = ["D:\\out\\a.m4a"],
        });
        using (var doc = JsonDocument.Parse(download))
        {
            Assert.Equal(1, doc.RootElement.GetProperty("schema_version").GetInt32( ));
            Assert.Equal("download", doc.RootElement.GetProperty("command").GetString( ));
            Assert.Equal(
                ["aid", "api", "bvid", "command", "danmaku_files", "ep_id", "input", "media_files", "output_dir", "owner_mid", "owner_name", "schema_version", "subtitle_files", "title"],
                CliTestHelpers.KeysOf(doc.RootElement));
            Assert.Equal("BV1xx411c7Xg", doc.RootElement.GetProperty("bvid").GetString( ));
            Assert.Equal("271", doc.RootElement.GetProperty("aid").GetString( ));
        }

        var noMedia = CliJson.Serialize(new DownloadResultDto
        {
            Input = "BV1xx411c7Xg",
            Api = "web",
            Bvid = "BV1xx411c7Xg",
            Aid = "271",
            EpId = "",
            OwnerName = "UP",
            OwnerMid = "2",
            Title = "标题",
            OutputDir = "D:\\out",
            MediaFiles = [],
            SubtitleFiles = ["D:\\out\\标题.zh-cn.srt"],
            DanmakuFiles = ["D:\\out\\标题.danmaku.xml", "D:\\out\\标题.danmaku.ass"],
        });
        using (var doc = JsonDocument.Parse(noMedia))
        {
            Assert.Equal(1, doc.RootElement.GetProperty("schema_version").GetInt32( ));
            Assert.Equal("download", doc.RootElement.GetProperty("command").GetString( ));
            Assert.Equal(0, doc.RootElement.GetProperty("media_files").GetArrayLength( ));
            Assert.Equal(1, doc.RootElement.GetProperty("subtitle_files").GetArrayLength( ));
            Assert.Equal(2, doc.RootElement.GetProperty("danmaku_files").GetArrayLength( ));
        }

        var login = CliJson.Serialize(new LoginResultDto { CookieFile = "D:\\cookie.txt" });
        using (var doc = JsonDocument.Parse(login))
        {
            Assert.Equal(
                ["channel", "command", "cookie_file", "schema_version"],
                CliTestHelpers.KeysOf(doc.RootElement));
        }

        var error = CliJson.Serialize(new ErrorEventDto
        {
            Error = new ErrorInfoDto
            {
                ExitCode = 5,
                Category = "stream_not_found",
                Message = "未知音频流格式 ID：x",
                Retryable = false,
            },
        });
        using (var doc = JsonDocument.Parse(error))
        {
            Assert.Equal(["error", "schema_version", "type"], CliTestHelpers.KeysOf(doc.RootElement));
            Assert.Equal(
                ["category", "exit_code", "message", "retryable"],
                CliTestHelpers.KeysOf(doc.RootElement.GetProperty("error")));
        }

        var log = CliJson.Serialize(new LogEventDto { Level = "info", Message = "你好" });
        using (var doc = JsonDocument.Parse(log))
        {
            Assert.Equal(["level", "message", "type"], CliTestHelpers.KeysOf(doc.RootElement));
            Assert.Contains("\"你好\"", log, StringComparison.Ordinal);
        }

        var progress = CliJson.Serialize(new ProgressEventDto
        {
            Event = "sample",
            Scope = "task",
            Ratio = 0.5,
            TotalBytes = 1024,
            Speed = 2048,
        });
        using (var doc = JsonDocument.Parse(progress))
        {
            Assert.Equal(
                ["event", "ratio", "scope", "speed", "stage", "total_bytes", "type"],
                CliTestHelpers.KeysOf(doc.RootElement));
            Assert.False(doc.RootElement.TryGetProperty("detail", out _));
        }
    }
}

public sealed class NoMediaExportTests
{
    [Fact]
    public void BuildPrefetchRequest_DisablesExternalToolsAndMediaPipelineRequirements()
    {
        var baseReq = new DownloadRequest
        {
            Url = "BV1xx411c7Xg",
            Mux = MuxMode.Mpeg4,
            FFmpegPath = Path.Combine(Path.GetTempPath( ), "missing-ffmpeg.exe"),
            Mp4boxPath = Path.Combine(Path.GetTempPath( ), "missing-mp4box.exe"),
            Aria2cPath = Path.Combine(Path.GetTempPath( ), "missing-aria2c.exe"),
            Aria2cArgs = "--foo",
            UseAria2c = true,
            Content = DownloadContent.Video | DownloadContent.Audio | DownloadContent.MuxMetadata,
            Pages = "all",
        };

        var prefetch = DownloadCommand.BuildPrefetchRequest(baseReq, noMedia: true);

        Assert.Equal(MuxMode.None, prefetch.Mux);
        Assert.Equal("", prefetch.FFmpegPath);
        Assert.Equal("", prefetch.Mp4boxPath);
        Assert.Equal("", prefetch.Aria2cPath);
        Assert.Equal("", prefetch.Aria2cArgs);
        Assert.False(prefetch.UseAria2c);
        Assert.Equal(DownloadContent.None, prefetch.Content);
        Assert.Equal("", prefetch.Pages);
        var runConfig = WorkSetup.Build(prefetch);
        Assert.NotNull(runConfig);
    }

    [Fact]
    public void NoMediaOutputNaming_MatchesTitleAndSubtitleDanmakuRules()
    {
        var outputDir = Path.Combine(Path.GetTempPath( ), "bbdown-out");
        var singlePage = new Page { Index = 1, Aid = "271", Cid = "1", EpId = "", Title = "", Dur = 0, Res = "", PubTime = 0 };
        var thirdPage = new Page { Index = 3, Aid = "271", Cid = "2", EpId = "", Title = "", Dur = 0, Res = "", PubTime = 0 };

        Assert.Equal(
            Path.Combine(outputDir, "标题"),
            CliCommon.BaseMediaPath([], [singlePage], 0, outputDir, "标题"));
        Assert.Equal(
            Path.Combine(outputDir, "标题 - P3"),
            CliCommon.BaseMediaPath([], [singlePage, thirdPage], 1, outputDir, "标题"));

        var basePath = Path.Combine(outputDir, "标题");
        Assert.Equal(basePath + ".zh-cn.srt", CliCommon.SubtitleOutputPath(basePath, "zh-CN", "srt"));
        Assert.Equal(basePath + ".ai-zh.vtt", CliCommon.SubtitleOutputPath(basePath, "ai-zh", "vtt"));
    }

    [Fact]
    public void ToSubtitleDto_PreservesAiStatusAndAiType()
    {
        var dto = ResolveCommand.ToSubtitleDto(new BBDown.Core.Cli.SubtitleTrackInfo(
            123,
            "123",
            "ai-zh",
            "AI 中文",
            IsAi: true,
            IsLocked: false,
            Type: 1,
            AuthorMid: 42,
            Url: "https://example.invalid/sub",
            AiStatus: 2,
            AiType: 3));

        Assert.Equal(123, dto.Id);
        Assert.Equal("ai-zh", dto.Lan);
        Assert.True(dto.IsAi);
        Assert.Equal(2, dto.AiStatus);
        Assert.Equal(3, dto.AiType);
        Assert.Equal(42, dto.AuthorMid);
    }

    [Fact]
    public async Task NoMediaWithValidSubtitleAndMissingCookie_ReturnsUsageBeforeOutputDirOrNetwork()
    {
        var tempRoot = CliTestHelpers.CreateTempDir( );
        var outputDir = Path.Combine(tempRoot, "out");
        try
        {
            var missing = Path.Combine(tempRoot, "missing-cookie.txt");
            var (code, stdout, stderr) = await CliTestHelpers.RunCliAsync(
                "download", "BV1xx411c7Xg", "--no-media", "--subtitle", "zh-CN", "--subtitle-format", "srt,vtt",
                "--cookie-file", missing, "--output-dir", outputDir, "--json");

            Assert.Equal(ErrorMapping.Usage, code);
            Assert.Equal("", stdout);
            using var doc = CliTestHelpers.ParseLastJsonLine(stderr);
            Assert.Equal("usage", doc.RootElement.GetProperty("error").GetProperty("category").GetString( ));
            Assert.False(Directory.Exists(outputDir));
        }
        finally
        {
            CliTestHelpers.DeleteTempDir(tempRoot);
        }
    }

    [Fact]
    public void SubtitleTrackInfo_DefaultAiFieldsAreZeroForFallback()
    {
        var track = new BBDown.Core.Cli.SubtitleTrackInfo(0, "", "zh-CN", "中文", true, false, 0, 0, "https://example.invalid/sub");
        Assert.Equal(0, track.AiStatus);
        Assert.Equal(0, track.AiType);
    }

    [Theory]
    [InlineData(null, "None")]
    [InlineData("", "None")]
    [InlineData("none", "None")]
    [InlineData("d", "Sample")]
    [InlineData(" sample ", "Sample")]
    [InlineData("web", "Sample")]
    [InlineData("D", "Full")]
    [InlineData(" D ", "Full")]
    [InlineData("full", "Full")]
    [InlineData("all", "Full")]
    public void ParseDanmakuMode_DistinguishesSampleAndFullModes(string? raw, string expected)
    {
        Assert.Equal(expected, DownloadCommand.ParseDanmakuMode(raw).ToString( ));
    }

    [Theory]
    [InlineData("x")]
    [InlineData("dd")]
    [InlineData("0")]
    public void ParseDanmakuMode_RejectsInvalidValues(string raw)
    {
        var ex = Assert.Throws<CliUsageException>(() => DownloadCommand.ParseDanmakuMode(raw));
        Assert.Contains("--danmaku", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("")]
    public async Task ResolveInvalidDurlQn_ReturnsUsageWithoutNetwork(string qn)
    {
        var (code, stdout, stderr) = await CliTestHelpers.RunCliAsync("resolve", "BV1xx411c7Xg", "--durl-qn", qn, "--json");

        Assert.Equal(ErrorMapping.Usage, code);
        Assert.Equal("", stdout);
        using var doc = CliTestHelpers.ParseLastJsonLine(stderr);
        Assert.Equal("usage", doc.RootElement.GetProperty("error").GetProperty("category").GetString( ));
        Assert.Contains("--durl-qn", doc.RootElement.GetProperty("error").GetProperty("message").GetString( )!, StringComparison.Ordinal);
    }
}

public sealed class TempAndFileTests
{
    [Fact]
    public async Task AtomicWrite_WritesUtf8NoBomAndLeavesNoTempFiles()
    {
        var tempRoot = CliTestHelpers.CreateTempDir( );
        try
        {
            var path = Path.Combine(tempRoot, "out", "字幕.srt");
            await CliCommon.WriteTextFileAtomicAsync(path, "中文内容", CancellationToken.None);

            var bytes = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
            Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
            Assert.Equal("中文内容", Encoding.UTF8.GetString(bytes));
            Assert.Equal(path, Assert.Single(Directory.GetFiles(tempRoot, "*", SearchOption.AllDirectories)));

            await CliCommon.WriteTextFileAtomicAsync(path, "覆盖", CancellationToken.None);
            Assert.Equal("覆盖", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));

            using var cts = new CancellationTokenSource( );
            cts.Cancel( );
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                CliCommon.WriteTextFileAtomicAsync(Path.Combine(tempRoot, "out", "cancelled.txt"), "x", cts.Token));
            Assert.DoesNotContain(Directory.GetFiles(tempRoot, "*", SearchOption.AllDirectories), file => file.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase));
            Assert.False(File.Exists(Path.Combine(tempRoot, "out", "cancelled.txt")));
        }
        finally
        {
            CliTestHelpers.DeleteTempDir(tempRoot);
        }
    }

    [Fact]
    public async Task AtomicWrite_SecurePermissions_RestrictsAccessToCurrentUser()
    {
        var tempRoot = CliTestHelpers.CreateTempDir( );
        try
        {
            var path = Path.Combine(tempRoot, "cookie.txt");
            await CliCommon.WriteTextFileAtomicAsync(path, "secret-cookie", TestContext.Current.CancellationToken, securePermissions: true);

            Assert.Equal("secret-cookie", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
            if (OperatingSystem.IsWindows( ))
            {
                var security = System.IO.FileSystemAclExtensions.GetAccessControl(new FileInfo(path));
                Assert.True(security.AreAccessRulesProtected);
                var currentUser = System.Security.Principal.WindowsIdentity.GetCurrent( ).User;
                Assert.NotNull(currentUser);
                var rules = security.GetAccessRules(includeExplicit: true, includeInherited: false, typeof(System.Security.Principal.SecurityIdentifier))
                    .Cast<System.Security.AccessControl.FileSystemAccessRule>( )
                    .ToList( );
                Assert.Single(rules);
                Assert.Equal(currentUser, rules[0].IdentityReference);
                Assert.Equal(System.Security.AccessControl.AccessControlType.Allow, rules[0].AccessControlType);
            }
            else
            {
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
            }
        }
        finally
        {
            CliTestHelpers.DeleteTempDir(tempRoot);
        }
    }

    [Fact]
    public void CleanupEmptyTempDirs_OnlyRemovesKnownEmptyDirectories()
    {
        var tempRoot = CliTestHelpers.CreateTempDir( );
        try
        {
            var outputDir = Path.Combine(tempRoot, "out");
            Directory.CreateDirectory(Path.Combine(outputDir, ".covers"));
            var emptyAid = Path.Combine(outputDir, "1001");
            Directory.CreateDirectory(emptyAid);
            var busyAid = Path.Combine(outputDir, "1002");
            Directory.CreateDirectory(busyAid);
            File.WriteAllText(Path.Combine(busyAid, "part.download"), "keep");
            var unrelated = Path.Combine(outputDir, "unrelated-empty");
            Directory.CreateDirectory(unrelated);

            var pages = new[]
            {
                new Page { Index = 1, Aid = "1001", Cid = "1", EpId = "", Title = "", Dur = 0, Res = "", PubTime = 0 },
                new Page { Index = 2, Aid = "1002", Cid = "2", EpId = "", Title = "", Dur = 0, Res = "", PubTime = 0 },
            };
            CliCommon.CleanupEmptyTempDirs(outputDir, pages);

            Assert.False(Directory.Exists(Path.Combine(outputDir, ".covers")));
            Assert.False(Directory.Exists(emptyAid));
            Assert.True(Directory.Exists(busyAid));
            Assert.Equal("keep", File.ReadAllText(Path.Combine(busyAid, "part.download")));
            Assert.True(Directory.Exists(unrelated));
        }
        finally
        {
            CliTestHelpers.DeleteTempDir(tempRoot);
        }
    }

    [Fact]
    public void ErrorMapping_MissingDependencyMentionsPathOptions()
    {
        var mapped = ErrorMapping.Map(new InvalidOperationException("找不到可执行的 ffmpeg 文件"), CancellationToken.None);
        Assert.Equal(ErrorMapping.DependencyMissing, mapped.ExitCode);
        Assert.Equal("dependency_missing", mapped.Category);
        Assert.Contains("--ffmpeg-path", mapped.Message, StringComparison.Ordinal);
        Assert.Contains("--mux none", mapped.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ErrorMapping_RateLimitIsRetryableNetworkError()
    {
        var mapped = ErrorMapping.Map(new HttpRequestException("too many", null, HttpStatusCode.TooManyRequests), CancellationToken.None);
        Assert.Equal(ErrorMapping.Network, mapped.ExitCode);
        Assert.Equal("network_error", mapped.Category);
        Assert.True(mapped.Retryable);
    }

    [Fact]
    public void ArgParser_AcceptsStandaloneAndLoginOptions()
    {
        var download = ArgParser.Parse(
            [
                "BV1xx411c7Xg", "-j", "-q", "--no-progress", "--no-media", "--user-agent", "UA", "--retry", "5",
                "--use-aria2c", "--aria2c-path", "aria2c.exe", "--single-thread", "--no-force-http",
                "--stop-on-error", "--encoding-priority", "avc", "--dfn-priority", "80", "--audio-quality", "30280",
                "--delay-per-page", "2", "--file-pattern", "<videoTitle>", "--multi-file-pattern", "<videoTitle>-P<pageNumber>",
            ],
            ArgParser.DownloadFlags,
            ArgParser.DownloadValues);
        Assert.True(download.HasFlag("json"));
        Assert.True(download.HasFlag("quiet"));
        Assert.True(download.HasFlag("no-progress"));
        Assert.True(download.HasFlag("no-media"));
        Assert.True(download.HasFlag("use-aria2c"));
        Assert.True(download.HasFlag("single-thread"));
        Assert.True(download.HasFlag("no-force-http"));
        Assert.True(download.HasFlag("stop-on-error"));
        Assert.Equal("UA", download.Get("user-agent"));
        Assert.Equal("5", download.Get("retry"));
        Assert.Equal("avc", download.Get("encoding-priority"));
        Assert.Equal("2", download.Get("delay-per-page"));

        var login = ArgParser.Parse(["--out", "cookie.txt", "--qr-out", "qr.png"], ArgParser.LoginFlags, ArgParser.LoginValues);
        Assert.Equal("cookie.txt", login.Get("out"));
        Assert.Equal("qr.png", login.Get("qr-out"));
        Assert.Throws<CliUsageException>(() => ArgParser.Parse(["--cookie-file", "x"], ArgParser.LoginFlags, ArgParser.LoginValues));
        Assert.Throws<CliUsageException>(() => ArgParser.Parse(["--bogus=1"], ArgParser.LoginFlags, ArgParser.LoginValues));
        Assert.Throws<CliUsageException>(() => ArgParser.Parse(["--json=1"], ArgParser.LoginFlags, ArgParser.LoginValues));
        Assert.Throws<CliUsageException>(() => ArgParser.Parse(["--out", "a", "--out", "b"], ArgParser.LoginFlags, ArgParser.LoginValues));
    }
}
