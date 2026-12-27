# JSON 契约

`resolve`、`download`、`login` 使用 `--json` 时：

- stdout 只写**单个**结果 JSON 文档；失败时 stdout 为空。
- stderr 每行一个 JSON（JSONL）：`type=log`、`type=progress`、`type=error`。
- `--quiet` 抑制非错误日志与进度；`--no-progress` 抑制进度（`--json` 下同时抑制 progress JSONL）。
- 中文不转义；Windows 重定向输出为 UTF-8 无 BOM。
- 现有字段名/含义保持不变，新增字段只追加；`schema_version` 目前为 `1`。

## resolve 结果

```json
{
  "schema_version": 1,
  "command": "resolve",
  "input": "BV1xx411c7Xg",
  "api": "web",
  "resource": {
    "kind": "av", "bvid": "BV1xx411c7Xg", "aid": "271", "ep_id": "",
    "title": "…", "description": "…", "cover_url": "…", "pub_time": 1249886475,
    "is_bangumi": false, "is_cheese": false, "is_interactive": false,
    "owner_name": "…", "owner_mid": "…",
    "pages": [
      { "index": 1, "bvid": "BV1xx411c7Xg", "aid": "271", "cid": "…", "ep_id": "",
        "title": "", "duration_seconds": 1213, "resolution": "…", "owner_name": "…", "owner_mid": "…" }
    ]
  },
  "pages": [
    {
      "index": 1, "bvid": "BV1xx411c7Xg", "aid": "271", "cid": "…", "ep_id": "",
      "title": "", "duration_seconds": 1213, "parsed_duration_seconds": 1213,
      "streams": {
        "video": [
          { "kind": "video", "format_id": "v80_avc_2400", "quality_id": "80", "quality_name": "…",
            "codec": "AVC", "bandwidth_kbps": 2400, "url": "…", "backup_urls": [],
            "width": 1920, "height": 1080, "resolution": "1920x1080", "frame_rate": "…",
            "duration_seconds": 1213, "size_bytes": 0, "hdr": false, "dolby_vision": false,
            "dolby": false, "hi_res": false, "segment_count": 0, "segment_urls": [] }
        ],
        "audio": [
          { "kind": "audio", "format_id": "a30280_m4a_192", "...": "与视频流同结构，宽高/帧率为 0/空" }
        ],
        "durl": [
          { "kind": "durl", "format_id": "durl_64", "quality_id": "64", "quality_name": "…",
            "codec": "AVC", "segment_count": 1, "segment_urls": ["…"] }
        ]
      },
      "subtitles": [
        { "id": 123, "id_str": "123", "lan": "zh-CN", "lan_doc": "中文（简体）",
          "is_ai": false, "is_locked": false, "type": 0,
          "ai_status": 0, "ai_type": 0, "author_mid": 0, "url": "https://…" }
      ]
    }
  ]
}
```

### 稳定 format_id 规则

- 视频：`v<quality_id>_<codec>_<bandwidth_kbps>`，如 `v80_avc_2400`；同清晰度同编码不同码率用带宽区分。
- 音频：`a<audio_id>_<codec>_<bandwidth_kbps>`，如 `a30280_m4a_192`。
- DURL：`durl_<quality_id>`，如 `durl_64`。
- `format_id` 由 Core 定义，直接用于 `download` 的 `--video-format` / `--audio-format` / `--durl-format`。

## download 结果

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
  "owner_mid": "…",
  "title": "…",
  "output_dir": "D:\\out",
  "media_files": ["D:\\out\\标题.m4a"],
  "subtitle_files": [],
  "danmaku_files": []
}
```

- `media_files`：实际媒体产物路径；`--no-media` 或 `--mux none` 时为空数组。
- `subtitle_files`：`<基名>.<lan>.<srt|vtt|txt>` 路径列表。
- `danmaku_files`：`<基名>.danmaku.xml` / `.danmaku.ass` 路径列表。
- 下载成功后会清理空的分 P 临时目录与 `.covers`；失败/中断保留 `.download` / `.aria2` 分片以便续跑。

## login 结果

```json
{"schema_version":1,"command":"login","channel":"web","cookie_file":"D:\\secrets\\bili-cookie.txt"}
```

只含 Cookie 文件路径，不含 Cookie 值。

## stderr JSONL 事件

日志：

```json
{"type":"log","level":"info","message":"…"}
```

进度：

```json
{"type":"progress","event":"sample","stage":"","scope":"task","ratio":0.25,"total_bytes":512,"speed":1024}
```

- `event` 为 `start` / `sample` / `end`；`sample` 含 `ratio`、`total_bytes`、`speed`，可选 `detail`。
- `--quiet` / `--no-progress` 会抑制进度事件。

错误：

```json
{"schema_version":1,"type":"error","error":{"exit_code":5,"category":"stream_not_found","message":"…","retryable":false}}
```

失败时 stdout 为空，stderr 末行为上述错误对象。

## 退出码与错误分类

| 退出码 | `category` | 含义 |
| ---: | --- | --- |
| 0 | — | 成功 |
| 2 | `usage` / `api_bad_request` | 参数/用法错误、输入不合法、`skills` 用法错误或不支持 `--json` |
| 3 | `auth_required` | 需要登录、凭据无效、401/403、登录二维码过期/取消 |
| 4 | `risk_control` | 风控拦截（HTTP 412、code -352、人机验证等，可重试） |
| 5 | `resource_unavailable` / `stream_not_found` / `subtitle_not_found` / `operation_failed` | 资源不存在/受限/试看/DRM，或所选流/字幕轨不可用 |
| 6 | `dependency_missing` | 缺少 ffmpeg / mp4box / aria2c；错误信息附带 `--*-path` 与 `--mux none` 提示 |
| 8 | `network_error` / `timeout` | 网络或超时（多数可重试） |
| 9 | `io_error` | 本地 IO、工作目录、Cookie 或产物写入错误 |
| 10 | `internal_error` / `api_error` | 内部或未分类 API 错误 |
| 130 | `cancelled` | 用户取消（Ctrl+C / 取消令牌） |

## skills 输出

`skills list` / `skills get` 向 stdout 输出纯文本（Markdown），不适用 `--json`；失败仍按退出码 2 / `usage` 处理，带 `--json` 时错误写 stderr JSONL。
