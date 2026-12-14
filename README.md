# 轻卸 · LightUninstall

轻卸是适用于 Windows 10/11的应用卸载工具，使用Windows Fluent UI 开发。
可识别桌面应用、微软商店应用和 Steam 游戏。支持单独或批量卸载。桌面应用卸载后自动深度扫描残留，可在树形列表中逐项选择文件、文件夹和注册表项。

使用 C#、.NET 10 和 WPF Fluent 主题。桌面应用识别及深度扫描基于 [Bulk Crap Uninstaller v6.3](https://github.com/BCUninstaller/Bulk-Crap-Uninstaller/tree/v6.3)。

![轻卸深色模式下的全部应用列表](docs/images/Introduction_1.png)

## 运行

1.1.0 提供两个 Windows x64 单文件版本，功能相同，任选其一。[查看更新日志](CHANGELOG.md)

| 版本 | 文件 | 运行要求 |
| --- | --- | --- |
| Portable 独立版 | `LightUninstall-1.1.0-Portable-win-x64.exe` | 内置 .NET 桌面运行时，可直接运行 |
| Lite 轻量版 | `LightUninstall-1.1.0-Lite-win-x64.exe` | 需要 [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/10.0) |

首次启动时组件会自动释放到用户临时目录的 `.net` 缓存。平时使用普通用户权限即可。为所有用户安装的 MSI 在静默卸载时会请求管理员授权。

在 **设置 → 启动与权限** 中可开启 **启动时请求管理员权限**，默认关闭。下次启动时，Windows 会请求授权。允许后，轻卸和它启动的卸载程序可能以管理员权限修改系统文件和注册表，请只对可信软件执行操作。取消授权会以普通权限继续使用。关闭开关不会降低当前窗口的权限，下次正常启动时生效。

## 功能介绍

### 查找和卸载应用

| 分类 | 数据来源与卸载行为 |
| --- | --- |
| 全部应用 | 汇总可见记录。不同版本、用户范围和独立应用包可能分列 |
| 桌面应用 | 读取当前用户和本机的 32/64 位卸载记录。调用已登记的本地卸载程序，MSI 使用本机验证过的产品编号。可识别的 Steam 工具也在此列出 |
| 微软商店应用 | 当前用户的 MSIX / AppX 包，可能包含侧载应用。通过 Windows 部署接口移除，不卸载其他账户的应用 |
| Steam游戏 | 检查多个本地库的 `libraryfolders.vdf` 与 `appmanifest_*.acf`，按 AppID 合并。未发现游戏时隐藏入口。卸载须在 Steam 客户端中确认 |
| 隐藏与系统项 | 系统组件、更新、受保护及缺少卸载信息的条目，仅供核对 |

- **单个应用**　点击应用行打开详情，可复制版本和登记路径、打开安装目录或开始卸载。支持维护的应用会显示“更改”，点击可打开软件的维护向导。批量操作只执行卸载。
- **批量卸载**　勾选应用后点击“卸载所选”。全选及卸载仅作用于当前分类和搜索结果，确认前请核对名称、版本和数量。队列逐项执行。
- **静默卸载**　所选应用中有可用的静默命令时，显示并默认勾选此选项，否则隐藏。轻卸使用软件登记的 `QuietUninstallString`，已验证产品编号的 MSI 则调用 `msiexec /x {产品编号} /qn /norestart`。批量卸载中不支持静默的应用仍走普通流程。取消勾选会改用交互式卸载，若队列中存在仅支持静默的项目，需重新勾选或调整选择。Windows 仍可能要求管理员授权。
- **停止与复查**　停止队列不会终止已启动的外部程序。需要重启、卸载结果无法确认时先复查系统状态，再按 F5 刷新。父进程退出且登记消失也不能证明所有子进程已结束。
- **卸载程序卡住**　普通 Win32 卸载程序仍在运行时，可点击“已卸载完成？强制结束卸载进程”。先确认卸载向导已完成，再核对程序路径与进程 ID。确认后仅结束本次启动的进程，不终止子进程、同名进程、Steam 客户端或 Windows Installer。强制结束可能损坏仍在写入的数据，权限不足时可能无法结束。
- **单窗口操作**　详情、卸载确认、进度、残留复核、历史记录和设置都在主窗口内显示。外部卸载程序、Steam、资源管理器、浏览器以及 Windows 权限和回收站提示仍可能另开窗口。
- **返回**　点击主内容区标题左侧的箭头，按鼠标后退侧键（XButton1）或 Alt+← 均可逐级返回。确认结束进程、清理、恢复或回收时，返回会取消本次确认。任务执行中请使用停止按钮或等待完成。操作结束后返回会刷新列表。
- **快捷键**　在列表中按 Ctrl+F 定位搜索，Esc 清空搜索，F5 刷新。其他页面可按 Esc 返回。

