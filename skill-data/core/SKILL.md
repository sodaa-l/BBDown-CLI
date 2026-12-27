---
name: bbdown-cli
description: 使用 bbdown-cli 无头解析/下载哔哩哔哩视频、导出字幕与弹幕、扫码登录。需要调用 bbdown-cli 的 resolve/download/login 子进程、解析 --json 输出、处理退出码或 Cookie 只读注入时使用。
---

# bbdown-cli 核心指南

`bbdown-cli` 是独立的哔哩哔哩下载 CLI：解析资源、精确选流下载、导出字幕/弹幕、网页端扫码登录，支持 `--json` 无头调用。本指南与当前安装的 `bbdown-cli` 版本一起发布；需要细节时按下方路由用 `--ref` 加载对应参考文档。

## 开始之前

```bash
bbdown-cli --version
bbdown-cli --help
bbdown-cli help resolve          # 也可查看 download / login / skills
```

## 核心规则

- 机器调用加 `--json --quiet`（需要 JSONL 进度事件时去掉 `--quiet`）。成功时 stdout 只有单个 JSON 文档；失败时 stdout 为空，错误是 stderr 上的 JSONL `type=error`。
- 先 `resolve` 后 `download`：从 `resolve` 返回的 `format_id`、分 P 与字幕轨里选择，不要凭猜测拼格式 ID。
- 默认只处理当前/首个分 P；需要全部或指定分 P 时显式传 `--pages all` / `--pages 1,2` / `--pages 3-5`。
- 登录凭据只通过 `--cookie-file`、`--cookie-env`、`--cookie-stdin` 或环境变量 `BBDOWN_COOKIE` 注入；不要把 Cookie 放进普通命令行参数、日志或输出。
- 程序只读安装目录；产物只写到 `--output-dir`（默认当前目录），`login` 只写显式 `--out` / `--qr-out`。
- 按退出码分支：只有 4（风控）和多数 8（网络/超时）适合重试，其余按错误 `category` 处理。

## 最短工作流

1. 解析资源并列出流与字幕轨：

```bash
bbdown-cli resolve BV1xx411c7Xg --json --quiet
```

2. 从 `pages[].streams.video[]` / `audio[]` 取稳定的 `format_id`（如 `v80_avc_2400`、`a30280_m4a_192`），精确下载：

```bash
bbdown-cli download BV1xx411c7Xg \
  --video-format v80_avc_2400 --audio-format a30280_m4a_192 \
  --output-dir D:/out --json --quiet
```

3. 只导出字幕或弹幕（不下载媒体、不要求 FFmpeg）：

```bash
bbdown-cli download BV1xx411c7Xg --no-media --subtitle zh-CN \
  --subtitle-format srt,vtt --output-dir D:/out --json --quiet

bbdown-cli download BV1xx411c7Xg --no-media --danmaku D \
  --danmaku-format xml,ass --output-dir D:/out --json --quiet
```

4. 需要登录态时先扫码把 Cookie 写入显式文件，再传给后续命令：

```bash
bbdown-cli login --out D:/secrets/bili-cookie.txt --json --quiet
bbdown-cli resolve BV1xx411c7Xg --cookie-file D:/secrets/bili-cookie.txt --json --quiet
```

## 常见坑

- `download` 默认下载视频+音频并混流（`--mux mpeg4`），需要 ffmpeg；缺依赖退出码 6。只下音频/视频用 `--audio-only` / `--video-only`；`--mux none` 不混流，不产出 `media_files`。
- `--video-format` / `--audio-format` / `--durl-format` 必须与 `resolve` 的 `format_id` 精确匹配，否则退出码 5（`stream_not_found`）。
- `--no-media` 必须同时指定 `--subtitle` 或 `--danmaku d|D`，且不能与 `--video-format` / `--audio-format` / `--durl-format` / `--video-only` / `--audio-only` 混用，否则退出码 2（`usage`）。
- DURL 仅 `--api web` 支持；解析时需 `--include-durl`，下载用 `--durl-format durl_<qn>`，一次只选一个 `qn`。
- 一次 `download` 的格式 ID 对所选全部分 P 生效；逐 P 需要不同格式时，按页分别调用 `download --pages N ...`。
- 匹配不到字幕返回退出码 5（`subtitle_not_found`）。
- 字幕写到 `<基名>.<lan>.<srt|vtt|txt>`，已有同名文件时用 `_1` 避让；弹幕写到 `<基名>.danmaku.xml` / `.danmaku.ass`；多分 P 基名为 `<标题> - P<n>`。
- 下载中断/失败会保留 `.download` / `.aria2` 分片以便续跑；重试时复用同一 `--output-dir`。

## 按需加载参考文档

```bash
bbdown-cli skills get core --ref commands
bbdown-cli skills get core --ref json-contract
bbdown-cli skills get core --ref workflows
bbdown-cli skills get core --full          # 主指南 + 全部参考（较长）
```

| 参考文档 | 何时加载 |
| --- | --- |
| `commands` | 查全部命令/选项、分 P、字幕/弹幕、格式优先级、网络与输出选项 |
| `json-contract` | 解析 `resolve` / `download` / `login` JSON 字段、stderr 事件、退出码与错误分类 |
| `workflows` | 常见端到端任务、Cookie 只读、批量导出、登录与重试策略 |

## 安全与边界

- Cookie 只作为凭据输入，不回显、不记录、不传给其他命令；`OutputHost.Redact` 会脱敏，但调用方不应依赖它兜底。
- CLI 禁止读取/写入程序目录的 `BBDown.data`、`BBDown.config`、`BBDown.archives`、`qrcode.png`，不要绕过它自行创建这些文件。
- 面向视频/番剧/课程管道提供稳定 `format_id`、精确选流与 `--no-media`；非视频资源（直播/专栏/空间等）仅透传上游路径，不支持仅字幕/弹幕模式。
- 更多人类可读说明见 `bbdown-cli help <command>` 与仓库 README。
