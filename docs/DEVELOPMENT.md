# bbdown-cli 开发说明

## 架构

```
bbdown-cli（独立仓库，MIT）
├── src/BbdownCli/                      自研薄宿主（本仓库代码）
│   ├── Program.cs                      入口、UTF-8 控制台、Ctrl+C 取消
│   ├── CliApp.cs                       可测试命令分发、帮助/版本、人类输出
│   ├── HelpTexts.cs                    总帮助/子命令帮助与版本号（取程序集版本）
│   ├── Args.cs                         手写参数解析（无 System.CommandLine 依赖）
│   ├── CliCommon.cs                    API/Cookie（file/env/stdin）/分 P/文件名/原子写/临时清理
│   ├── ResolveCommand.cs               resolve：元数据 + 每条流/字幕轨 JSON
│   ├── DownloadCommand.cs              download：精确选流 + 字幕/弹幕后处理编排
│   ├── LoginCommand.cs                 login：显式 --out 的 WEB 扫码登录辅助
│   ├── OutputHost.cs                   stdout 结果 / stderr 日志+进度+JSONL+错误 / 脱敏 / --quiet/--no-progress
│   ├── Errors.cs                       异常 → 稳定退出码 + 结构化错误
│   ├── Dtos.cs                         JSON DTO 与 System.Text.Json 源生成上下文
│   ├── SkillCatalog.cs                 嵌入的 Agent 指南资源加载与参考文档解析
│   └── SkillsCommand.cs                skills list/get：纯文本输出内置指南
├── skill-data/core/                    内置 Agent 指南源文件（SKILL.md + references/*.md，嵌入二进制）
├── third_party/bbdownnext/             vendored 上游（MIT，固定 commit 2903a59）
│   ├── LICENSE / UPSTREAM.md           许可与来源
│   └── BBDown.Core/                    上游 Core + 本地补丁
├── scripts/                            build-release.ps1（单文件/AOT/框架依赖）、install.ps1
├── .github/workflows/ci.yml            CI：构建测试 + 单文件 artifact + 可选 AOT（不发布）
├── tests/BbdownCli.Tests/              xunit.v3 单测
└── docs/                               DEVELOPMENT / RELEASE / decisions
```

依赖方向：`BbdownCli → BBDown.Core`；宿主不直接访问内部协议，只通过公开 API 与 `BBDown.Core.Cli.CliSupport` 门面。

### 为什么 vendored 而不是 fork/NuGet

- 精确选流、字幕轨元数据、可配置 ASS 等需要改 `BBDown.Core` 内部；本仓库只建独立仓库，不建 GitHub fork。
- 上游 `BBDownNext.Core` NuGet 的稳定入口不包含精确选流字段；vendored 快照让差异直接体现在本仓库当前代码与补丁清单中，便于审计与后续向 `KaiHuaDou/BBDownNext` 提通用 PR。
- 许可：BBDownNext 为 MIT，保留 `third_party/bbdownnext/LICENSE` 与 `UPSTREAM.md`；本仓库自身可独立分发。

## 核心数据流

### resolve

1. `WorkSetup.Build` + `VideoInfo.FetchAsync` 解析资源（BV/av/番剧 ep/ss/课程）得到 `VInfo`（标题、封面、分 P）与带 WBI 的 `AppConfig`。
2. 分 P 选择：`--pages` 为空时默认当前/首个分 P（`vInfo.Index` → URL `?p=N` → `1`）；`all` 展开全部。
3. 每页调用 `Parser.ExtractTracksAsync` 取 `ParsedResult`；
   - `--include-durl` 额外以 `fnval=1`（`PlayUrlRequest.ForceDurl`）取 DURL 响应。
4. 每页调用 `CliSupport.ListSubtitleTracksAsync`：
   - `x/player/wbi/v2`（`PlayerV2.ReadSubtitles`）保留 `id/lan/lan_doc/is_lock/author_mid/type/id_str/ai_*`（补丁后的 `PlayerSubtitleRef`）。
   - 匿名或播放器无清单时回退 `SubUtil.GetSubtitlesAsync` 的 APP/WBI/view 候选链。
5. DTO 映射：稳定 `format_id` 等。

### download

