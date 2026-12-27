# 决策 02. 独立发布、显式路径登录辅助与宿主加固

> 日期：2026-12-27

## 背景

v0.1.0 已具备 resolve/download 精确选流与 JSON 契约，但距「像 yt-dlp 一样独立使用并发布」仍有差距：缺少可复制的独立产物与构建/安装脚本、CI、人类模式进度、常用选项、登录辅助，以及参数校验副作用与临时文件清理的收口；本机无 MSVC，NativeAOT 无法本地验证。

## 方案

1. **发布双路径，默认不依赖 MSVC**
   - 默认发布：`PublishAot=false` + `PublishSingleFile=true` + 自包含单文件（win-x64 约 40 MB），`scripts/build-release.ps1` 负责输出到 `artifacts/<rid>/`、生成 `SHA256SUMS.txt` 与可选 zip。
   - NativeAOT：保留 `BbdownCli.csproj` 的 `PublishAot=true`、`InvariantGlobalization=true` 与 JSON 源生成；脚本 `-Aot` 在缺少 MSVC 时给出明确失败提示；CI 设可选 AOT 任务（允许失败）。
   - 安装：`scripts/install.ps1` 只复制可执行文件到本地目录，不修改 PATH；安装目录可只读。不建 GitHub fork，CI 只上传 artifact 不自动发布 Release。

2. **`login` 子命令必须显式输出路径**
   - `login --out <cookie-file> [--qr-out <png>]` 调用 `BBDown.Core.Auth.Login.WebCredentialAsync`（返回 Cookie，不写磁盘），宿主自行原子写 `--out`；`--qr-out` 只在显式指定时写 PNG，否则仅在 stderr 打印 ASCII 二维码，绝不写当前目录 `qrcode.png` 或程序目录 `BBDown.data`。
   - 登录结果 JSON（`schema_version=1`）只含 `command/channel/cookie_file`，不含 Cookie 值；二维码过期/取消返回 `3 auth_required`。
   - 通过可注入的 `WebLoginDelegate` 使单测无需网络即可验证显式路径、脱敏、只读与写入失败清理。

3. **宿主可测试性与错误/副作用收口**
   - 抽取 `CliApp.RunAsync(args, stdout, stderr, stdin, ct)`，`Program` 仅负责 UTF-8 控制台与 Ctrl+C；测试可无网络覆盖帮助/版本、参数错误、JSON 错误契约、只读与 stdin 不误读。
   - `DownloadCommand` 先完成全部参数校验，再读取 Cookie、创建输出目录；非法参数不创建目录、不消费 stdin。
   - `--cookie-env` 空值视为未设置；`NormalizeCookie` 去除 BOM、`Cookie:` 前缀与重复分隔符；脱敏补充 `DedeUserID`。
   - 新增常用选项：`--user-agent`、`--retry`、`--quiet`、`--no-progress`、`--encoding-priority`、`--dfn-priority`、`--audio-quality`、`--file-pattern`、`--multi-file-pattern`、`--delay-per-page`、`--stop-on-error`、`--use-aria2c`、`--aria2c-path`、`--aria2c-args`、`--single-thread`、`--no-force-http`；短别名 `-j/-q/-o/-p/-h/-V`。
   - 人类模式增加约每秒一行进度样本（stderr）；`--json` 事件字段与历史契约不变。
   - 缺少依赖的错误信息追加 `--ffmpeg-path/--mp4box-path/--aria2c-path` 与 `--mux none` 提示，类别与退出码不变。

4. **临时文件与原子写**
   - 宿主 Cookie/二维码/字幕原子写（同目录临时文件 + rename，`finally` 清理）；弹幕 XML/ASS 由 `CliSupport` 同样原子写。
   - 下载成功后清理空的 `<output-dir>/<aid>` 与 `.covers`（只删空目录，不碰用户文件/续传分片）；外部后处理失败清理 `.out.mp4`；失败/取消仍保留 `.download` / `.aria2` 以支持续跑。

## 契约影响

- **向后兼容**：`resolve` / `download` 的 `schema_version=1` JSON 字段、JSONL 事件字段、退出码与只读安全契约均未改变；`--json` stdout 仍只有最终结果。
- **增量**：新增 `login` 子命令及其 `schema_version=1` 结果对象；新增可选参数与短别名；`--version` 版本号保持 `0.1.0`；缺少依赖时错误 `message` 追加提示（`category`/`exit_code` 不变）；人类模式 stderr 增加进度采样行（`--json` 不受影响）。
- 现有 `resolve --json` / `download --json` 调用方无需改动。

## 被拒绝的方案

- **直接调用 Core `Login.Web()`**：会把凭据写到程序目录 `BBDown.data` 并可能写当前目录 `qrcode.png`，违反只读与显式输出要求。
- **默认构建 NativeAOT**：本机与部分 CI 缺 MSVC，无法产出可验证产物；保留为可选路径，默认单文件自包含同样无需目标机运行时。
- **在 CLI 内维护完整交互式登录通道（TV/APP）**：本版本以 WEB Cookie 注入为主，TV/APP 凭据消费链路未补齐；先提供最小可用、可测的 WEB 扫码辅助。

## 已知边界

- NativeAOT 本地未实测（无 MSVC）；脚本与 CI 已就绪。
- `--mux none` 仍由 Core 保留裸轨在 `<output-dir>/<aid>/`，不产出 `media_files` 条目。
- `login` 仅支持 WEB 扫码。
