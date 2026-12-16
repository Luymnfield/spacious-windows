# Spacious for Windows — 交接说明（给在 Windows 电脑上接手的 Claude）

> **改名（2026-12-16）**：跟着 Mac 版改名为 **Spacious 1.5**（Mac 仓库 `Luymnfield/spacious`），exe 是 `Spacious.exe`，解决方案 `Spacious.slnx`，仓库改名为 `Luymnfield/spacious-windows`（旧地址 `toolula-trim-windows` 会自动跳转）。
> 新设计（Ink & Champagne 配色、218px 左侧栏 + 磁盘环、概览页三档）和新功能已移植。Mac 专属功能的 Windows 对应：
> 菜单栏图标 → 通知区域（托盘）图标 + 小面板 + 气泡通知（`Tray.cs`）；Time Machine 快照 / 模拟器 → 不适用；
> 应用瘦身 → 不适用；APFS 透明压缩 → NTFS 压缩（`compact.exe /c /s /exe:lzx`，`Shrink.cs`）；
> 系统维护 → ipconfig /flushdns、netsh arp（管理员）、WSReset、ie4uinit、重启资源管理器、删缩略图缓存（`Maintenance.cs`，命令白名单 `Commands.Allowed`）；
> 热状态 → 处理器速度上限（CallNtPowerInformation）；麦克风 / 摄像头 → ConsentStore 注册表；电池健康 / 硬盘健康 → WMI；
> 防休眠 → SetThreadExecutionState；演示模式 → 隐藏桌面图标 + 防休眠；息屏 → SC_MONITORPOWER；擦屏 → 全屏黑窗口（按住 Esc 1.5 秒退出）；
> `spacious` 命令行 → `Spacious.exe status | scan | clean [--yes] | maintenance [<id> --yes] [--json]`（`Cli.cs`，默认只预览）。

> **改名（2026-12-01）**：程序从 Toolula Tidy 改名为 **Toolula Trim**（exe 是 `ToolulaTrim.exe`，解决方案 `ToolulaTrim.slnx`，仓库 `Luymnfield/toolula-trim-windows`），
> 图标里不再有文字。代码命名空间 `Toolula.Tidy`、项目文件夹 `src/Tidy.*` 和设置文件夹 `%LOCALAPPDATA%\ToolulaTidy` 故意保持不变（避免大改动、保留用户设置）。

## 这是什么
Mac 版 Toolula Trim（SwiftUI，仓库 `Luymnfield/toolula-trim`）的 Windows 版。目标：功能和 Mac 版差不多。
代码是在 Mac 上写的，用 `EnableWindowsTargeting` 编译通过、单元测试（与系统无关的部分）通过，
但**还从来没有在真正的 Windows 上运行过**。你的第一件事就是让它在这台 Windows 上真正跑起来。

## 当前状态 / 已知问题
- 用户报告测试版 1（`v1.0.0-test1`，Mac 上交叉编译的单文件 exe）**「无法打开」**，具体现象还不清楚。
- 测试版 2（`v1.0.0-test2`）加了启动出错时的弹窗和日志：`%LOCALAPPDATA%\ToolulaTidy\crash.log`。
- GitHub Actions（`.github/workflows/build.yml`）因为账号账单问题无法启动，所以 Windows 上的测试一次都没跑过。

## 在这台电脑上先做的事
1. 装好 .NET 10 SDK（`winget install Microsoft.DotNet.SDK.10`）、Git、GitHub CLI。
2. `dotnet build Spacious.slnx -c Debug` → 修好所有错误。
3. `dotnet test tests/Tidy.Core.Tests` → 全部通过（其中 `[WindowsFact]` 的只在 Windows 上跑：真实回收站、注册表）。
4. 运行 `src\Tidy.App\bin\Debug\net10.0-windows\Spacious.exe` 看能不能打开；打不开就看 crash.log / 调试器，找到原因修好。
5. 冒烟测试：`Spacious.exe --smoke-test smoke.txt`，最后一行必须是 `SMOKE OK`（会打开所有页面 × 10 种语言 × 白天/夜间，在临时的假个人文件夹里扫描、清理、撤销）。
6. 手动把每个页面点一遍，看排版（不同缩放比例 100% / 125% / 150%）、深色模式、长语言（德语、俄语）。
7. 发布单文件 exe：见 workflow 里的 `dotnet publish ... -r win-x64 --self-contained -p:PublishSingleFile=true`，
   放到 GitHub Release（预发布 `v1.0.0-testN`）给用户测试。只发一个 `Spacious.exe`（x64）：
   Windows 11 的 ARM 电脑用系统自带的 x64 模拟运行，用户不用分辨自己的电脑架构。

