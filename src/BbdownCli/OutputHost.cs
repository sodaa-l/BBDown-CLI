using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;

using BBDown.Core.Logging;
using BBDown.Core.Workflow;

namespace BbdownCli;

internal static class CliJson
{
    public static readonly JsonSerializerOptions Options = new(CliJsonContext.Default.Options)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string Serialize<T>(T value)
    {
#pragma warning disable IL2026, IL3050 // TypeInfoResolver 已在 options 中绑定到源生成上下文；AOT 下不会走反射生成
        return JsonSerializer.Serialize(value, Options);
#pragma warning restore IL2026, IL3050
    }
}

/// <summary>
/// 宿主输出：stdout 只写最终结果（JSON 模式下为单个 JSON 文档）；
/// 业务日志、进度事件与结构化错误全部写 stderr，JSON 模式下为 JSONL。
/// </summary>
internal sealed partial class OutputHost : IDisposable
{
    private readonly object gate = new( );
    private readonly object progressGate = new( );
    private readonly Dictionary<string, long> lastProgressTicks = new(StringComparer.Ordinal);
    private readonly TextWriter outWriter;
    private readonly TextWriter errWriter;
    private string cookieSecret = "";
    private bool started;

    public bool JsonMode { get; }

    public bool Quiet { get; }

    public bool NoProgress { get; }

    public OutputHost(bool jsonMode, TextWriter? stdout = null, TextWriter? stderr = null, bool quiet = false, bool noProgress = false)
    {
        JsonMode = jsonMode;
        outWriter = stdout ?? Console.Out;
        errWriter = stderr ?? Console.Error;
        Quiet = quiet;
        NoProgress = noProgress;
    }

    public void SetCookieSecret(string cookie)
    {
        cookieSecret = cookie ?? "";
    }

    public void Start()
    {
        if (started)
        {
            return;
        }

        started = true;
        MessageBus.Subscribe(OnLog);
        ProgressBus.Subscribe(OnProgress);
    }

    public void Dispose()
    {
        if (!started)
        {
            return;
        }

        MessageBus.Unsubscribe(OnLog);
        ProgressBus.Unsubscribe(OnProgress);
        started = false;
    }

    public void LogInfo(string message)
    {
        OnLog(new LogMessage(LogLevel.Info, message, DateTimeOffset.Now));
    }

    private void OnLog(LogMessage message)
    {
        if (Quiet && message.Level != LogLevel.Error)
        {
            return;
        }

        var text = Redact(message.Text);
        if (JsonMode)
        {
            var dto = new LogEventDto
            {
                Level = message.Level.ToString( ).ToLowerInvariant( ),
                Message = text,
            };
            WriteStderrLine(CliJson.Serialize(dto));
            return;
        }

        var level = message.Level.ToString( ).ToLowerInvariant( );
        WriteStderrLine($"[{level}] {text}");
    }

    private void OnProgress(WorkflowEvent evt)
    {
        if (NoProgress || Quiet)
        {
            return;
        }

        switch (evt)
        {
            case ProgressRangeStartEvent start:
                if (JsonMode)
                {
                    EmitProgress(new ProgressEventDto { Event = "start", Stage = start.StageName, Scope = start.Scope });
                }
                else
                {
                    WriteStderrLine($"[progress] start {start.StageName}");
                }

                break;
            case ProgressSampleEvent sample:
                if (JsonMode)
                {
                    EmitProgress(new ProgressEventDto
                    {
                        Event = "sample",
                        Stage = "",
                        Scope = sample.Scope,
                        Ratio = double.IsFinite(sample.Ratio) ? Math.Clamp(sample.Ratio, 0, 1) : 0,
                        TotalBytes = sample.TotalBytes,
                        Speed = double.IsFinite(sample.Speed) ? sample.Speed : 0,
                        Detail = sample.Detail,
                    });
                }
                else
                {
                    EmitHumanProgress(sample);
                }

                break;
            case ProgressRangeEndEvent end:
                if (JsonMode)
                {
                    EmitProgress(new ProgressEventDto { Event = "end", Stage = "", Scope = end.Scope });
                }
                else
                {
                    WriteStderrLine("[progress] end");
                }

                break;
        }
    }