### 残留与恢复

桌面卸载程序正常退出或经确认强制结束后，轻卸自动执行深度扫描，无需勾选选项。若安装登记仍在，先显示只读预览，并最多等待 90 秒核验。登记消失后重新扫描，避免把卸载过程中已经移走的文件列入清理范围。取消卸载、需要重启或核验未通过时不会自动删除内容。商店应用和 Steam 游戏继续使用各自的卸载流程。

卸载前，轻卸结合显示名称、安装目录名、图标来源和主程序文件名识别应用。历史记录保存程序文件名供补扫使用，不保存可重新执行的卸载命令。

| 扫描方式 | 扫描范围 |
| --- | --- |
| 深度扫描的基础范围 | 常用安装目录、AppData、ProgramData、更新组件、桌面和开始菜单快捷方式、当前用户及系统的 32 位和 64 位配置、App Paths、文件关联、自启动项及启动审批记录 |
| 自动扩展扫描范围 | 临时目录、本地固定磁盘的常见安装位置、模糊名称匹配、右键菜单、协议、计划任务、服务、COM、环境变量、防火墙规则、使用记录和兼容性设置。部分检测器来自 BCU |

1. 扫描结果按应用和类别分组。系统级配置、审批记录、归属不明确的项目及共享组件等列入“仅供查看”，全选也不会处理这些记录。扫描范围受权限、软件登记完整性和目录结构限制。
2. 按应用展开树形列表。勾选应用或文件夹会选中下级项目，取消勾选单个文件后，上级显示部分选中。默认不勾选。请核对个人设置和存档，点击“清理所选”后再确认，或点击“跳过”保留全部。
3. 清理前重新核对登记和路径。文件交给 Windows 回收，文件夹仅在为空时删除。不会递归删除整棵目录。遇到重解析点、无权访问的路径或超出扫描限制的内容会跳过。轻卸无法直接恢复已删除的文件，请在 Windows 回收站中查找。
4. 当前用户的应用专属注册表项会在原处改名隔离。对共享位置的自启动或文件关联通知，只备份并核验所选的单个值，再移除该值。通过“历史记录 → 恢复”可以还原，原名称已被占用时不会覆盖。旧版隔离目录仍可恢复或移至回收站。
5. 超时后可到“历史记录 → 补扫残留”重新核验，无需再次运行卸载程序。仅保存了名称的旧记录只能预览匹配路径。

**强制清理**仅适合卸载程序损坏的普通桌面应用。它会跳过官方卸载程序，直接进入残留扫描与复核，可能使原应用无法运行。它不会强删驱动、服务、MSI 数据库或卸载登记。需要额外权限或无法确定归属的内容可能保留。

### 已知边界

- Steam 无法提供有效游戏库时，识别可能不完整。客户端本地类型缓存缺失或格式不支持时，工具软件可能显示在游戏列表。等待 Steam 确认超过一分钟会停止队列。
- 不直接运行不明确的脚本宿主命令、未验证的 MSI 命令及网络路径。部分软件需要使用系统设置或厂商工具卸载。
- 本机测试覆盖了 Windows 11 的界面、应用枚举和隔离样例。没有用真实用户软件执行破坏性回归测试。不同厂商的退出码、包移除限制和权限要求可能影响结果。