1. 参数校验（含 `--no-media` 组合/冲突校验）→ `DownloadRequest`（`IgnoreCredentialFile=true`、`WorkDir=outputDir`、`Content` 仅音视频/元数据，字幕与弹幕不经 Core 的产物管线）。全部校验通过后才读取 Cookie 并创建输出目录。
2. 视频管道：先以 `Mux=None` 预取 `VideoInfo.FetchAsync`（用于默认分 P、WBI 配置与字幕/弹幕预取配置），再用正式 `Mux` 调用 `DownloadPipeline.RunAsync`；`PipelineSink` 收集 `VInfo` 与保存路径。
   - `--no-media`：`DownloadCommand.BuildPrefetchRequest(baseReq, noMedia:true)` 额外清空 `FFmpegPath/Mp4boxPath/Aria2cPath/Aria2cArgs/UseAria2c` 与 `Content`，只调用 `VideoInfo.FetchAsync` 与 `CliSupport` 的字幕/弹幕门面，**不进入 `DownloadPipeline`、不校验/不调用外部媒体工具**；之后复用同一字幕/弹幕导出循环，`media_files=[]`。
3. Core 内按 `VideoFormatId`/`AudioFormatId` 在排序后的轨道列表精确查 `FormatID`（`TrackSelect.ResolveSelectedIndex`）；空表示沿用上游优先级排序取第 0 条。
4. DURL：`DownloadRequest.DurlFormatId` → `PageDownload` 以 `forceDurl=true, qn=<durl_qn>` 调 `Parser.ExtractTracksAsync` → `FlvTrackReader` 产出 `durl_<qn>` → `FlvDownload.PrepareAsync` 校验 FormatID。
5. 媒体成功后（或 `--no-media` 直接），宿主按同一批选中分 P 做字幕/弹幕：
   - 字幕：匹配 `id/id_str/lan/lan_doc/all` → `CliSupport.FetchSubtitleTextAsync` 拉 JSON → 宿主转换为 srt/vtt/txt → 写 `<基名>.<lan>.<ext>`（`CliCommon.SubtitleOutputPath` 净化语言段；不覆盖已有文件，`_1` 避让）。基名：单页/单选中页为标题，多选中页为 `<标题> - P<n>`（`CliCommon.BaseMediaPath`）。
   - 弹幕：`CliSupport.DownloadDanmakuAsync`：`d` GET `comment.bilibili.com/{cid}.xml`，`D` 走 `DanmakuFetcher`（APP gRPC 360s 分段）；XML/ASS 写出，ASS 可配 1920×1080/字体/字号/跳过 0 与 7–15 模式。
   - `--no-media` 不匹配字幕时仍以退出码 5（`subtitle_not_found`）结束；成功/失败都只清理空临时目录。
6. 结构化结果写 stdout（`schema_version=1`；补充 `bvid/aid/ep_id`，`download` 另补 `owner_name/owner_mid`；字幕轨补 `ai_status/ai_type`）；日志/JSONL 进度/错误写 stderr。

### skills

1. `bbdown-cli skills list`：列出内置 skill（当前 `core`）。
2. `bbdown-cli skills get core [--ref <name>]... [--full]`：从程序集嵌入资源读取 `skill-data/core/SKILL.md` 与 `references/*.md`，纯文本写 stdout。
   - `--ref` 可重复，接受名称、`references/<name>.md`、`<name>.md`（忽略大小写）；`--full` 输出主指南与全部参考，不能与 `--ref` 同用。
   - 不访问网络、不读取 Cookie、不写文件；`--json` 以用法错误（退出码 2）拒绝；参数错误复用统一错误映射。
3. `BbdownCli.csproj` 以固定 `LogicalName` 嵌入 `skill-data/core/**`（`BbdownCli.SkillData.core.*`），`SkillCatalog` 按资源名加载并按名称排序参考文档，`SkillsCommand` 负责参数校验与输出。

## 对 vendored Core 的补丁清单