    private void EmitHumanProgress(ProgressSampleEvent sample)
    {
        var now = Environment.TickCount64;
        var ratio = double.IsFinite(sample.Ratio) ? Math.Clamp(sample.Ratio, 0, 1) : 0;
        lock (progressGate)
        {
            if (lastProgressTicks.TryGetValue(sample.Scope, out var last) && now - last < 1000 && ratio < 1)
            {
                return;
            }

            lastProgressTicks[sample.Scope] = now;
        }

        var parts = new List<string>(3)
        {
            $"{ratio * 100:0.0}%",
        };
        if (sample.TotalBytes > 0)
        {
            parts.Add(FormatBytes(sample.TotalBytes));
        }

        if (double.IsFinite(sample.Speed) && sample.Speed > 0)
        {
            parts.Add($"{FormatBytes(sample.Speed)}/s");
        }

        if (!string.IsNullOrWhiteSpace(sample.Detail))
        {
            parts.Add(sample.Detail!);
        }

        WriteStderrLine($"[progress] {string.Join(" ", parts)}");
    }

    private static string FormatBytes(double bytes)
    {
        if (bytes < 1024)
        {
            return $"{bytes:0} B";
        }

        if (bytes < 1024 * 1024)
        {
            return $"{bytes / 1024:0.0} KB";
        }

        if (bytes < 1024 * 1024 * 1024)
        {
            return $"{bytes / (1024 * 1024):0.0} MB";
        }

        return string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024 * 1024 * 1024):0.00} GB");
    }

    private void EmitProgress(ProgressEventDto dto)
    {
        WriteStderrLine(CliJson.Serialize(dto));
    }

    public void WriteStdoutJson<T>(T value)
    {
        var json = CliJson.Serialize(value);
        lock (gate)
        {
            outWriter.WriteLine(json);
            outWriter.Flush( );
        }
    }

    public void WriteStdoutLine(string line)
    {
        lock (gate)
        {
            outWriter.WriteLine(Redact(line));
            outWriter.Flush( );
        }
    }

    public void WriteStderrLine(string line)
    {
        lock (gate)
        {
            errWriter.WriteLine(Redact(line));
            errWriter.Flush( );
        }
    }

    /// <summary>原样写多行文本到 stderr（用于 ASCII 二维码等交互展示，不受 --quiet 抑制）。</summary>
    public void WriteStderrBlock(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        lock (gate)
        {
            errWriter.WriteLine(Redact(text.TrimEnd('\r', '\n')));
            errWriter.Flush( );
        }
    }

    public void WriteError(CliException error)
    {
        var message = Redact(error.Message);
        if (JsonMode)
        {
            var dto = new ErrorEventDto
            {
                Error = new ErrorInfoDto
                {
                    ExitCode = error.ExitCode,
                    Category = error.Category,
                    Message = message,
                    Retryable = error.Retryable,
                },
            };
            WriteStderrLine(CliJson.Serialize(dto));
            return;
        }

        WriteStderrLine($"[error] {error.Category}: {message}");
    }

    public string Redact(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        if (cookieSecret.Length > 0)
        {
            text = text.Replace(cookieSecret, "[redacted]", StringComparison.Ordinal);
        }

        return SecretPairRegex( ).Replace(text, match => $"{match.Groups[1].Value}=[redacted]");
    }

    [GeneratedRegex(@"(?i)(SESSDATA|bili_jct|access_key|access_token|refresh_token|csrf|DedeUserID__ckMd5|DedeUserID)=([^;\s&""'<>]+)")]
    private static partial Regex SecretPairRegex();
}
