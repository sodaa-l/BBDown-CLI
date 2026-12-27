# 决策 03. `--no-media` 仅字幕/弹幕导出与向后兼容元数据补充

> 日期：2026-12-27

## 背景

既有独立字幕/弹幕任务仍走保留的 `internal/bilibili` 抓取；需要 `download` 支持「不下载媒体，只解析元数据并导出字幕/弹幕」的无头模式，且不要求/不调用 FFmpeg，保持既有 `schema_version=1`、退出码与只读 Cookie 契约。同时补充 `resolve` 字幕轨的 `ai_status`/`ai_type` 以及可低成本获得的 `bvid/aid/ep_id/owner_name/owner_mid`。

## 方案

1. **`--no-media` 与媒体管道解耦**
   - `download` 新增 flag `--no-media`；参数校验阶段要求至少指定 `--subtitle` 或 `--danmaku d|D`，并与 `--video-format/--audio-format/--durl-format/--video-only/--audio-only` 互斥，否则 `CliUsageException`（退出码 2）。校验仍在读取 Cookie、创建输出目录之前完成。
   - 预取请求由 `DownloadCommand.BuildPrefetchRequest(baseReq, noMedia:true)` 构造：`Mux=None`，清空 `FFmpegPath/Mp4boxPath/Aria2cPath/Aria2cArgs/UseAria2c`，`Content=None`；因此 `WorkSetup.Build` 不会校验任何外部媒体工具。
   - `--no-media` 只调用 `VideoInfo.FetchAsync` 与 `CliSupport` 字幕/弹幕门面，跳过 `DownloadPipeline`；仍按 `--pages`（默认页/多页）选页并复用现有字幕/弹幕循环。
   - 输出基名沿用 `CliCommon.BaseMediaPath`（空 `savedPaths` 回退到标题；多选中页为 `<标题> - P<n>`），字幕文件名由 `CliCommon.SubtitleOutputPath` 生成 `<基名>.<lan>.<srt|vtt|txt>`；弹幕为 `<基名>.danmaku.xml|ass`。
   - `DownloadResultDto` 保持 `schema_version=1`；`media_files=[]`，`subtitle_files`/`danmaku_files` 列出产物；人类模式仍按行打印文件路径。

2. **元数据补充（仅新增字段）**
   - `CliSupport.SubtitleTrackInfo` 追加可选参数 `AiStatus`/`AiType`（默认 0，兼容旧 9 参数构造）；`ToTrackInfo(PlayerSubtitleRef)` 透传 `PlayerV2` 已解析的 `ai_status`/`ai_type`；APP/view 回退清单无该元数据时为 0。
   - `ResolveResultDto`：`resource` 增加 `bvid/aid/ep_id`；`pages[]` 与 `resource.pages[]` 增加 `bvid`；`subtitles[]` 增加 `ai_status/ai_type`。`DownloadResultDto` 增加 `bvid/aid/ep_id/owner_name/owner_mid`（取首个选中分 P，owner 缺失回退首分 P）。
   - `channel` 当前 vendored `VInfo/Page` 未暴露（需要新增 Core 字段或额外接口请求），本版本不臆造该字段；其余字段均来自现有 `Page`/`VInfo`/`PlayerSubtitleRef`。
   - 所有既有字段名、含义与 `schema_version=1` 不变；新增字段为纯增量，既有调用方的旧解析不受影响。

3. **验证**
   - 单测覆盖：`--no-media` 参数校验/冲突（退出码 2 且不创建输出目录）、`BuildPrefetchRequest` 清除外部工具依赖、字幕/弹幕基名与文件名规则、AI 元数据映射、更新后的 JSON 字段契约（含 `media_files=[]` 形状）、只读/Cookie 既有测试回归。
   - 真机冒烟（最终自包含单文件）：`--no-media --danmaku d` 使用伪造 ffmpeg/aria2c 路径确认未被调用，`--no-media --subtitle zh-CN` 错误路径退出码 5；结果与 SHA256 记录在 `docs/RELEASE.md`。

## 被拒绝的方案

- **复用媒体管道并设置 `Mux=None`**：`DownloadPipeline` 仍校验/下载媒体轨并可能写 `.download` 分片，且 `--mux` 依赖仍进入 `WorkSetup`；无法保证不调用/不要求 FFmpeg。
- **在 `DownloadCommand` 内单独复制字幕/弹幕实现**：会与媒体后的字幕/弹幕导出分叉；实际复用同一预取配置与导出循环，只在媒体阶段短路。
- **强制添加 `channel` 字段**：现有 Core 无来源；加空字段会误导调用方，待 Core 暴露后再增量补充。

## 已知边界

- `--no-media` 面向视频/番剧/课程管道（需要 `VInfo`/`Page` 与字幕弹幕接口）；非视频资源（直播/专栏等）不支持，仍走原有 `WorkerDispatcher` 媒体路径。
- `ai_status`/`ai_type` 仅播放器接口路径有值；匿名/回退清单为 0。
- 一次选择多个分 P 时文件名用 `<标题> - P<n>`；单选一页（如 `--pages 2`）与媒体模式一致仍用 `<标题>`。
