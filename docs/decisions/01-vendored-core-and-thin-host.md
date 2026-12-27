# 决策 01. 独立仓库 vendored BBDownNext.Core + 自研薄 CLI 宿主

> 日期：2026-12-27

## 背景

需要交付一个独立仓库、可独立分发、通过子进程无头调用的 B 站下载 CLI，同时满足：精确选流/逐 P 解析、字幕轨道精确选择与多格式导出、弹幕 XML/ASS（可调）、纯净 JSON/JSONL 输出、结构化退出码、只读安装目录与 Cookie 安全注入。经三方案对比（纯 Go 抽离 / BBDownNext / downkyicore），选择基于 BBDownNext 的 Core。

## 方案

1. **只建独立仓库**：不建 GitHub fork；将 `KaiHuaDou/BBDownNext` 的 `BBDown.Core` 以固定 commit `2903a59f57c47c3b440aa675e662773f60513974` vendored 到 `third_party/bbdownnext/`（保留 MIT LICENSE 与 `UPSTREAM.md`），本地补丁包含在本仓库当前快照与 `docs/DEVELOPMENT.md` 的补丁清单中。
2. **自研薄 CLI 宿主**（`src/BbdownCli`）：不基于上游 CLI/System.CommandLine 的 stdout 渲染，而是直接嵌入 `BBDown.Core`，通过 `MessageBus`/`ProgressBus` 把日志与进度 JSONL 定向到 stderr；stdout 只写最终结果 JSON。
3. **补丁面尽量小且可上游化**：
   - 稳定 `FormatID` = `v/a<id>_<codec>_<bandwidth_kbps>` 与 `durl_<qn>`，保留 `backup_url`、宽高/帧率、HDR/杜比/Hi-Res 元数据；
   - `DownloadRequest.VideoFormatId/AudioFormatId/DurlFormatId` 精确选流；`ForceDurl`（`fnval=1`）与显式 `qn` 支持 DURL；
   - `PlayerSubtitleRef` 保留完整字幕元数据；`CliSupport` 门面负责分 P 选择、字幕列表与 SRT/VTT/TXT 转换、弹幕下载与可配置 ASS（新增跳过 0/7–15 模式）；
   - `IgnoreCredentialFile`：CLI 不读/写 `BBDown.data`、不自动续期 Cookie，只使用显式注入的凭据。
4. **媒体与字幕/弹幕解耦**：媒体下载走 `DownloadPipeline`；字幕/弹幕由宿主调用 `CliSupport` 在媒体成功后写出，避免与 Core 的默认内容集（v2.3.1 起默认含 AI 字幕 `S`）和粗粒度开关耦合。
5. **稳定接口契约**：`--json` stdout 单 JSON 文档（`schema_version=1`）；stderr JSONL 的 `log`/`progress`/`error`；退出码 `0/2/3/4/5/6/8/9/10/130`；凭据经 `--cookie-file/--cookie-env/--cookie-stdin` 或 `BBDOWN_COOKIE` 注入并脱敏。

## 被拒绝的方案

- **抽离既有 `internal/bilibili` 为 Go CLI**：精确选流现成，但协议/风控需长期自维护，且缺 protobuf 弹幕、互动/多 API 等，双技术栈之外没有明显收益。
- **downkyicore 封装**：Core 只有协议/模型，下载编排 91 个文件在 Avalonia Desktop 工程；流模型无 bandwidth；Newtonsoft 反射阻塞 AOT/裁剪；上游重构与发布频率高。
- **GitHub fork**：本仓库不保留 fork；若将来向 `KaiHuaDou/BBDownNext` 提交通用补丁，再基于该 commit 建临时 fork PR。

## 已知边界

- 默认分 P 改为当前/首个（上游默认全部），避免 Agent 一次 resolve 触发 N 次 playurl；`--pages all` 显式全量。
- 一次 `download` 的格式 ID 对所选分 P 统一；多 P 逐页不同格式需按页多次调用。
- 不做登录子命令；扫码登录由调用方完成。直播/专栏等非视频链路仅透传 `WorkerDispatcher`，未补齐细项参数/测试。
- 本机无 MSVC C++ 生成工具，AOT 链接发布未本地实测；框架依赖 Release 已冒烟通过，AOT 配置与源生成保留。
