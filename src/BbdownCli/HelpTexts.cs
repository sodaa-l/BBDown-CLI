namespace BbdownCli;

internal static class HelpTexts
{
    public static string Version
    {
        get
        {
            var version = typeof(HelpTexts).Assembly.GetName( ).Version;
            return version is null
                ? "0.0.0"
                : $"{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}";
        }
    }

    public static string VersionLine => $"bbdown-cli {Version}";

    public static string For(string? topic)
    {
        return (topic ?? "").Trim( ).ToLowerInvariant( ) switch
        {
            "resolve" => Resolve,
            "download" => Download,
            "login" => Login,
            "skills" => Skills,
            _ => General,
        };
    }

    public static string ForCommand(string command)
    {
        return command switch
        {
            "resolve" => Resolve,
            "download" => Download,
            "login" => Login,
            "skills" => Skills,
            _ => General,
        };
    }

    public const string General = """
bbdown-cli — 独立的哔哩哔哩下载 CLI（BBDownNext Core 驱动的无头宿主）

用法：
  bbdown-cli resolve  <url|BV|av|ep|ss> [选项]
  bbdown-cli download <url|BV|av|ep|ss> [选项]
  bbdown-cli login    --out <cookie-file> [--qr-out <png>] [选项]
  bbdown-cli skills   list | get <skill> [--ref <name>] [--full]
  bbdown-cli --version | --help | help [resolve|download|login|skills]

Agent 用法：
  先运行 bbdown-cli skills get core，获取与当前版本匹配的使用指南（细节可按 --ref 加载）。

通用选项：
  -h, --help               显示帮助（子命令后也可用）
  -V, --version            显示版本
  -j, --json               stdout 仅输出最终 JSON；日志/进度/错误以 JSONL 写 stderr
  -q, --quiet              不输出非错误日志与进度
  --no-progress            不输出进度（--json 下同时抑制 progress JSONL）
  --api <web|tv|app|intl>  解析通道（默认 web）
  --user-agent <ua>        覆盖请求 User-Agent
  --retry <n>              单项失败重试次数（默认 3，范围 0–20）
  --cookie-file <path>     从文件读取 Cookie（UTF-8，不写入程序目录）
  --cookie-env <name>      从环境变量读取 Cookie
  --cookie-stdin           从 stdin 读取 Cookie（仅显式指定时才读取 stdin）
  （未指定以上 Cookie 选项时读取环境变量 BBDOWN_COOKIE；绝不读取程序目录的 BBDown.data）

输出约定：
  默认人类模式：结果写 stdout（resolve 列出流/字幕；download 每行一个产物路径；login 输出 Cookie 文件路径），
  日志与进度写 stderr。--json 时 stdout 只有单个结果 JSON，stderr 为 JSONL。
  凭据值不会写入 stdout、stderr、日志或错误信息。

独立使用：
  发布产物为自带运行时的单文件可执行程序（如 bbdown-cli.exe），复制即可运行，安装目录可只读。
  构建：pwsh scripts/build-release.ps1 -Runtime win-x64 -Zip（详见 README）

退出码：
  0 成功；2 参数/用法；3 需要登录或凭据无效；4 风控/HTTP 412；5 资源/流/字幕不可用；
  6 缺少依赖（ffmpeg 等）；8 网络/超时；9 IO；10 内部错误；130 取消

环境变量：
  BBDOWN_COOKIE  默认 Cookie（--cookie-file/--cookie-env/--cookie-stdin 优先）
""";

    public const string Resolve = """
用法：bbdown-cli resolve <url|BV|av|ep|ss> [选项]

  -j, --json              stdout 输出单个 JSON 文档；日志与错误走 stderr（JSONL）
  --api <web|tv|app|intl> 解析通道（默认 web）
  --pages <expr>          分 P 选择（all | 1 | 1,2 | 3-5 | latest/last 等）；默认当前/首个分 P
  --include-durl          额外请求 DURL/FLV 流（仅 --api web；配合 --durl-qn）
  --durl-qn <qn>          DURL 请求清晰度 id（默认 127）
  --no-subtitles          不列出字幕轨道
  --user-agent <ua>       覆盖请求 User-Agent
  --retry <n>             单项失败重试次数（默认 3，范围 0–20）
  --cookie-file <path> / --cookie-env <name> / --cookie-stdin  凭据来源（见总帮助）
  -q, --quiet / --no-progress  静默日志 / 不输出进度

示例：
  bbdown-cli resolve BV1xx411c7Xg
  bbdown-cli resolve BV1xx411c7Xg --pages all --include-durl --durl-qn 127 --json

输出 JSON（schema_version=1）含：resource（标题/封面/分 P 列表）、pages[].streams.{video,audio,durl}
（每条流含稳定 format_id、quality、codec、bandwidth_kbps、分辨率/帧率/HDR/杜比等）、
pages[].subtitles（id、lan、lan_doc、is_ai、is_locked、type、url）。
""";