| 文件 | 变更 |
|---|---|
| `Entity/Entity.cs` | `Video/Audio` 增加 `FormatID`、`BackupUrls` 与 HDR/杜比/Hi-Res/宽高等元数据字段 |
| `Util/TrackFormatId.cs` | 新增稳定 FormatID 生成/解析（`v/a/durl` 规则） |
| `PlayUrl/TrackFactory.cs` | 保留 `backup_url`、宽高/帧率、HDR/杜比标记；生成 FormatID；更健壮地读取 JSON 字段 |
| `PlayUrl/DashTrackReader.cs` | 去掉仅非 TV 才写 `Res/Fps` 的覆盖逻辑（改由 TrackFactory 安全填充） |
| `PlayUrl/FlvTrackReader.cs`、`AppTrackReader.cs` | 补 `FormatID`/`BackupUrls` 与音轨标记 |
| `PlayUrl/PlayUrlRequest.cs`、`PlayUrlClient.cs`、`Parser.cs` | `ForceDurl`（`fnval=1`）与显式 `qn` 支持；`ExtractTracksAsync` 增加可选 `forceDurl` 参数 |
| `Download/DownloadRequest.cs` | 增加 `VideoFormatId`、`AudioFormatId`、`DurlFormatId`、`IgnoreCredentialFile` |
| `Pipeline/WorkSetup.cs`、`VideoInfo.cs` | `IgnoreCredentialFile` 时不读 `BBDown.data`、不自动续期 Cookie |
| `Media/TrackSelect.cs`、`DashDownload.cs`、`FlvDownload.cs` | 精确按 FormatID 选轨；DURL 校验；仅未指定精确 ID 时才走交互选轨 |
| `Media/PageDownload.cs` | DURL 请求时向 `ExtractTracksAsync` 传递 `durlQn`/`forceDurl` |
| `Entity/PlayerSubtitleRef.cs`、`Media/PlayerV2.cs` | 字幕轨道保留完整元数据字段（含 `ai_status` / `ai_type`） |
| `Util/DanmakuUtil.cs` | 新增可配置 `SaveAsAssAsync(width,height,font,fontSize,skipAdvancedModes)`；`DanmakuItem.RawMode`；跳过 0/7–15 模式 |
| `Cli/CliSupport.cs` | 新增 CLI 门面：分 P 选择、轨道解析、字幕列表/转换（SRT/VTT/TXT）、弹幕下载与 ASS 参数；弹幕原子写；`SubtitleTrackInfo` 透传 `AiStatus`/`AiType`（可选参数默认 0，保持旧构造兼容） |
| `Media/DashDownload.cs` | 外部后处理失败/超时后清理 `.out.mp4` 临时产物 |

> 补丁同步上游时：以 `UPSTREAM.md` 中 commit 为基线，只保留本表改动；优先把通用项（FormatID/精确选流/字幕元数据）整理为上游 PR。

## 约定与已知坑

