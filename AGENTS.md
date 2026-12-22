# AGENTS.md

给在本仓库工作的 AI 编程助手（Claude Code、Codex 等）的约定。面向用户的说明见 [README.md](README.md)。

## 项目概况

- Windows 桌面北京时间浮窗，C# WinForms，目标框架 `net8.0-windows`。
- 主要逻辑在 `ClockForm.cs`（窗口、置顶、全屏检测、设置菜单），入口在 `Program.cs`，设置读写在 `OverlaySettings.cs`，开机启动在 `StartupManager.cs`。
- 程序没有托盘图标。再次运行 exe 时，第二个进程找到已有浮窗窗口，交出前台权限并发送 `OpenSettingsMenuMessage`，由已有进程弹出设置菜单；鼠标穿透或隐藏浮窗时这是唯一的菜单入口，改动窗口标题、窗口生命周期或启动流程时要保证它可用。
- 不依赖窗口句柄的纯计算放在 `OverlayGeometry.cs`：按 DPI 计算窗口尺寸、字号和行距（`LayoutForDpi`），选择显示器（`SelectDisplay`），在相对边距和绝对坐标之间换算并保证整个窗口可见，以及旧版位置迁移。尺寸始终从 96 DPI 的逻辑常量换算，不要基于已缩放的值再缩放。
- 回归测试在 `tests/BeijingTimeOverlay.Tests/Program.cs`（控制台程序，无测试框架）。修改 `OverlayGeometry.cs`、字号或排版常量、显示器选择或位置保存逻辑时，同步更新或新增对应断言，并确保测试通过；新的纯计算逻辑优先放进 `OverlayGeometry.cs`，方便在不创建窗口的情况下测试。
- 属性测试在 `tests/BeijingTimeOverlay.Tests/Properties.cs`，随基础回归和 CI 一起运行：用随机输入（种子固定）或穷举检查“对任何输入都成立”的规则，覆盖位置与缩放、选屏、悬停、诊断日志、时区、开机启动和设置文件。修复这些逻辑的 bug 时，优先补一条属性，并临时撤掉修复确认测试会失败。失败信息会给出 `--seed`，可单独重放；加 `--cases 30000` 和不同的 `--seed` 可扩大搜索，`--properties-only` 只跑属性测试。
- 已知但尚未修复的反例在 `Counterexamples.cs`，用 `-- --counterexamples` 复现，不参与 CI；修复后把对应场景移进 `Properties.cs`。
- 大量使用 Win32 互操作（`SetWindowPos`、任务栏 owner、`SetWinEventHook` 等）。改动置顶或窗口生命周期时，注意句柄重建（例如切换鼠标穿透会触发 `RecreateHandle`）和 WinForms 自己对原生 owner 的修改。

## 构建与验证

- Windows：`dotnet build .\北京时间浮窗.csproj -c Release`
- 非 Windows 环境只能编译、不能运行：`dotnet build 北京时间浮窗.csproj -c Release -p:EnableWindowsTargeting=true -p:TreatWarningsAsErrors=true`
- 自动化回归项目在 `tests/BeijingTimeOverlay.Tests`：运行 `dotnet run --project .\tests\BeijingTimeOverlay.Tests -c Release` 检查缩放、日期排版和位置计算；加 `-- --live-ui` 可在独立非输入桌面检查当前激活屏幕的 DPI 与窗口生命周期，不改变显示模式或用户设置。
- 本地部署：`发布到本地.cmd`（调用 `tools/publish-local.ps1`）运行回归测试，把依赖框架的单文件 exe 发布到被 git 忽略的 `发布\`，结束旧进程后启动新版本，并在已开启开机启动时把启动项指向它；程序首次运行时会自行默认开启开机启动。改完代码需要让用户用上新版本时运行它，不要手动复制构建产物。
- `.cmd` 脚本只写 ASCII 内容、CRLF 换行：中文 Windows 的 cmd 按 GBK 解析脚本，UTF-8 中文会让行解析错位，`chcp 65001` 补救不了。中文路径在运行时由 `%~dp0` 等展开得到；需要中文输出或复杂逻辑时写成带 BOM 的 `.ps1`，再由 ASCII 的 `.cmd` 调用。
- `dotnet publish` 用 `-p:SelfContained=true|false` 指定是否自包含，不要用 `--self-contained false`：.NET 10 SDK 会忽略其中的 `false`，照样打包运行时。
- 隔离桌面回归不能代替真实 Win+P 切屏、任务栏点击、全屏游戏/视频或重启登录验收。涉及窗口行为的改动仍需在真实 Windows 桌面上按 README 的"验收重点"手工验证；在汇报时说明哪些场景没有实际验证过。

## CI

- `.github/workflows/build-check.yml`：所有指向 `main` 的 PR 和推送到 `main` 时运行，以警告视为错误的方式编译 Release、执行基础回归，并检查 `.csproj` 版本在 `CHANGELOG.md` 中有对应段落。
- `.github/workflows/build-windows.yml`：推送 `vMAJOR.MINOR.PATCH` tag 时先执行基础回归，再构建两种单文件（自包含且开启压缩的 `-win-x64.zip`，和需要 .NET 8 桌面运行时的 `-win-x64-requires-dotnet8.zip`），分别生成 ZIP 和 SHA-256，并以 `CHANGELOG.md` 对应段落作为说明发布 GitHub Release。

## 发版流程

1. 把 `CHANGELOG.md` 中 `[Unreleased]` 下的内容移到新的 `## [x.y.z] - YYYY-MM-DD` 段落。
2. 同步更新 `CHANGELOG.md` 底部的版本对比链接。
3. 更新 `.csproj` 的 `<Version>` 和 README 中的"当前版本"。
4. 推送对应的 `vx.y.z` tag。已发布的 tag 和 Release 资产不覆盖。

## PR 审查约定

- 本仓库的 PR 由 Codex（`chatgpt-codex-connector[bot]`）自动审查。
- **Codex 有意见时留 review 评论；没有意见时只在 PR 上点 👍（`+1` reaction），不留评论。** 这个 👍 就表示"已审查，无意见"。
- Codex 审查进行中时会在 PR 上点 👀（`eyes` reaction）。只有 👀、还没有 👍 也没有新评论，说明它还在审，不要当成已审完。
- Codex 还会在 PR 上发一条 "Codex Review Summary" 评论（含 `<!-- codex-pull-request-review-summary -->` 标记），用表格显示审查状态，并原地更新：开始时为 "Running"，结束时改为 "Completed"。这条评论的创建和编辑会产生 PR 评论事件，订阅 PR 的助手能借此及时得知审查结束；看到 "Completed" 后再查询 reaction 确认有没有 👍。
- reaction 本身不会产生 PR 评论或 review 事件。跟进 PR 时，在 CI 通过后、Summary 变为 "Completed" 时和每次检查 PR 状态时主动查询：`gh api repos/Lord-Eve/BeijingTimeOverlay/issues/<PR 号>/reactions`。
- 看到 Codex 的 👍、CI 通过且没有合并冲突、没有未处理的 review 讨论时，直接告诉用户可以合并，不要再说"等 Codex 审查"。
- 合并由仓库所有者决定，AI 助手不要自行合并。

## 文档

- 面向用户的变化写进 `CHANGELOG.md` 的 `[Unreleased]`，用中文，格式参考 Keep a Changelog。
- README 和 CHANGELOG 使用中文；提交信息使用英文。
