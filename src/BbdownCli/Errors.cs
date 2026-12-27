using System.Net;
using System.Text.RegularExpressions;

using BBDown.Core;
using BBDown.Core.Download;
using BBDown.Core.Fetcher;
using BBDown.Core.Util;

namespace BbdownCli;

/// <summary>稳定退出码与异常分类。</summary>
internal static partial class ErrorMapping
{
    public const int Ok = 0;
    public const int Usage = 2;
    public const int AuthRequired = 3;
    public const int RiskControl = 4;
    public const int ResourceUnavailable = 5;
    public const int DependencyMissing = 6;
    public const int Network = 8;
    public const int Io = 9;
    public const int Internal = 10;
    public const int Cancelled = 130;

    public static CliException Map(Exception exception, CancellationToken ct)
    {
        if (ct.IsCancellationRequested && exception is OperationCanceledException or AggregateException)
        {
            return new CliException(Cancelled, "cancelled", "操作已取消", false);
        }

        if (exception is AggregateException aggregate)
        {
            var flattened = aggregate.Flatten( ).InnerExceptions;
            if (ct.IsCancellationRequested && flattened.Any(e => e is OperationCanceledException))
            {
                return new CliException(Cancelled, "cancelled", "操作已取消", false);
            }

            CliException? best = null;
            foreach (var inner in flattened)
            {
                var mapped = MapSingle(inner, ct);
                if (mapped is null)
                {
                    continue;
                }

                if (mapped.ExitCode is RiskControl or AuthRequired or DependencyMissing or Usage)
                {
                    return mapped;
                }

                best ??= mapped;
            }

            if (best is not null)
            {
                return best;
            }

            return new CliException(Internal, "internal_error", aggregate.Message, false);
        }

        return MapSingle(exception, ct)
               ?? new CliException(Internal, "internal_error", exception.Message, false);
    }

    private static CliException? MapSingle(Exception exception, CancellationToken ct)
    {
        switch (exception)
        {
            case CliException cli:
                return cli;
            case CliUsageException usage:
                return new CliException(Usage, "usage", usage.Message, false);
            case OperationCanceledException:
                if (ct.IsCancellationRequested)
                {
                    return new CliException(Cancelled, "cancelled", "操作已取消", false);
                }

                return new CliException(Network, "timeout", MessageOf(exception), true);
            case ApiException api:
                return FromApiCode(api.Code, MessageOf(api));
            case ChargedPreviewException or PreviewOnlyException or PlayRestrictedException or BangumiNotFoundException:
                return new CliException(ResourceUnavailable, "resource_unavailable", MessageOf(exception), false);
            case DownloadTransportException:
                return new CliException(Network, "network_error", MessageOf(exception), true);
            case WorkDirException workDir:
                return new CliException(Io, "io_error", workDir.Message, false);
            case HttpRequestException http:
                return FromHttp(http);
            case TimeoutException:
                return new CliException(Network, "timeout", MessageOf(exception), true);
            case IOException:
                return new CliException(Io, "io_error", MessageOf(exception), false);
            case UnauthorizedAccessException:
                return new CliException(Io, "io_error", MessageOf(exception), false);
            case ArgumentException argument:
                return new CliException(Usage, "usage", MessageOf(argument), false);
        }

        var message = MessageOf(exception);
        var codeMatch = CodeRegex( ).Match(message);
        if (codeMatch.Success && int.TryParse(codeMatch.Groups[1].Value, out var code))
        {
            var mapped = FromApiCode(code, message);
            if (mapped is not null)
            {
                return mapped;
            }
        }

        if (ContainsAny(message, "找不到可执行的 ffmpeg", "找不到可执行的 ffprobe", "找不到可执行的 mp4box", "找不到可执行的 aria2c"))
        {
            return new CliException(
                DependencyMissing,
                "dependency_missing",
                $"{message}。请安装对应工具并加入 PATH，或用 --ffmpeg-path / --mp4box-path / --aria2c-path 指定可执行文件（--mux none 可跳过混流）",
                false);
        }

        if (ContainsAny(message, "未知视频流格式", "未知音频流格式", "未知DURL格式", "无法选择视频流", "无法选择音频流", "当前为 DURL/FLV 响应"))
        {
            return new CliException(ResourceUnavailable, "stream_not_found", message, false);
        }

        if (ContainsAny(message, "风控", "人机验证", "v_voucher", "code=-352", "code=-412", "HTTP 412"))
        {
            return new CliException(RiskControl, "risk_control", message, true);
        }

        if (ContainsAny(message, "需要登录", "未登录", "尚未登录", "账号未登录", "Cookie 已失效", "凭据无效"))
        {
            return new CliException(AuthRequired, "auth_required", message, false);
        }

        if (ContainsAny(message, "大会员专享", "地区限制", "版权", "仅返回试看", "试看片段", "充电专属", "DRM", "受 DRM 保护", "无法播放", "资源不存在", "内容不存在", "已下架"))
        {
            return new CliException(ResourceUnavailable, "resource_unavailable", message, false);
        }

        if (ContainsAny(message, "输入有误", "无效的", "不支持的", "缺少输入", "无法识别", "未识别"))
        {
            return new CliException(Usage, "usage", message, false);
        }

        if (ContainsAny(message, "超时", "连接失败", "网络"))
        {
            return new CliException(Network, "network_error", message, true);
        }

        return exception is InvalidOperationException
            ? new CliException(ResourceUnavailable, "operation_failed", message, false)
            : new CliException(Internal, "internal_error", message, false);
    }

    private static CliException? FromHttp(HttpRequestException http)
    {
        var status = http.StatusCode;
        var message = MessageOf(http);
        if (status == HttpStatusCode.PreconditionFailed)
        {
            return new CliException(RiskControl, "risk_control", $"B 站风控拦截（HTTP 412）：{message}", true);
        }

        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            return new CliException(AuthRequired, "auth_required", $"访问被拒绝（HTTP {(int?) status}）：{message}", false);
        }

        if (status == HttpStatusCode.NotFound)
        {
            return new CliException(ResourceUnavailable, "resource_unavailable", $"资源不存在（HTTP 404）：{message}", false);
        }

        var retryable = status is null or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests || ((int?) status >= 500);
        return new CliException(Network, "network_error", message, retryable);
    }

    private static CliException FromApiCode(int code, string message)
    {
        return code switch
        {
            -101 or -102 or -403 => new CliException(AuthRequired, "auth_required", message, false),
            -352 or -412 => new CliException(RiskControl, "risk_control", message, true),
            -404 or -10403 or 87007 or 87008 => new CliException(ResourceUnavailable, "resource_unavailable", message, false),
            -400 => new CliException(Usage, "api_bad_request", message, false),
            _ => new CliException(Internal, "api_error", message, false),
        };
    }

    private static string MessageOf(Exception exception)
    {
        return string.IsNullOrWhiteSpace(exception.Message) ? exception.GetType( ).Name : exception.Message.Trim( );
    }

    private static bool ContainsAny(string text, params string[] values)
    {
        return values.Any(value => text.Contains(value, StringComparison.OrdinalIgnoreCase));
    }

    [GeneratedRegex(@"code\s*=\s*(-?\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex CodeRegex();
}