- **输出通道**：`--json` 时 stdout 只能通过 `OutputHost.WriteStdoutJson/WriteStdoutLine` 写最终结果；Core 的 `MessageBus`/`ProgressBus` 全部在 `OutputHost` 中定向到 stderr。不要直接 `Console.WriteLine` 写业务内容（`Program` 的 help/version 除外）。
- **JSON AOT**：`CliJsonContext` 为源生成上下文；`CliJson.Options` 复制上下文 options 并设置 `JavaScriptEncoder.UnsafeRelaxedJsonEscaping`（中文不转义）。不要改成匿名类型或反射序列化。
- **只读安全**：CLI 必须设置 `IgnoreCredentialFile=true`；不要在 Core 调用 `Login.*`、开启 `SaveArchivesToFile`/`Debug`；否则会写程序目录。Cookie 来源只允许 file/env/stdin/`BBDOWN_COOKIE`。
- **Core 进程级状态**：`Config.DebugLog`、`AppEnv.Cancel` 为进程级；宿主按单任务进程使用，不并发多任务于同一进程。
- **重复预取**：download 先 `VideoInfo.FetchAsync` 预取一次，`DownloadPipeline` 内部会再取一次（用于 nav/WBI 与分 P/字幕配置）。不要为了省一次请求删掉预取，除非同时改造 Core 暴露 `FetchResult`/分 P。
- **默认分 P**：与上游 BBDownNext 默认全部不同，本 CLI 默认「当前/首个分 P」；`--pages all` 才全量。修改默认行为需更新 README 与测试。
- **字幕/弹幕与媒体解耦**：Core 的 `DownloadContent.Subtitle/Danmaku` 在宿主中不启用，避免与宿主自己的精确选轨/格式导出重复写盘；混流内嵌字幕暂不支持。
- **DURL**：`ForceDurl` 仅 web（`fnval=1`）；单响应只给一个 qn；`FlvDownload` 会拒绝在 DURL 响应上使用视频/音频 format ID。
- **错误分类**：`Errors.cs` 用异常类型 + `code=`/关键字映射；新增 Core 错误文案时同步更新分类并加测试。缺少依赖的提示文案变更不得改变类别/退出码。
- **参数校验顺序**：`download` 必须在读取 Cookie、创建 `--output-dir` 之前完成全部参数校验，保证非法调用零副作用且不误读 stdin；新增参数校验保持在 `LoadCookie` 之前。
- **`--no-media`**：必须至少指定 `--subtitle` 或 `--danmaku d|D`；与 `--video-format/--audio-format/--durl-format/--video-only/--audio-only` 互斥（均退出码 2）；始终走 `BuildPrefetchRequest(..., noMedia:true)`，不要调用 `DownloadPipeline`/`WorkSetup.Build(baseReq)`（后者会校验 ffmpeg/aria2c）；字幕/弹幕命名与媒体模式共用 `CliCommon.BaseMediaPath` 与 `SubtitleOutputPath`。
- **元数据增量**：JSON 新增字段只能追加/可选，不得改已有字段名或含义，`schema_version` 保持 1；`bvid` 由 `Page.Bvid` 派生，`ai_status/ai_type` 来自 `PlayerSubtitleRef`（回退来源为 0）；`channel` 当前 Core 未暴露，不臆造。
- **登录只读**：`login` 必须显式 `--out`，只写显式 `--out`/`--qr-out` 路径；不要调用 `Login.Web()`/`CredentialStore.Save*`（会写程序目录 `BBDown.data` 或 cwd `qrcode.png`）。登录失败/取消时清理本次写出的 `--qr-out` 图片，不留下半截凭据或二维码残留。单测通过 `WebLoginDelegate` 注入假登录，覆盖只读/脱敏/过期/IO 失败/清理。
- **原子写与临时清理**：宿主写 Cookie/二维码/字幕用 `CliCommon.WriteTextFileAtomicAsync`，`securePermissions:true` 时在 Unix 设为 `0600`、在 Windows 改为受保护 DACL（仅当前用户）；弹幕在 `CliSupport.WriteAtomicAsync`；下载成功清理空的 `<aid>`/`.covers` 但不删非空续传目录；失败保留 `.download`/`.aria2` 供续跑。
- **版本号**：`BbdownCli.csproj` 的 `<Version>` 是唯一来源，`HelpTexts.Version` 读取程序集版本；测试断言版本格式与当前 `0.1.0`。
- **内置 skills**：指南源文件在 `skill-data/core/`，通过 csproj `EmbeddedResource` 打入二进制；改动 CLI 命令、选项、JSON 契约或退出码时必须同步更新 `skill-data/core/SKILL.md` 与对应 `references/*.md`。`skills` 输出纯文本、不支持 `--json`，且不得访问网络/Cookie/写文件；新增资源需同步 `SkillCatalog` 与测试。
- **发布脚本**：默认 `PublishAot=false + PublishSingleFile=true + self-contained`；`-Aot` 需要 MSVC；脚本只清理 `artifacts/` 内旧输出；`artifacts/` 已在 `.gitignore`。
- **工具链**：本机验证用 `D:\agent-envs\dotnet-sdk\dotnet.exe`（11.0.101）；NativeAOT 需要 MSVC C++ 生成工具（本机缺失，AOT 尝试已在 `docs/RELEASE.md` 记录）。测试运行器为 Microsoft.Testing.Platform（`dotnet test --project …`）。xunit.v3 4.0 的并行配置改用 `ParallelizationAttribute` 或避免跨类共享进程级总线；当前测试不并行依赖总线。

## 验证命令

```bash
dotnet build src/BbdownCli/BbdownCli.csproj
dotnet test --project tests/BbdownCli.Tests/BbdownCli.Tests.csproj
# 独立发布（默认自包含单文件，无 MSVC 可用）
pwsh scripts/build-release.ps1 -Runtime win-x64 -Zip
# 有 MSVC 时 AOT：
pwsh scripts/build-release.ps1 -Runtime win-x64 -Aot
# 框架依赖（仅调试）
pwsh scripts/build-release.ps1 -Runtime win-x64 -FrameworkDependent
```

实机冒烟结果与校验和见 [`RELEASE.md`](RELEASE.md)。

## 决策索引

| 编号 | 主题 | 文档 |
|---:|---|---|
| 01 | 独立仓库 vendored BBDownNext.Core + 自研薄 CLI 宿主 | [01-vendored-core-and-thin-host.md](decisions/01-vendored-core-and-thin-host.md) |
| 02 | 独立发布、显式路径登录辅助与宿主加固 | [02-standalone-release-login-and-host-hardening.md](decisions/02-standalone-release-login-and-host-hardening.md) |
| 03 | `--no-media` 仅字幕/弹幕导出与向后兼容元数据补充 | [03-no-media-export-and-metadata.md](decisions/03-no-media-export-and-metadata.md) |
| 04 | 内置随版本发布的 Agent skills（`skills list/get`） | [04-embedded-agent-skills.md](decisions/04-embedded-agent-skills.md) |