    public const string Download = """
用法：bbdown-cli download <url|BV|av|ep|ss> [选项]

精确选流：
  --video-format <id>     视频流 FormatId（来自 resolve 输出，如 v80_avc_2915）
  --audio-format <id>     音频流 FormatId（如 a30280_m4a_192）
  --durl-format <durl_qn> DURL 整段流 FormatId（如 durl_80；仅 --api web）
  --video-only / --audio-only  只下载单轨（默认视频+音频）
  --encoding-priority <list>   未指定精确 ID 时的编码优先级（如 avc,hevc）
  --dfn-priority <list>        未指定精确 ID 时的画质优先级
  --audio-quality <list>       未指定精确 ID 时的音质优先级

仅字幕/仅弹幕（不下载媒体、不要求/不调用 FFmpeg）：
  --no-media              只导出字幕/弹幕；必须至少指定 --subtitle 或 --danmaku d|D
                          不能与 --video-format/--audio-format/--durl-format/--video-only/--audio-only 混用
                          仍解析元数据与分 P，输出 media_files=[]，并在 --output-dir 写
                          <标题>.<lan>.<srt|vtt|txt> 与 <标题>.danmaku.xml|ass（多分 P 为 <标题> - P<n>）

分 P 与输出：
  --pages <expr>          分 P 选择（默认当前/首个分 P；all 表示全部）
  -o, --output-dir <dir>  输出目录（默认当前目录）
  --file-pattern <tpl>    单 P 文件名模板（透传 Core 模板）
  --multi-file-pattern <tpl> 多 P 文件名模板
  --delay-per-page <sec>  多 P 间隔秒数（默认 0）
  --mux <mpeg4|mkv|mp4box|none>  混流方式（默认 mpeg4，需要 ffmpeg）
  --ffmpeg-path <path>    指定 FFmpeg；--mp4box-path <path> 指定 MP4Box
  --embed-metadata        混流写入元数据
  --stop-on-error         某分 P 失败即停止
  --use-aria2c            使用 aria2c；--aria2c-path <path> / --aria2c-args <args>
  --single-thread         单线程下载
  --no-force-http         不把 HTTPS 下载地址降为 HTTP

字幕与弹幕（精确按轨道/语言，独立于媒体下载写出）：
  --subtitle <id|lan|all> 可重复/逗号分隔；如 --subtitle zh-CN --subtitle ai-zh
  --subtitle-format <srt,vtt,txt>  默认 srt
  --danmaku <none|d|D>    d=网页 XML 采样；D=APP 分段全量
  --danmaku-format <xml,ass> 默认 xml,ass
  --danmaku-width/--danmaku-height/--danmaku-font/--danmaku-font-size

网络与凭据：
  --api <web|tv|app|intl> 解析通道（默认 web）
  --user-agent <ua>       覆盖请求 User-Agent
  --retry <n>             单项失败重试次数（默认 3，范围 0–20）
  --cookie-file <path> / --cookie-env <name> / --cookie-stdin  凭据来源（见总帮助）
  -j, --json / -q, --quiet / --no-progress  输出模式

示例：
  bbdown-cli download BV1xx411c7Xg --video-format v32_avc_48 --audio-format a30216_m4a_67 \
    --output-dir D:/out --ffmpeg-path D:/tools/ffmpeg.exe --json
  bbdown-cli download BV1xx411c7Xg --audio-only --audio-format a30216_m4a_67 --output-dir D:/out
  bbdown-cli download BV1xx411c7Xg --danmaku D --danmaku-format xml,ass --subtitle zh-CN --output-dir D:/out
  bbdown-cli download BV1xx411c7Xg --no-media --subtitle zh-CN --subtitle-format srt,vtt --output-dir D:/out --json
  bbdown-cli download BV1xx411c7Xg --no-media --danmaku d --danmaku-format xml,ass --output-dir D:/out --json

JSON 模式下 stdout 仅输出最终 JSON（含 media_files/subtitle_files/danmaku_files；
另有 bvid/aid/ep_id/owner_name/owner_mid 元数据），日志、JSONL 进度事件与结构化错误全部写 stderr。
--no-media 时 media_files 为空数组。成功后会清理空的临时目录；
下载中断/失败时保留 .download 分片以便重跑续传。
""";

    public const string Login = """
用法：bbdown-cli login --out <cookie-file> [--qr-out <png>] [选项]

扫码登录 B 站网页端并把 Cookie 写入显式指定的文件（绝不写程序目录或当前目录的默认文件）：
  --out <path>      必需：Cookie 输出文件（UTF-8，可直接用于 --cookie-file）
  --qr-out <png>    可选：把登录二维码 PNG 写到指定路径（默认仅在终端打印 ASCII 二维码）
  -j, --json        stdout 输出 {"schema_version":1,"command":"login","channel":"web","cookie_file":"..."}
  -q, --quiet       不输出非错误日志
  --no-progress     不输出进度
  -h, --help / -V, --version  帮助 / 版本

示例：
  bbdown-cli login --out D:/secrets/bili-cookie.txt
  bbdown-cli login --out D:/secrets/bili-cookie.txt --json
  bbdown-cli resolve BV1xx411c7Xg --cookie-file D:/secrets/bili-cookie.txt --json

注意：登录二维码与 Cookie 均不会写入程序目录；二维码过期返回退出码 3（auth_required）。
""";

    public const string Skills = """
用法：
  bbdown-cli skills list
  bbdown-cli skills get <skill> [--ref <name>] [--full]

输出与当前安装版本一起发布的内置 Agent 使用指南（纯文本到 stdout，不访问网络、不需要 Cookie、不写文件）：
  list                 列出内置 skill
  get <skill>          输出 skill 主指南（当前内置：core）
  --ref <name>         只输出指定的参考文档，可重复（如 commands / json-contract / workflows）
  --full               输出主指南与全部参考文档
  -h, --help / -V, --version  帮助 / 版本

示例：
  bbdown-cli skills list
  bbdown-cli skills get core
  bbdown-cli skills get core --ref json-contract
  bbdown-cli skills get core --ref commands --ref workflows
  bbdown-cli skills get core --full

说明：skills 输出纯文本，不接受 --json；参数错误按退出码 2（usage）处理。
""";
}
