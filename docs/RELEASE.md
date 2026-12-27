# 发布与独立使用验证（v0.1.0）

> 记录时间：2026-12-27；环境：Windows 11 x64，.NET SDK 11.0.101（`D:\agent-envs\dotnet-sdk\dotnet.exe`），无 MSVC C++ 生成工具。

## 发布形态

| 模式 | 命令 | 说明 |
|---|---|---|
| **自包含单文件（默认/已验证）** | `pwsh scripts/build-release.ps1 -Runtime win-x64 -Zip` | `PublishAot=false` + `PublishSingleFile=true` + `--self-contained true`；无需目标机安装 .NET，不需要 MSVC |
| NativeAOT（可选） | `pwsh scripts/build-release.ps1 -Runtime win-x64 -Aot` | 保留 `PublishAot=true` 与 JSON 源生成；Windows 需要 VS / Build Tools 的 Desktop development with C++（MSVC） |
| 框架依赖（仅调试） | `pwsh scripts/build-release.ps1 -Runtime win-x64 -FrameworkDependent` | 需要目标机 .NET 运行时与同目录依赖文件 |

本机构建默认单文件成功，产物：

- `artifacts/win-x64/bbdown-cli.exe`（约 39.74 MB）
- `artifacts/win-x64/SHA256SUMS.txt`
- `artifacts/bbdown-cli-0.1.0-win-x64.zip`（约 34.32 MB，含可执行文件与 SHA256SUMS.txt）
- exe SHA256：`e4eb16cb8c6e4e73d7089548a390f1f667ded7a2360cf26d205dc7e433f47543`
- zip SHA256：`aea4b6a069299fb6eaa860be726836af827bb4ec6ba33dc27efa984cee63607b`
- 版本：`bbdown-cli 0.1.0`
- GitHub Release：<https://github.com/sodaa-l/BBDown-CLI/releases/tag/v0.1.0>（tag `v0.1.0`；资产含 exe、zip、`SHA256SUMS.txt`、`bbdown-cli-0.1.0-win-x64.zip.sha256`）

`artifacts/` 已在 `.gitignore` 中，不进入提交。

### NativeAOT 本机尝试结果

执行 `pwsh scripts/build-release.ps1 -Runtime win-x64 -Aot -OutputDir artifacts/aot-attempt` 在链接阶段前失败：

```
vswhere.exe failed to locate Visual Studio with Microsoft.VisualStudio.Component.VC.Tools.x86.x64.
Ensure you have all the required prerequisites ... Desktop Development for C++ workload in Visual Studio.
```

脚本已给出中文提示（缺少 MSVC 时去掉 `-Aot` 使用默认自包含单文件）。仓库保留 `PublishAot=true`、AOT 兼容源生成配置与 CI 可选 AOT 任务，待在带 MSVC 的机器/CI 验证。

## 安装

```powershell
# Scoop（自建公开 bucket，已实测安装）
scoop bucket add sodaa-l https://github.com/sodaa-l/scoop-bucket
scoop install bbdown-cli

# WinGet（PR 审核合并后可用）
winget install --id sodaa-l.BBDown-CLI -e --source winget

# 可选：复制到 %LOCALAPPDATA%\Programs\bbdown-cli（不改 PATH、不写配置）
pwsh scripts/install.ps1

# 或手动复制
Copy-Item artifacts/win-x64/bbdown-cli.exe D:\bin\bbdown-cli.exe
D:\bin\bbdown-cli.exe --version
```

- Scoop bucket：<https://github.com/sodaa-l/scoop-bucket>（`bucket/bbdown-cli.json`，0.1.0 安装冒烟通过 `bbdown-cli --version` → `bbdown-cli 0.1.0`）
- WinGet manifest：PackageIdentifier `sodaa-l.BBDown-CLI`，已通过本地 `winget validate`，PR <https://github.com/microsoft/winget-pkgs/pull/518955> 待审核合并。
- 安装目录可只读：程序不会读取或写入安装目录中的 `BBDown.data`、`BBDown.config`、`BBDown.archives`、`qrcode.png`。

## 实机冒烟记录（artifacts/win-x64/bbdown-cli.exe，v0.1.0）

