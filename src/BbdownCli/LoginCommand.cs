using BBDown.Core.Auth;
using QRCoder;

namespace BbdownCli;

internal delegate Task<(string? Cookie, string? RefreshToken)> WebLoginDelegate(
    Func<string, Task>? showQr,
    Action<Login.QrState>? onState,
    CancellationToken token);

internal static class LoginCommand
{
    public static Task<LoginResultDto> RunAsync(ParsedArgs args, OutputHost host, CancellationToken ct)
    {
        return RunAsync(args, host, Login.WebCredentialAsync, ct);
    }

    internal static async Task<LoginResultDto> RunAsync(
        ParsedArgs args,
        OutputHost host,
        WebLoginDelegate login,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(login);

        var outPath = RequireExplicitPath(args, "out", "login 必须显式指定 --out <cookie-file> 输出路径，且不会写入程序目录");
        var qrPath = OptionalPath(args, "qr-out");
        if (qrPath is not null && PathsEqual(outPath, qrPath))
        {
            throw new CliUsageException("--out 与 --qr-out 不能指向同一路径");
        }

        var qrWritten = false;
        var completed = false;
        async Task ShowQrAsync(string url)
        {
            if (qrPath is not null)
            {
                var png = Login.GenerateQrPng(url);
                try
                {
                    await CliCommon.WriteBytesFileAtomicAsync(qrPath, png, ct, securePermissions: true).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    throw new CliException(ErrorMapping.Io, "io_error", $"写入二维码图片失败：{qrPath}：{ex.Message}");
                }

                qrWritten = true;
                host.LogInfo($"二维码图片已写入：{qrPath}");
            }

            var asciiQr = RenderAsciiQr(url);
            if (host.JsonMode)
            {
                // --json 契约要求 stderr 每行一个 JSON；把多行 ASCII 二维码编码为单个 log 事件
                host.LogInfo("登录二维码（ASCII）:\n" + asciiQr);
            }
            else
            {
                host.WriteStderrBlock(asciiQr);
            }
        }

        try
        {
            host.LogInfo("开始哔哩哔哩网页端扫码登录（请使用哔哩哔哩 App 扫描二维码）");
            var (cookie, _) = await login(ShowQrAsync, null, ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(cookie))
            {
                throw new CliException(
                    ErrorMapping.AuthRequired,
                    "auth_required",
                    "登录未完成：二维码已过期或被取消，请重新运行 login",
                    false);
            }

            var normalized = CliCommon.NormalizeCookie(cookie);
            if (normalized.Length == 0)
            {
                throw new CliException(ErrorMapping.AuthRequired, "auth_required", "登录响应中没有可用 Cookie", false);
            }

            host.SetCookieSecret(normalized);
            try
            {
                await CliCommon.WriteTextFileAtomicAsync(outPath, normalized, ct, securePermissions: true).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                throw new CliException(ErrorMapping.Io, "io_error", $"写入 Cookie 文件失败：{outPath}：{ex.Message}");
            }

            host.LogInfo($"登录成功，Cookie 已写入：{outPath}");
            completed = true;
            return new LoginResultDto
            {
                SchemaVersion = 1,
                Command = "login",
                Channel = "web",
                CookieFile = outPath,
            };
        }
        finally
        {
            if (!completed)
            {
                TryDeleteQr(qrPath, qrWritten);
            }
        }
    }

    private static void TryDeleteQr(string? qrPath, bool qrWritten)
    {
        if (!qrWritten || string.IsNullOrEmpty(qrPath))
        {
            return;
        }

        try
        {
            if (File.Exists(qrPath))
            {
                File.Delete(qrPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // 失败清理不掩盖原始登录错误
        }
    }

    internal static string RenderAsciiQr(string url)
    {
        using var generator = new QRCodeGenerator( );
        using var data = generator.CreateQrCode(url, QRCodeGenerator.ECCLevel.Q);
        using var ascii = new AsciiQRCode(data);
        return ascii.GetGraphic(1, "█", " ", false).TrimEnd('\r', '\n');
    }

    private static string RequireExplicitPath(ParsedArgs args, string option, string errorMessage)
    {
        var raw = args.Get(option);
        if (raw is null)
        {
            throw new CliUsageException(errorMessage);
        }

        return NormalizePath(raw, option);
    }

    private static string? OptionalPath(ParsedArgs args, string option)
    {
        var raw = args.Get(option);
        return raw is null ? null : NormalizePath(raw, option);
    }

    private static string NormalizePath(string raw, string option)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new CliUsageException($"--{option} 不能为空");
        }

        string full;
        try
        {
            full = Path.GetFullPath(raw.Trim( ));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new CliUsageException($"无效的 --{option} 路径：{raw}（{ex.Message}）");
        }

        if (Directory.Exists(full))
        {
            throw new CliUsageException($"--{option} 不能指向目录：{full}");
        }

        return full;
    }

    private static bool PathsEqual(string a, string b)
    {
        return string.Equals(
            a.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            b.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
            OperatingSystem.IsWindows( ) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }
}
