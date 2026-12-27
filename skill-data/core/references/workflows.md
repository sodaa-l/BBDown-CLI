# 常见工作流与安全规则

## 0. 先确认环境与版本

```bash
bbdown-cli --version
bbdown-cli skills get core --ref json-contract
```

下载媒体需要 FFmpeg（默认 `--mux mpeg4`）；可用 `--ffmpeg-path <path>` 指定。只导出字幕/弹幕时使用 `--no-media`，不需要任何外部媒体工具。

## 1. 解析并挑选流

```bash
bbdown-cli resolve BV1xx411c7Xg --json --quiet
bbdown-cli resolve BV1xx411c7Xg --pages all --json --quiet
bbdown-cli resolve BV1xx411c7Xg --include-durl --durl-qn 127 --json --quiet
```

从结果中选择：

- 视频流：`pages[i].streams.video[].format_id`（结合 `quality_name`、`codec`、`bandwidth_kbps`、`resolution`、`hdr`、`dolby_vision`）。
- 音频流：`pages[i].streams.audio[].format_id`（结合 `codec`、`bandwidth_kbps`、`dolby`、`hi_res`）。
- 字幕轨：`pages[i].subtitles[]`（用 `id`、`id_str`、`lan`、`lan_doc` 或 `all` 匹配）。
- 分 P：`pages[].index`；默认只返回当前/首个分 P。

## 2. 精确下载

```bash
# 视频 + 音频（默认混流）
bbdown-cli download BV1xx411c7Xg \
  --video-format v80_avc_2400 --audio-format a30280_m4a_192 \
  --output-dir D:/out --json --quiet

# 仅音频
bbdown-cli download BV1xx411c7Xg --audio-only \
  --audio-format a30280_m4a_192 --output-dir D:/out --json --quiet

# DURL（仅 --api web）
bbdown-cli download BV1xx411c7Xg --durl-format durl_64 \
  --output-dir D:/out --json --quiet
```

- 缺少 `format_id` 或无法匹配返回退出码 5（`stream_not_found`）。
- 多分 P 逐页不同格式时，对每页单独调用 `download --pages N ...`。
- 不覆盖重试：失败后复用同一个 `--output-dir`，程序会保留 `.download` / `.aria2` 分片以便续跑。

## 3. 仅字幕 / 仅弹幕

```bash
# 导出多语言字幕（可重复 --subtitle）
bbdown-cli download BV1xx411c7Xg --no-media \
  --subtitle zh-CN --subtitle ai-zh --subtitle-format srt,vtt,txt \
  --output-dir D:/out --json --quiet

# 弹幕：d = 网页 XML 采样；D = APP 全量分段；输出 XML+ASS
bbdown-cli download BV1xx411c7Xg --no-media \
  --danmaku D --danmaku-format xml,ass \
  --danmaku-width 1920 --danmaku-height 1080 \
  --danmaku-font 黑体 --danmaku-font-size 40 \
  --output-dir D:/out --json --quiet

# 多分 P 批量导出
bbdown-cli download BV1xx411c7Xg --no-media --pages all \
  --subtitle all --subtitle-format srt --output-dir D:/out --json --quiet
```

规则：

- 必须至少指定 `--subtitle` 或 `--danmaku d|D`；否则退出码 2。
- 不能同时指定选流/单轨选项（`--video-format`、`--audio-format`、`--durl-format`、`--video-only`、`--audio-only`）；否则退出码 2。
- 成功时 `media_files=[]`，产物记录在 `subtitle_files` / `danmaku_files`。
- 没有任何字幕轨匹配时退出码 5（`subtitle_not_found`）。
- 输出基名：单页/单选中页为 `<标题>`，多选中页为 `<标题> - P<n>`；文件名为 `<基名>.<lan>.<ext>` 与 `<基名>.danmaku.xml|ass`。

## 4. 登录与 Cookie 注入

```bash
# 扫码登录：Cookie 只写到显式 --out 文件
bbdown-cli login --out D:/secrets/bili-cookie.txt --json --quiet

# 可选把二维码 PNG 写到显式路径；不指定时只在 stderr 打印 ASCII 二维码
bbdown-cli login --out D:/secrets/bili-cookie.txt --qr-out D:/secrets/bili-qr.png

# 后续命令使用文件注入登录态
bbdown-cli resolve BV1xx411c7Xg --cookie-file D:/secrets/bili-cookie.txt --json --quiet
```

安全规则：

- `login` 必须显式指定 `--out`；不要期待它写默认文件。Cookie 文件与二维码文件会收紧为仅当前用户可读写（Unix `0600` / Windows 保护 DACL）。
- 二维码过期/取消返回退出码 3（`auth_required`），并清理本次写出的 `--qr-out` 图片。
- 三种来源互斥：`--cookie-file` / `--cookie-env` / `--cookie-stdin`；都未指定时用 `BBDOWN_COOKIE`。
- 不要把 Cookie 值直接放进命令参数（会进入 shell 历史和进程列表）；优先文件/环境变量/stdin。
- CLI 不读取也不写入程序目录的 `BBDown.data`、`BBDown.config`、`BBDown.archives`、`qrcode.png`，不自动续期 Cookie。
- 输出中的 Cookie 键值会被 `OutputHost.Redact` 脱敏，但仍不应主动打印凭据。

## 5. 错误处理与重试

| 情况 | 处理 |
| --- | --- |
| 退出码 2 `usage` | 修正参数，不要重试；检查 `--no-media`/选流冲突、缺失输入、`--json` 与 `skills` 混用 |
| 退出码 3 `auth_required` | 需要登录或 Cookie 失效；用 `login --out ...` 重新获取或注入有效 Cookie |
| 退出码 4 `risk_control` | 风控可重试；降低频率、稍后重试或减少并发，避免高频请求 |
| 退出码 5 `stream_not_found` / `subtitle_not_found` | 重新 `resolve` 确认 `format_id` / 字幕语言后再调用 |
| 退出码 6 `dependency_missing` | 安装 FFmpeg/MP4Box/aria2c 或用 `--ffmpeg-path` 等指定；仅字幕/弹幕可改用 `--no-media` |
| 退出码 8 `network_error` / `timeout` | 多数可重试；检查网络/代理或增加 `--retry` |
| 退出码 9 `io_error` | 检查输出目录权限、磁盘空间或 Cookie 路径 |
| 退出码 10 `internal_error` | 不要盲目重试；保留 stderr 错误 JSON 供排查 |
| 退出码 130 `cancelled` | 已取消；如需续跑可复用输出目录 |

## 6. 机器调用检查清单

- 始终检查进程退出码，而不是只读 stdout。
- `--json` 成功时 stdout 是单个 JSON 对象；失败时 stdout 为空且 stderr 末行是 `type=error` JSON。
- 日志/进度事件会出现在 stderr；需要安静环境用 `--quiet`，需要进度但不要日志可配合 `--no-progress`（二者按需组合）。
- 输出路径用 JSON 中的 `*_files` 字段，不要凭标题猜测文件名。
- 非视频资源（直播/专栏/空间等）仅透传上游路径，不承诺精确选流与 `--no-media`。