| 项目 | 命令（要点） | 结果 |
|---|---|---|
| 版本 | `bbdown-cli.exe --version` | 退出 0；`bbdown-cli 0.1.0` |
| 内置 skills | `bbdown-cli.exe skills list`、`bbdown-cli.exe skills get core --ref json-contract` | 退出 0；列出 `core`；输出嵌入的 JSON 契约指南 |
| 解析 JSON + 元数据补充 | `bbdown-cli.exe resolve BV1xx411c7Xg --json --quiet` | 退出 0；`schema_version=1`；`resource.bvid=BV1xx411c7Xg`、`aid=271`、`ep_id=""`、`owner_name/owner_mid` 存在；`pages[0].bvid=BV1xx411c7Xg` |
| 媒体下载 + FFmpeg 混流 | `bbdown-cli.exe download BV1xx411c7Xg --video-format v16_avc_45 --audio-format a30216_m4a_67 --output-dir <tmp>/out --ffmpeg-path D:/scoop/shims/ffmpeg.exe --json --quiet`（FFmpeg 8.1.1） | 退出 0；stdout 单个 JSON：`schema_version=1`、`media_files=[…/弹幕测试专用.mp4]`、`subtitle_files=[]`、`danmaku_files=[]`；产物 `17,452,634 bytes`，`ffprobe` 校验为 H.264 `480x360` 视频 + AAC 音频、时长 `1213.706372s`；输出目录只留下 MP4，无临时目录/分片残留 |
| `--no-media` 仅弹幕 d + 不触发工具 | `bbdown-cli.exe download BV1xx411c7Xg --no-media --danmaku d --danmaku-format xml,ass --output-dir <tmp>/sample --mux mpeg4 --ffmpeg-path Z:/missing/ffmpeg.exe --use-aria2c --aria2c-path Z:/missing/aria2c.exe --json --quiet`（外部工具路径不存在） | 退出 0；stdout 单个 JSON：`schema_version=1`、`media_files=[]`、`subtitle_files=[]`、`danmaku_files=[….danmaku.xml, ….danmaku.ass]`；产物 `xml 376,058 bytes`、`ass 178,400 bytes`；不存在的 ffmpeg/aria2c 未被校验或调用 |
| `--no-media` 仅弹幕 D | `bbdown-cli.exe download BV1xx411c7Xg --no-media --danmaku D --danmaku-format xml --output-dir <tmp>/full --mux mpeg4 --ffmpeg-path Z:/missing/ffmpeg.exe --use-aria2c --aria2c-path Z:/missing/aria2c.exe --json --quiet` | 退出 0；`media_files=[]`、`danmaku_files=[弹幕测试专用.danmaku.xml]`（8,560,398 bytes，APP 分段全量）；外部工具路径不存在也不影响 |
| `--no-media` 字幕错误路径 | `bbdown-cli.exe download BV1xx411c7Xg --no-media --subtitle zh-CN --output-dir <tmp>/sub --json --quiet` | 退出 5；stdout 为空；stderr 单个 JSON 错误 `category=subtitle_not_found`（该视频无字幕轨） |
| `--no-media` 缺少输出类型 | `bbdown-cli.exe download BV1xx411c7Xg --no-media --json` | 退出 2；stderr 单个 JSON 错误 `category=usage`，提示至少指定 `--subtitle` 或 `--danmaku d\|D` |
| 独立产物登录校验 | `bbdown-cli.exe login --json` | 退出 2；stderr 单个 JSON 错误（`usage`，提示必须显式 `--out`）；未创建任何凭据/二维码文件 |

（`resolve` 输出中的 `owner_name` 为真实 UP 主名，此处不转录。）

测试命令：`dotnet test --project tests/BbdownCli.Tests/BbdownCli.Tests.csproj` → **131 passed / 0 failed**（含 `skills list/get/--ref/--full` 与嵌入式指南资源校验、`--danmaku D` 全量模式映射、`--durl-qn` 正整数校验、登录失败清理二维码、Cookie/二维码 Windows/Linux 权限收紧，以及 `--no-media` 冲突/缺参校验、外部工具依赖清理、字幕/弹幕基名与命名、`ai_status`/`ai_type`、JSON 契约，以及 Cookie/只读/原子写/临时清理/登录既有回归）。

## CI

`.github/workflows/ci.yml` 包含：

1. `test`：Ubuntu / Windows 上 restore、Release build、`dotnet test --project …`；
2. `publish-single-file`：Windows 上调用 `scripts/build-release.ps1 -Runtime win-x64 -Zip`，冒烟 `--version`、`skills list`、`skills get core --ref json-contract` 并上传构建产物（**不创建 GitHub Release**）；
3. `publish-aot`：可选 NativeAOT 构建并执行同样的版本/内置 skills 冒烟后上传产物，允许失败（`continue-on-error: true`），不自动发布。

仓库不建 GitHub fork；发布流程只构建并在 CI 保存 artifact，手动打标签/发布由维护者在确认产物后执行。
