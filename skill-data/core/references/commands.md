# 命令与选项速查

命令形式：

```bash
bbdown-cli resolve  <url|BV|av|ep|ss> [选项]
bbdown-cli download <url|BV|av|ep|ss> [选项]
bbdown-cli login    --out <cookie-file> [--qr-out <png>] [选项]
bbdown-cli skills   list | get <skill> [--ref <name>] [--full]
bbdown-cli --version | --help | help [resolve|download|login|skills]
```

`bbdown-cli help <command>` 是帮助文本的权威来源；本页是给 Agent 的速查。

## 通用选项

| 选项 | 说明 |
| --- | --- |
| `-h, --help` | 显示帮助（子命令后也可用） |
| `-V, --version` | 显示版本 |
| `-j, --json` | stdout 仅输出最终 JSON；日志/进度/错误以 JSONL 写 stderr（`skills` 不支持） |
| `-q, --quiet` | 不输出非错误日志与进度，错误仍输出 |
| `--no-progress` | 不输出进度；`--json` 下同时抑制 progress JSONL |
| `--api <web\|tv\|app\|intl>` | 解析通道，默认 `web` |
| `--user-agent <ua>` | 覆盖请求 User-Agent |
| `--retry <n>` | 单项失败重试次数，默认 3，范围 0–20 |
| `--cookie-file <path>` | 从文件读取 Cookie（UTF-8） |
| `--cookie-env <name>` | 从环境变量读取 Cookie |
| `--cookie-stdin` | 从 stdin 读取 Cookie（仅显式指定时读取 stdin） |

三种 Cookie 选项互斥；都未指定时读取环境变量 `BBDOWN_COOKIE`。绝不读取程序目录的 `BBDown.data`。

短别名：`-h` = `--help`，`-V` = `--version`，`-j` = `--json`，`-q` = `--quiet`，`-o` = `--output-dir`，`-p` = `--pages`。

## resolve

```bash
bbdown-cli resolve <input> [--pages <expr>] [--include-durl] [--durl-qn <qn>] [--no-subtitles] [通用选项]
```

| 选项 | 说明 |
| --- | --- |
| `--pages <expr>` | 分 P 选择：`all`、`1`、`1,2`、`3-5`、`latest/last` 等；默认当前/首个分 P |
| `--include-durl` | 额外请求 DURL/FLV 流（仅 `--api web`；配合 `--durl-qn`） |
| `--durl-qn <qn>` | DURL 请求清晰度 id（正整数），默认 127 |
| `--no-subtitles` | 不列出字幕轨道 |
| `-j, --json` | 输出 `schema_version=1` 的解析结果 |

输出要点：`resource`（标题、封面、UP 主、分 P 列表）、`pages[].streams.{video,audio,durl}`（每条流含稳定 `format_id`、画质、编码、带宽、分辨率/帧率/HDR/杜比等）、`pages[].subtitles`（`id`、`id_str`、`lan`、`lan_doc`、`is_ai`、`is_locked`、`type`、`ai_status`、`ai_type`、`author_mid`、`url`）。

## download

```bash
bbdown-cli download <input> [选项]
```

### 精确选流

| 选项 | 说明 |
| --- | --- |
| `--video-format <id>` | 视频流 `format_id`（来自 `resolve`，如 `v80_avc_2400`） |
| `--audio-format <id>` | 音频流 `format_id`（如 `a30280_m4a_192`） |
| `--durl-format <durl_qn>` | DURL 整段流（如 `durl_80`；仅 `--api web`） |
| `--video-only` / `--audio-only` | 只下载单轨 |
| `--encoding-priority <list>` | 未指定精确 ID 时的编码优先级，如 `avc,hevc` |
| `--dfn-priority <list>` | 未指定精确 ID 时的画质优先级 |
| `--audio-quality <list>` | 未指定精确 ID 时的音质优先级 |

### 仅字幕 / 仅弹幕（`--no-media`）