## 结构
- `src/Tidy.Core`（net10.0，和界面无关）：扫描 `Scanner` / `ProjectJunk`、安全检查 `Safety`、清理 `Cleaner`、
  回收站和撤销 `RecycleBin`（SHFileOperation + 读 `$Recycle.Bin` 里的 `$I` 文件找到位置）、卸载 `Uninstaller`（注册表 Uninstall 键）、
  启动项 `Startup`（Run 键 + 启动文件夹 + StartupApproved，和任务管理器同一个开关）、`Duplicates`、`DiskMap`（方块图排版）、
  `MemoryInfo`、`SystemInfo`、翻译 `Loc`、设置和清理记录 `Store.cs`（`%LOCALAPPDATA%\ToolulaTidy\`）。
- `src/Tidy.App`（WPF，net10.0-windows）：`MainWindow`（左侧栏 + 页面 + 底部提示条）、各页面 `*View.xaml`、
  `MainVm` / `ToolVms`（界面状态）、`FloatWindow`（桌面悬浮窗：内存环点一下整理内存 = `MemoryInfo.Trim`，
  只让后台程序交还暂时不用的内存、不结束程序；网速；可清理大小；不抢焦点、全屏时自动隐藏，设置里「显示悬浮窗」）、`Theme.xaml` + `ThemeManager`（颜色都用 DynamicResource，白天/夜间整组替换；
  系统控件用 .NET 的 Fluent 主题，加载失败就用经典样式）、`Dialogs`（确认框和失败详情）、`SmokeTest`。
- 1.7（跟上 Mac 1.6 / 1.7）：`RecoveryView`（找回：回收站 `RecycleBin.List` 读 `$I` 记录 + 保管区，放回不覆盖）、
  `Vault`（防误删保管区：Spacious 清空回收站时把系统盘上的项目搬到 `%LOCALAPPDATA%\ToolulaTidy\Vault\` 留 7 天）、
  `Background.cs`（只运行一个实例：Mutex + 事件；登录时打开：HKCU Run 键 `--background`；后台时 `MemoryTrim`）、
  关窗口时开着「后台运行」就释放主窗口只留托盘（`App.GoBackground`，`ShutdownMode=OnExplicitShutdown`），
  `Updater`（自动更新：Release 里的 `update.json` + ECDSA P-256 签名 `update.json.sig`，核对 SHA-256 后把正在运行的 exe 改名成 `.old` 再替换；
  私钥在发布者 Mac 的钥匙串「Spacious Windows update signing key」，`tools/UpdateKey` 签名，永远不要提交私钥）、
  托盘面板在 Windows 11 22H2+ 用系统弹出面板外观（`Frame.ApplyPopup`：DWM 圆角、边框、亚克力），透明度 0–90%（`TrayOpacityWindow`）。
- `tests/Tidy.Core.Tests`：xUnit，每个测试在临时的「假个人文件夹」里（`Env.UseFakeHome`），永远不碰真实文件。

## 必须遵守的原则（和 Mac 版一样）
- 普通权限运行（asInvoker），只动个人文件夹里允许的位置；删除前 `Safety.Allowed` 再检查一次；不进入链接 / 连接点。
- 默认移到回收站，能撤销；下载 / 大文件 / 重复文件永远只移到回收站；回收站和临时文件是永久删除。
- 只在云端的 OneDrive 文件不读取（`Fs.CloudOnly`）。
- 界面文字写中文原文：C# 里 `L("…")`，XAML 里 `{local:T …}`；翻译在 `Localization/translations.json`，
  `python Localization/extract.py --check` 必须 0 个问题（新文字要补 9 种语言的翻译）。
- 用户说中文，回复用中文；提交信息不要加 AI 署名行。

## 用户
- GitHub：Luymnfield；Mac 版在另一台 Mac 上开发。
