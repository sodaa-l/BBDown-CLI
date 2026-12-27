# 决策 04. 内置随版本发布的 Agent skills（`skills list/get`）

> 日期：2026-12-27

## 背景

bbdown-cli 主要通过子进程被 AI Agent 调用，需要一份准确、稳定、与当前二进制版本一致的使用指南（`--json` 契约、退出码、Cookie 只读、`--no-media`、精确选流等）。参考 `agent-browser` 的做法：仓库维护 skill 文档，构建时嵌入二进制，并提供 `skills list/get` 子命令按需输出；这样外部调用方拿到单个可执行文件时也能获取与安装版本匹配的指南，避免文档漂移。

## 方案

1. **源文件与嵌入**
   - `skill-data/core/SKILL.md` 为主指南（核心规则、最短工作流、常见坑、参考文档路由与安全边界），`skill-data/core/references/` 放 `commands.md`、`json-contract.md`、`workflows.md` 三份按需加载的参考。
   - `BbdownCli.csproj` 用 `EmbeddedResource` 以固定 `LogicalName`（`BbdownCli.SkillData.core.SKILL.md`、`BbdownCli.SkillData.core.references.%(Filename)%(Extension)`）打包，单文件/框架依赖/AOT 发布均随程序携带，无外部文件依赖。

2. **CLI 接口**
   - `bbdown-cli skills list`：列出内置 skill 及摘要（当前仅 `core`）。
   - `bbdown-cli skills get <skill> [--ref <name>]... [--full]`：默认输出主指南；`--ref` 只输出指定参考文档，可重复，接受名称、`references/<name>.md`、`<name>.md`（忽略大小写）；`--full` 输出主指南与全部参考（用 `---` 与资源注释分隔），不能与 `--ref` 同用。
   - 输出为 stdout 纯文本（Markdown），不访问网络、不需要 Cookie、不写任何文件；`--json` 以用法错误（退出码 2 / `usage`）拒绝；参数错误复用统一错误映射（带 `--json` 时错误按 JSONL 写 stderr）。
   - `HelpTexts` 增加 `skills` 主题；总帮助列出命令与「Agent 用法：先运行 `bbdown-cli skills get core`」提示。

3. **实现与校验**
   - `SkillCatalog` 从当前程序集读取嵌入资源、按资源名排序参考文档并解析 `--ref` 参数别名；`SkillsCommand` 做子命令与位置参数校验并写 stdout；`CliApp` 新增 `skills` 分派。
   - `ArgParser` 增加 `SkillsFlags`（`full`）与 `SkillsValues`（`ref`），`--ref` 支持重复（与 `--subtitle` 相同的多值路径）。
   - 单测覆盖：`skills list`、`skills get core`、`--ref` 别名与多参考、`--full`、缺失/未知/多余参数、`--full` 与 `--ref` 冲突、`--json` 拒绝与 JSON 错误契约；测试不依赖网络。

4. **文档同步规则**
   - 在 `DEVELOPMENT.md` 的架构、数据流与约定中记录：修改 CLI 命令、选项、JSON 契约或退出码时同步更新 `skill-data/core/`；`AGENTS.md` 增加同样的维护提示。
   - README 增加 `skills` 用法章节与目录说明。

## 被拒绝的方案

- **只放仓库内的静态 skill 文件**：在仓库内工作的 Agent 能看到，但拿到单文件可执行文件的外部调用方拿不到，且需要人工同步版本，容易漂移。
- **运行时从磁盘或网络读取指南**：依赖安装目录布局或网络，破坏单文件即拷即用、安装目录可只读与离线可用的约束。
- **为 `skills` 输出 JSON 或反射序列化**：纯文本本就是 Agent 可直接阅读的格式，没有必要增加 DTO 或触碰 JSON 源生成/AOT 契约。
- **照搬 `agent-browser` 的 `.claude-plugin`、市场清单与大量专项 skill**：当前命令面小，先用一个 `core` 与三份参考覆盖主要场景，后续按需扩展。
- **仓库内再放 `skills/<name>/SKILL.md` 薄入口**：本期只做 CLI 内置子命令；如后续需要 `npx skills add` 式发现入口，可再按薄 stub 方案追加。

## 已知边界

- 当前只内置 `core` 一个 skill；新增 skill 需在 `skill-data/<name>/` 添加资源、在 `SkillCatalog` 注册并在 csproj 中添加 `EmbeddedResource`。
- `skills` 不支持 `--json`；调用方直接读取 stdout Markdown 文本。
- 指南内容需随 CLI 行为人工维护，测试只校验资源存在/路由/用法契约，不能自动证明文档描述与实现完全一致；因此维护同步与 review 是必要环节。