- 不下载媒体、不要求/不调用 FFmpeg、MP4Box 或 aria2c。
- 必须至少指定 `--subtitle` 或 `--danmaku d|D`，否则退出码 2。
- 不能与 `--video-format` / `--audio-format` / `--durl-format` / `--video-only` / `--audio-only` 混用，否则退出码 2。
- 输出 `media_files=[]`，`subtitle_files` / `danmaku_files` 列出实际产物。

### 分 P、输出与混流

| 选项 | 说明 |
| --- | --- |
| `--pages <expr>` | 默认当前/首个分 P；`all` 表示全部 |
| `-o, --output-dir <dir>` | 输出目录，默认当前目录 |
| `--file-pattern <tpl>` | 单 P 文件名模板（变量如 `<videoTitle>`、`<pageNumber>`、`<bvid>`、`<dfn>`、`<ownerName>`） |
| `--multi-file-pattern <tpl>` | 多 P 文件名模板 |
| `--delay-per-page <sec>` | 多 P 间隔秒数，默认 0 |
| `--mux <mpeg4\|mkv\|mp4box\|none>` | 混流方式，默认 `mpeg4`（需要 ffmpeg） |
| `--ffmpeg-path <path>` | 指定 FFmpeg |
| `--mp4box-path <path>` | 指定 MP4Box |
| `--embed-metadata` | 混流写入元数据 |
| `--stop-on-error` | 某分 P 失败即停止 |
| `--use-aria2c` | 使用 aria2c |
| `--aria2c-path <path>` / `--aria2c-args <args>` | 指定 aria2c 路径与参数 |
| `--single-thread` | 单线程下载 |
| `--no-force-http` | 不把 HTTPS 下载地址降为 HTTP |

### 字幕与弹幕

| 选项 | 说明 |
| --- | --- |
| `--subtitle <id\|lan\|all>` | 可重复或逗号分隔；匹配 `id`/`id_str`/`lan`/`lan_doc`/`all`，如 `--subtitle zh-CN --subtitle ai-zh` |
| `--subtitle-format <srt,vtt,txt>` | 默认 `srt` |
| `--danmaku <none\|d\|D>` | `d` = 网页 XML 采样；`D` = APP 分段全量；默认 `none` |
| `--danmaku-format <xml,ass>` | 默认 `xml,ass` |
| `--danmaku-width <n>` / `--danmaku-height <n>` | ASS 画布尺寸，默认 1920×1080 |
| `--danmaku-font <name>` / `--danmaku-font-size <n>` | ASS 字体与字号 |
| `--embed-metadata` | 混流写入元数据（仅媒体模式） |

ASS 默认跳过 0 与 7–15 等高级/脚本弹幕模式，仅保留 1–6。

## login

```bash
bbdown-cli login --out <cookie-file> [--qr-out <png>] [-j] [-q] [--no-progress]
```

- `--out <path>` 必需：Cookie 输出文件（UTF-8 无 BOM，可直接传给 `--cookie-file`）。
- `--qr-out <png>` 可选：把登录二维码 PNG 写到指定路径；不指定时仅在 stderr 打印 ASCII 二维码。
- 不会写入程序目录的 `BBDown.data`，也不会写当前目录的 `qrcode.png`。
- 二维码过期/取消返回退出码 3（`auth_required`）；本次已写出的 `--qr-out` 图片会被清理。
- `--json` 输出 `{"schema_version":1,"command":"login","channel":"web","cookie_file":"..."}`，不含 Cookie 值。

## skills

```bash
bbdown-cli skills list
bbdown-cli skills get core
bbdown-cli skills get core --ref commands
bbdown-cli skills get core --ref json-contract --ref workflows
bbdown-cli skills get core --full
```

- 输出纯文本到 stdout，不访问网络、不需要 Cookie、不写任何文件。
- 不支持 `--json`；`--json` 会返回退出码 2（`usage`）。
- `--ref` 可重复；接受名称、`references/<name>.md` 或 `<name>.md`（忽略大小写）。
- `--full` 与 `--ref` 不能同时使用。

## 环境变量

| 变量 | 用途 |
| --- | --- |
| `BBDOWN_COOKIE` | 默认 Cookie；显式 `--cookie-file` / `--cookie-env` / `--cookie-stdin` 优先 |
