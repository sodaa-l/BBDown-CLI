# bbdown-cli

独立的哔哩哔哩下载 CLI：基于 [BBDownNext](https://github.com/KaiHuaDou/BBDownNext) 的 `BBDown.Core`（MIT，vendored 固定快照，见 `third_party/bbdownnext/UPSTREAM.md`）补齐**精确选流、按轨道/语言选字幕、可配置弹幕 ASS、扫码登录辅助、纯净 JSON/JSONL 输出、结构化退出码与只读安全调用**，既可像 yt-dlp 一样独立在终端使用，也可供 AI Agent 与其它程序通过子进程无头调用；内置随版本发布的 Agent 使用指南（`bbdown-cli skills get core`）。

- **独立发布**：`win-x64` 单文件自包含可执行程序（约 40 MB），目标机器无需安装 .NET；也可以在有 MSVC 工具链时构建 NativeAOT 单文件。
- 不依赖程序目录写权限：不读取/写入 `BBDown.data`、`BBDown.config`、`BBDown.archives`、`qrcode.png`；Cookie 只从参数指定的文件 / 环境变量 / stdin 或 `login --out` 显式路径注入。
- `--json` 时 **stdout 只有最终结果 JSON**；日志、进度事件（JSONL）、结构化错误全部写 **stderr**。
- 非交互：不读 stdin，除非显式传入 `--cookie-stdin`。
- Windows 重定向输出统一 UTF-8 无 BOM，中文不转义。
- 只依赖外部 FFmpeg（默认混流；`--ffmpeg-path` 可指定；`--mux none` 时不校验 FFmpeg）。

> 状态：`v0.1.0` 已实现视频/番剧/课程视频管道的解析清单、DASH 精确选流、DURL 选流、字幕轨导出（SRT/VTT/TXT）与弹幕导出（d=网页 XML 采样 / D=APP gRPC 分段，XML/ASS）、**`--no-media` 仅字幕/仅弹幕导出**、网页端扫码登录辅助、独立发布脚本与 CI。AOT 本地发布与更细粒度的非视频资源参数见「已知限制」。

## 安装与构建

### 通过 Scoop 安装（自建 bucket）

```powershell
scoop bucket add sodaa-l https://github.com/sodaa-l/scoop-bucket
scoop install bbdown-cli
```

### 通过 WinGet 安装

WinGet 包 `sodaa-l.BBDown-CLI` 已提交至 `microsoft/winget-pkgs`（PR [#518955](https://github.com/microsoft/winget-pkgs/pull/518955)，审核合并后可用）：

```powershell
winget install --id sodaa-l.BBDown-CLI -e --source winget
```

### 直接使用发布产物

v0.1.0 发布页：<https://github.com/sodaa-l/BBDown-CLI/releases/tag/v0.1.0>。发布产物为**自包含单文件**，不需要安装 .NET 运行时；复制到任意目录即可运行，安装目录可只读：

```powershell
# 构建 win-x64 自包含单文件到 artifacts/win-x64/bbdown-cli.exe，并生成 zip 与 SHA256SUMS.txt
pwsh scripts/build-release.ps1 -Runtime win-x64 -Zip

# 复制到 %LOCALAPPDATA%\Programs\bbdown-cli（脚本不修改 PATH）
pwsh scripts/install.ps1

# 或手动复制到 PATH 中的任意目录
Copy-Item artifacts/win-x64/bbdown-cli.exe D:\bin\bbdown-cli.exe
bbdown-cli --version
```

- 默认发布模式：`PublishAot=false` + `PublishSingleFile=true` + 自包含（`--self-contained true`），不依赖 MSVC C++ 生成工具。
- NativeAOT（可选）：`pwsh scripts/build-release.ps1 -Runtime win-x64 -Aot`。**Windows 上 NativeAOT 需要 Visual Studio / Build Tools 的 C++ 生成工具（MSVC）**；本机缺少 MSVC 时链接发布不可用，脚本会给出提示。`BbdownCli.csproj` 保留 `PublishAot=true` 与 JSON 源生成配置，CI 中另有可选 AOT 任务。
- 脚本可用 `-DotNet <path>` 指定 .NET 11 SDK 的 `dotnet`（默认优先 `D:\agent-envs\dotnet-sdk\dotnet.exe`，其次 `PATH`）；`-FrameworkDependent` 仅用于本地调试。
- 产物与安装细节见 [`docs/RELEASE.md`](docs/RELEASE.md)。

### 开发构建与测试

需要 .NET 11 SDK（`global.json` 固定 `11.0.101`，`rollForward: latestFeature`）。

```bash
# 构建
dotnet build src/BbdownCli/BbdownCli.csproj

# 测试（xunit.v3 / Microsoft.Testing.Platform）
dotnet test --project tests/BbdownCli.Tests/BbdownCli.Tests.csproj

# 运行（开发期）
dotnet src/BbdownCli/bin/Debug/net11.0/bbdown-cli.dll --version
```

## 命令

```bash
bbdown-cli resolve  <url|BV|av|ep|ss> [选项]
bbdown-cli download <url|BV|av|ep|ss> [选项]
bbdown-cli login    --out <cookie-file> [--qr-out <png>] [选项]
bbdown-cli skills   list | get <skill> [--ref <name>] [--full]
bbdown-cli --version | --help | help [resolve|download|login|skills]
```

通用选项：

| 选项 | 说明 |
|---|---|
| `-h, --help` | 显示帮助（子命令后也可用） |
| `-V, --version` | 显示版本（`bbdown-cli 0.1.0`） |
| `-j, --json` | stdout 仅输出最终 JSON；日志/进度/错误以 JSONL 写 stderr |
| `-q, --quiet` | 不输出非错误日志与进度（错误仍然输出） |
| `--no-progress` | 不输出进度（`--json` 下同时抑制 progress JSONL） |
| `--api <web\|tv\|app\|intl>` | 解析通道（默认 `web`） |
| `--user-agent <ua>` | 覆盖请求 User-Agent |
| `--retry <n>` | 单项失败重试次数（默认 3，范围 0–20） |
| `--cookie-file <path>` / `--cookie-env <name>` / `--cookie-stdin` | 凭据来源（三者互斥；见「凭据与只读」） |

默认人类模式：结果写 stdout，业务日志与进度写 stderr（进度样本约每秒一行，如 `[progress] 42.3% 1.2 MB 512.0 KB/s`）。`--json` 时 stdout 只有结果 JSON。

### resolve：解析并列出流/字幕元数据

```bash
bbdown-cli resolve BV1xx411c7Xg
bbdown-cli resolve BV1xx411c7Xg --json
bbdown-cli resolve BV1xx411c7Xg --pages all --include-durl --durl-qn 127 --json
```

- `--pages <expr>`：`all`、`1`、`1,2,5`、`3-5`、`latest/last`（同 BBDownNext 语法）；默认当前/首个分 P。
- `--include-durl`：额外以 `fnval=1` 请求 DURL 流（仅 `--api web`；`--durl-qn` 默认 127）。
- `--no-subtitles`：跳过字幕轨道列表。

输出 JSON（`schema_version=1`）要点：

```json
{
  "schema_version": 1,
  "command": "resolve",
  "input": "BV1xx411c7Xg",
  "api": "web",
  "resource": {
    "kind": "av", "bvid": "BV1xx411c7Xg", "aid": "271", "ep_id": "",
    "title": "…", "description": "…", "cover_url": "…",
    "pub_time": 1249886475, "is_bangumi": false, "is_cheese": false,
    "is_interactive": false, "owner_name": "…", "owner_mid": "…",
    "pages": [{"index":1,"bvid":"BV1xx411c7Xg","aid":"271","cid":"3659795","ep_id":"","title":"","duration_seconds":1213,"resolution":"480x360","owner_name":"…","owner_mid":"2"}]
  },
  "pages": [
    {
      "index": 1, "bvid": "BV1xx411c7Xg", "aid": "271", "cid": "3659795", "ep_id": "", "title": "",
      "duration_seconds": 1213, "parsed_duration_seconds": 1213,
      "streams": {
        "video": [{
          "kind": "video", "format_id": "v32_avc_48", "quality_id": "32", "quality_name": "480P 清晰",
          "codec": "AVC", "bandwidth_kbps": 48, "url": "…", "backup_urls": [],
          "width": 640, "height": 480, "resolution": "640x480", "frame_rate": "20",
          "duration_seconds": 1213, "size_bytes": 0, "hdr": false, "dolby_vision": false,
          "dolby": false, "hi_res": false, "segment_count": 0, "segment_urls": []
        }],
        "audio": [{"kind":"audio","format_id":"a30216_m4a_67","quality_id":"30216","quality_name":"64K","codec":"M4A","bandwidth_kbps":67,"url":"…","backup_urls":[],"width":0,"height":0,"resolution":"","frame_rate":"","duration_seconds":1213,"size_bytes":0,"hdr":false,"dolby_vision":false,"dolby":false,"hi_res":false,"segment_count":0,"segment_urls":[]}],
        "durl": [{"kind":"durl","format_id":"durl_64","quality_id":"64","quality_name":"720P 高清","codec":"AVC","segment_count":1,"segment_urls":["…"]}]
      },
      "subtitles": [{"id":123,"id_str":"123","lan":"zh-CN","lan_doc":"中文（简体）","is_ai":false,"is_locked":false,"type":0,"ai_status":0,"ai_type":0,"author_mid":0,"url":"https://…"}]
    }
  ]
}
```

**稳定 `format_id` 规则**（由 `third_party/bbdownnext/BBDown.Core/Util/TrackFormatId.cs` 定义）：

- 视频：`v<quality_id>_<codec>_<bandwidth_kbps>`，例如 `v80_avc_2400`、`v80_avc_3100`（同清晰度同编码不同码率用带宽区分）。
- 音频：`a<audio_id>_<codec>_<bandwidth_kbps>`，例如 `a30280_m4a_192`、`a30251_flac_…`。
- DURL：`durl_<quality_id>`，例如 `durl_64`。

### download：精确选流并下载

```bash
# 精确选择视频+音频（spec 来自 resolve）
bbdown-cli download BV1xx411c7Xg --video-format v32_avc_48 --audio-format a30216_m4a_67 \
  --output-dir D:/out --ffmpeg-path D:/tools/ffmpeg.exe --json

# 单轨：仅音频
bbdown-cli download BV1xx411c7Xg --audio-only --audio-format a30216_m4a_67 --output-dir D:/out

# 人类默认模式：打印产物路径，日志与进度写 stderr
bbdown-cli download BV1xx411c7Xg --audio-only --audio-format a30216_m4a_67 --output-dir D:/out -q

# DURL
bbdown-cli download BV1xx411c7Xg --durl-format durl_64 --output-dir D:/out --ffmpeg-path D:/tools/ffmpeg.exe --json

# 字幕按轨道/语言 + 三格式导出；弹幕 XML+ASS（可调样式）
bbdown-cli download BV… --subtitle zh-CN --subtitle ai-zh --subtitle-format srt,vtt,txt \
  --danmaku D --danmaku-format xml,ass --danmaku-width 1920 --danmaku-height 1080 \
  --danmaku-font 黑体 --danmaku-font-size 40 --output-dir D:/out --json
```

- 默认下载视频+音频（混流 `--mux mpeg4`）；`--video-only` / `--audio-only` 只下单轨。
- `--video-format` / `--audio-format` / `--durl-format` 必须来自 `resolve` 输出；找不到时退出码 5（`stream_not_found`）。
- `--durl-format` 强制以 `fnval=1` 请求并校验 `durl_<qn>`（仅 `--api web`；不能与 `--video-format/--audio-format` 或 `--video-only/--audio-only` 混用）。
- `--pages` 默认当前/首个分 P；`--pages all` 下载全部分 P。当前一次 `download` 的 `--video-format/--audio-format` 应用于所选分 P；**多 P/番剧逐 P 独立选不同格式时，对每页分别调用 `download --pages N --video-format … --audio-format …`**。
- `--subtitle` 用逗号或重复指定：匹配字幕 `id`、`id_str`、`lan`（忽略大小写）、`lan_doc`，或 `all`。没有匹配轨道时退出码 5（`subtitle_not_found`）。
- 字幕文件写到媒体文件同目录：`<媒体名>.<lan>.<srt|vtt|txt>`；弹幕写到 `<媒体名>.danmaku.xml` / `.danmaku.ass`。
- 弹幕 `d` 取 `comment.bilibili.com/{cid}.xml`（保留原始 XML）；`D` 走 APP gRPC `DmSegMobile` 360 秒分段全量。ASS 默认跳过 0/7–15 等高级/脚本模式，仅保留 1–6。
- 常用扩展选项：
  - `--encoding-priority` / `--dfn-priority` / `--audio-quality`：未指定精确格式 ID 时的选择优先级；
  - `--file-pattern` / `--multi-file-pattern`：文件名模板（变量如 `<videoTitle>`、`<pageNumber>`、`<pageTitle>`、`<bvid>`、`<dfn>`、`<res>`、`<ownerName>` 等，透传 Core `SavePath`）；
  - `--delay-per-page <sec>`、`--stop-on-error`、`--embed-metadata`；
  - `--use-aria2c` + `--aria2c-path` / `--aria2c-args`、`--single-thread`、`--no-force-http`；
  - `--mux <mpeg4|mkv|mp4box|none>`、`--ffmpeg-path`、`--mp4box-path`；
  - `--user-agent`、`--retry <n>`。

输出 JSON（`schema_version=1`）要点：

```json
{
  "schema_version": 1,
  "command": "download",
  "input": "BV1xx411c7Xg",
  "api": "web",
  "bvid": "BV1xx411c7Xg",
  "aid": "271",
  "ep_id": "",
  "owner_name": "…",
  "owner_mid": "2",
  "title": "弹幕测试专用",
  "output_dir": "D:\\out",
  "media_files": ["D:\\out\\弹幕测试专用.m4a"],
  "subtitle_files": [],
  "danmaku_files": ["D:\\out\\弹幕测试专用.danmaku.xml", "D:\\out\\弹幕测试专用.danmaku.ass"]
}
```

### 仅字幕 / 仅弹幕：`--no-media`

不下载音视频媒体，只解析元数据/字幕轨/分 P 并导出字幕或弹幕。**不要求、不调用 FFmpeg/MP4Box/aria2c，不受 `--mux` 必需依赖影响**：

```bash
# 仅字幕（按 lan/id 精确选择，支持 srt/vtt/txt 多格式）
bbdown-cli download BV1xx411c7Xg --no-media --subtitle zh-CN --subtitle-format srt,vtt \
  --output-dir D:/out --json

# 仅弹幕（d=网页 XML 采样；D=APP 全量分段）
bbdown-cli download BV1xx411c7Xg --no-media --danmaku d --danmaku-format xml,ass \
  --output-dir D:/out --json

# 多分 P：默认当前页；--pages all / 2,4 等按页导出
bbdown-cli download BV… --no-media --pages all --danmaku D --output-dir D:/out
```

- 必须至少指定一种字幕或弹幕来源（`--subtitle …` 或 `--danmaku d|D`），否则退出码 2（`usage`）。
- 与 `--video-format` / `--audio-format` / `--durl-format` / `--video-only` / `--audio-only` 冲突时退出码 2（`usage`）；在读取 Cookie、创建输出目录之前完成校验，非法调用无文件副作用。
- 输出目录基名：`<标题>`；一次选择多个分 P 时为 `<标题> - P<n>`（与媒体下载命名规则一致）；文件为 `<基名>.<lan>.<srt|vtt|txt>` 与 `<基名>.danmaku.xml|ass`（字幕语言段沿用净化规则，如 `zh-CN` → `zh-cn`）。
- JSON（`schema_version=1`）中 `media_files=[]`，`subtitle_files` / `danmaku_files` 列出实际产物；日志、JSONL 事件、错误、退出码与只读 Cookie 契约不变。没有匹配字幕时退出码 5（`subtitle_not_found`）。

### 元数据补充（向后兼容）

- `resolve` / `download` JSON 在原有字段之外补充 `bvid` / `aid` / `ep_id`（resource/page/download 结果），`download` 结果补充 `owner_name` / `owner_mid`。
- `resolve` 字幕轨补充 `ai_status` / `ai_type`（来自 `x/player/wbi/v2` 的 `ai_status`/`ai_type`；回退到 APP/view 清单时无该元数据，值为 0）。
- 未改任何已有字段名/含义，`schema_version` 仍为 `1`；`channel` 字段现有 vendored `VInfo/Page` 未暴露（需要新增 Core 接口字段/额外请求），本版本未添加。

### login：可选的网页端扫码登录辅助

```bash
bbdown-cli login --out D:/secrets/bili-cookie.txt
bbdown-cli login --out D:/secrets/bili-cookie.txt --qr-out D:/secrets/bili-qr.png --json
bbdown-cli resolve BV1xx411c7Xg --cookie-file D:/secrets/bili-cookie.txt --json
```

- **必须显式指定 `--out <path>`**：Cookie 以 UTF-8 无 BOM 原子写入该文件，可直接传给 `--cookie-file`。程序不会写入 `BBDown.data`、`BBDown.config` 或当前目录的 `qrcode.png`。
- `--qr-out <png>` 可选：把二维码 PNG 写到指定路径；不指定时仅在终端（stderr）打印 ASCII 二维码。
- 二维码过期/取消返回退出码 3（`auth_required`），不会写出半截 Cookie 或残留临时文件。
- `--json` 输出（`schema_version=1`，不含 Cookie 值）：

```json
{"schema_version":1,"command":"login","channel":"web","cookie_file":"D:\\secrets\\bili-cookie.txt"}
```

### skills：内置、与版本同步的 Agent 使用指南

面向 AI Agent 的纯文本指南随二进制发布（嵌入单文件/AOT 产物），不访问网络、不需要 Cookie、不写任何文件，也不接受 `--json`：

```bash
bbdown-cli skills list
bbdown-cli skills get core
bbdown-cli skills get core --ref json-contract
bbdown-cli skills get core --ref commands --ref workflows
bbdown-cli skills get core --full
```

- 当前内置 `core` 主指南与 `commands`、`json-contract`、`workflows` 三份参考文档；内容来源于仓库 [`skill-data/core/`](skill-data/core/)，构建时嵌入程序，指南与安装版本天然一致。
- `--ref` 可重复，接受名称、`references/<name>.md` 或 `<name>.md`；`--full` 输出主指南与全部参考，不能与 `--ref` 同时使用。
- 输出纯文本到 stdout；用法错误仍返回退出码 2（`usage`），带 `--json` 时错误按 JSONL 写 stderr。
- 外部 Agent 的最短接入方式：先运行 `bbdown-cli skills get core`，再按指南调用 `resolve` / `download` / `login`。

## 凭据与只读

- 来源优先级：`--cookie-file <path>` / `--cookie-env <name>` / `--cookie-stdin`（三者互斥）；都未指定时读取环境变量 `BBDOWN_COOKIE`。
- **任何情况下都不读取程序目录的 `BBDown.data`、不写回凭据、不自动续期 Cookie**（core 补丁 `IgnoreCredentialFile`）。`login` 只写显式 `--out` / `--qr-out` 路径。
- Cookie 值不写入 stdout、stderr、日志或错误：`OutputHost.Redact` 替换完整 Cookie 值以及 `SESSDATA/bili_jct/access_key/access_token/refresh_token/csrf/DedeUserID__ckMd5/DedeUserID` 键值。
- 安装目录可只读：下载产物只写 `--output-dir`；不写 `BBDown.config`/`BBDown.archives`/`qrcode.png`/`debug_*.json`。
- 参数校验全部通过后才读取 Cookie / 创建输出目录；非法参数不会产生目录或文件副作用。

## 退出码与结构化错误

| 退出码 | 类别 | 含义 |
|---:|---|---|
| 0 | — | 成功 |
| 2 | `usage` / `api_bad_request` | 参数/用法错误或输入不合法 |
| 3 | `auth_required` | 需要登录 / 凭据无效 / 401/403 / 登录二维码过期 |
| 4 | `risk_control` | 风控拦截（HTTP 412、code -352、人机验证等，可重试） |
| 5 | `resource_unavailable` / `stream_not_found` / `subtitle_not_found` / `operation_failed` | 资源不存在/受限/试看/DRM，或所选流/字幕轨不可用 |
| 6 | `dependency_missing` | 缺少 ffmpeg / mp4box / aria2c（错误信息附带 `--*-path` 与 `--mux none` 提示） |
| 8 | `network_error` / `timeout` | 网络或超时（多数可重试） |
| 9 | `io_error` | 本地 IO/工作目录/Cookie 或产物写入错误 |
| 10 | `internal_error` / `api_error` | 内部或未分类 API 错误 |
| 130 | `cancelled` | 用户取消（Ctrl+C / 取消令牌） |

`--json` 模式下错误写 stderr：

```json
{"schema_version":1,"type":"error","error":{"exit_code":5,"category":"stream_not_found","message":"未知音频流格式 ID：…","retryable":false}}
```

## JSONL 事件（stderr）

`--json` 模式下 stderr 每行一个 JSON：`type=log`（level/message）、`type=progress`（event=start/sample/end，sample 含 ratio/total_bytes/speed/detail，scope=`task`）、`type=error`。stdout 始终只有最终结果（成功时）或为空（失败时）。`--quiet` 抑制非错误日志/进度，`--no-progress` 抑制进度。

## 临时文件与原子写入

- 宿主写出的 Cookie、二维码、字幕先写同目录临时文件再原子改名，失败/取消时清理临时文件；弹幕 XML/ASS 同样原子写。
- 下载成功/混流完成后清理空的分 P 临时目录与 `.covers`，不删除用户文件或非空目录。
- 下载中断/失败时保留 `.download` / `.aria2` / 裸轨分片以便重跑续传（Core 既有行为）。
- 外部后处理失败/超时会清理 `.out.mp4` 残留。
- `--mux none` 时 Core 保留裸轨在 `<output-dir>/<aid>/` 下（不混流、不需要 FFmpeg）。

## 已知限制（v0.1.0）

- **登录**：`login` 仅实现网页端扫码并把 Cookie 写到显式 `--out`；TV/APP 通道与非扫码登录未提供，按需自行注入 `BBDOWN_COOKIE` / 文件 / stdin。
- **`--no-media`**：面向视频/番剧/课程管道，非视频资源（直播/专栏/空间等）不支持仅字幕/弹幕模式；`ai_status`/`ai_type` 仅来自播放器接口字幕清单（回退来源为 0）；`channel` 字段现有 Core 未暴露，未添加。
- **逐 P 不同格式**：需要按页多次调用 `download --pages N`；一次调用的格式 ID 对所选页统一。
- **DURL**：仅 `--api web` 且显式 `--include-durl` / `--durl-format durl_<qn>` 请求；单次响应只对应一个 qn（不会自动枚举所有 DURL 画质）。
- **非视频资源**（直播/专栏/文集/空间/音频）：`download` 会把输入分发给 `BBDown.Core` 的 `WorkerDispatcher`，但本版本未提供对应内容字符/输出细项参数与测试；完整功能仍以视频/番剧/课程管道为主。
- **字幕**：优先 `x/player/wbi/v2`（保留 CC/AI、语言、锁定、type 等元数据）；匿名回退 APP 接口时元数据会退化（无 id/type，AI 仅按 `ai-` 前缀判断）。INTL 非 JSON 字幕仅能原样按 SRT 写出，无法转 VTT/TXT。
- **弹幕**：仅输出 XML/ASS（`D` 内部经 protobuf 但暂不直接导出 `.pb`）；ASS 样式覆盖画布/字体/字号与模式过滤，不暴露完整 Danmaku2Ass 布局算法参数。
- **NativeAOT**：项目已开启 `PublishAot` 与 JSON 源生成；本机无 MSVC C++ 生成工具，仅完成自包含单文件 Release 冒烟，AOT 链接发布需在带 VS Build Tools 的环境/CI 验证。
- **`--mux none`**：不产出 `media_files` 条目，裸轨保留在 `<output-dir>/<aid>/` 下。

## 目录与致谢

```
src/BbdownCli/                 CLI 宿主（参数/命令/JSON/错误/输出/登录/内置 skills）
skill-data/core/               内置 Agent 使用指南源文件（嵌入二进制，由 skills get 输出）
third_party/bbdownnext/        vendored BBDownNext.Core（MIT，固定 commit，含本地补丁）
tests/BbdownCli.Tests/         xunit.v3 单元测试
scripts/build-release.ps1      独立发布构建脚本（单文件 / AOT / 框架依赖）
scripts/install.ps1            本地安装辅助（仅复制可执行文件，不改 PATH）
.github/workflows/ci.yml       CI：构建测试、单文件产物与可选 AOT 构建（不自动发布）
docs/DEVELOPMENT.md            架构、约定、已知坑与决策索引
docs/RELEASE.md                发布、安装与冒烟验证记录
docs/decisions/                设计决策记录
```

上游：`KaiHuaDou/BBDownNext` @ `2903a59f57c47c3b440aa675e662773f60513974`（MIT，见 `third_party/bbdownnext/LICENSE`）。本仓库不是 GitHub fork，差异均包含在本仓库当前快照与 `docs/DEVELOPMENT.md` 的补丁清单中。