### 本机数据

| 路径 | 内容 |
| --- | --- |
| `%LOCALAPPDATA%\LightUninstall\theme.txt` | 当前用户主题偏好 |
| `%LOCALAPPDATA%\LightUninstall\history.jsonl` | 操作时间、软件名称、结果和隔离位置。恢复依赖此文件，请勿随意清空 |

隔离目录与注册表项留在各自的父目录或父键下，单个注册表值单独备份到 `HKCU\Software\LightUninstall-Backup-<随机编号>`。日志中可能包含用户名和本地路径，提交问题前请脱敏。

## 从源码构建

需要 Git、Visual Studio 2026 的“.NET 桌面开发”工作负载、可构建 .NET 10 的 SDK，以及 BCU 所需的 .NET 8 目标包。上游组件使用 COMReference，由 Visual Studio 的 MSBuild 构建。首次还原需要访问 GitHub 和 NuGet。

```powershell
git clone --recurse-submodules https://github.com/yyckn/app-uninstaller.git
Set-Location app-uninstaller
.\build.ps1
.\src\LightUninstall\bin\Release\net10.0-windows10.0.19041.0\LightUninstall.exe
```

已有工作区可直接运行 `git submodule update --init --recursive`，再打开 `LightUninstall.slnx`。将 LightUninstall 设为启动项目。切换分支后也请检查子模块版本。

| 命令 | 作用 |
| --- | --- |
| `.\build.ps1 -Configuration Debug` | 编译调试版 |
| `.\build.ps1 -Check` | 检查单窗口导航、鼠标侧键、确认取消、主题、分类、表头排序、命令构造和三轮本机只读枚举 |
| `.\build.ps1 -Integration` | 创建随机命名的临时用户卸载记录、配置键和目录，模拟取消、延迟移除登记及卡住的测试进程。验证勾选清理、隔离和恢复。有一个测试文件会交给回收站 |
| `.\build.ps1 -Package` | 在 `artifacts` 生成 Lite 和 Portable 两个 Windows x64 单文件 EXE 并分别输出 SHA-256 |

## 源码与上游

- [主窗口](src/LightUninstall/MainWindow.xaml) 使用 WPF Fluent 主题资源统一文字、背景、圆角、描边和系统强调色。主内容区左右边距为 24 个设备独立像素，紧凑布局下为 12，控件及列表项采用 4 像素圆角。加高标题栏由轻卸排版图标和标题，最小化、最大化、还原和关闭按钮由 Windows 绘制。窗口圆角、阴影和贴靠布局遵循系统设置。切换动画遵循系统动画偏好。
- [软件枚举](src/LightUninstall/Inventory.cs) 与 [Steam 库读取](src/LightUninstall/SteamCatalog.cs) 在后台执行，列表按需提取图标。
- [卸载调度](src/LightUninstall/Removal.cs)、[标准扫描](src/LightUninstall/ScanProfile.cs)、[注册表匹配](src/LightUninstall/ScanProfile.Registry.cs)、[深度扫描](src/LightUninstall/ScanProfile.Deep.cs)、[隔离与恢复](src/LightUninstall/Recovery.cs) 和 [测试](tests/InventoryChecks/Program.cs) 分开维护。
- [BCU 子模块](vendor/BCU) 固定到 `2e53fc13be5481029c9f7b7c2597becd1f3394fa`。通过 [Directory.Build.targets](Directory.Build.targets) 排除旧启动项管理窗口及 ObjectListView，替换[安装器识别逻辑](src/BcuAdapter/UninstallerTypeAdder.cs)，减少枚举时读取卸载程序文件的开销。
- BCU 采用 [Apache-2.0](https://github.com/BCUninstaller/Bulk-Crap-Uninstaller/blob/v6.3/Licence.txt)，其 [NOTICE](https://github.com/BCUninstaller/Bulk-Crap-Uninstaller/blob/v6.3/NOTICE) 和许可随构建复制到 `BCU` 目录。轻卸是独立改造项目。
