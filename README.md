# 轻卸 · LightUninstall

轻卸是适用于 Windows 10 和 Windows 11 的应用卸载工具。
可识别桌面应用、微软商店应用和 Steam 游戏。支持单独或批量卸载。桌面应用卸载后自动深度扫描残留，可在树形列表中逐项选择文件、文件夹和注册表项。

使用 C# 和 WPF，界面采用 Fluent 风格。桌面应用识别及深度扫描基于 [Bulk Crap Uninstaller v6.3](https://github.com/BCUninstaller/Bulk-Crap-Uninstaller/tree/v6.3)。

![轻卸深色模式下的全部应用列表](docs/images/Introduction_1.png)

## 运行

轻卸 1.3.0 提供安装版和便携版，两者使用相同的 Windows x64 程序。支持 Windows 10 版本 2004（内部版本 19041）及以上和 Windows 11，使用系统自带的 .NET Framework 4.8 或更高版本，无需另装 .NET 10。[查看更新日志](CHANGELOG.md)

| 版本 | 文件 | 使用方式 |
| --- | --- | --- |
| **Setup 安装版** | `LightUninstall-1.3.0-Setup-win-x64.msi` | 约 0.99 MB。双击即可安装，无需选择目录或组件，完成后从桌面或开始菜单的“所有应用”中打开轻卸 |
| **Portable 便携版** | `LightUninstall-1.3.0-Portable-win-x64.exe` | 约 2.91 MB。双击直接运行，无需安装，不创建快捷方式 |

安装版默认安装到当前用户的 `%LOCALAPPDATA%\Programs\LightUninstall`，可从 Windows 设置的应用列表卸载。两个版本共用当前用户的设置和历史记录，卸载安装版会移除程序及其快捷方式，保留历史记录和隔离信息。

从 1.3.0 起，Portable 沿用原 Lite 的轻量方案。精简系统若移除了 .NET Framework，请恢复系统组件，或从源码构建内置 .NET 10 的 Standalone 版本。

平时使用普通用户权限即可。为所有用户安装的 MSI 在静默卸载时会请求管理员授权。

在 **设置 → 启动与权限** 中可开启 **启动时请求管理员权限**，默认关闭。下次启动时，Windows 会请求授权。允许后，轻卸和它启动的卸载程序可能以管理员权限修改系统文件和注册表，请只对可信软件执行操作。取消授权会以普通权限继续使用。关闭开关不会降低当前窗口的权限，下次正常启动时生效。

## 功能介绍

### 查找和卸载应用

侧栏和窄窗口的顶栏在支持的 Windows 11 系统上使用 Mica 背景。切换分类或进入设置会清空搜索，查看详情、历史记录后返回同一列表时保留搜索词。

安装日期读取软件卸载登记、Windows Installer 或商店包记录。桌面应用缺少日期时，按名称、发布者和版本与 Windows「程序和功能」唯一匹配，读取系统显示的日期。系统记录可能随修复或更新改变，不一定代表首次安装时间。轻卸不根据文件、目录或注册表时间戳推算日期，没有可靠记录时显示“—”。

| 分类 | 数据来源与卸载行为 |
| --- | --- |
| 全部应用 | 汇总可见记录。不同版本、用户范围和独立应用包可能分列 |
| 桌面应用 | 读取当前用户和本机的 32/64 位卸载记录。调用已登记的本地卸载程序，MSI 使用本机验证过的产品编号。可识别的 Steam 工具也在此列出 |
| 微软商店应用 | 当前用户的 MSIX / AppX 包，可能包含侧载应用。通过 Windows 部署接口移除，不卸载其他账户的应用 |
| Steam游戏 | 检查多个本地库的 `libraryfolders.vdf` 与 `appmanifest_*.acf`，按 AppID 合并。未发现游戏时隐藏入口。卸载须在 Steam 客户端中确认 |
| 隐藏与系统项 | 系统组件、更新、受保护及缺少卸载信息的条目，仅供核对 |

- **单个应用**　点击应用行打开详情，可复制版本和登记路径、打开安装目录或开始卸载。支持维护的应用会显示“更改”，点击可打开软件的维护向导。批量操作只执行卸载。
- **刷新列表**　按 F5 或点击刷新时，保留安装信息未变的应用勾选。某个来源读取失败时，界面会提示并保留该来源上一次的列表。结束卸载流程后返回列表会清空勾选。
- **批量卸载**　勾选应用后点击“卸载所选”。全选及卸载仅作用于当前分类和搜索结果，确认前请核对名称、版本和数量。队列逐项执行。
- **查看结果**　汇总显示已卸载、已取消、失败、需重启、待核实和未执行的数量。队列中途停止时，报告会列出尚未执行的应用。在残留列表中点击“查看结果”可核对每项的处理情况，返回残留列表时保留勾选。
- **静默卸载**　所选应用中有可用的静默命令时，显示并默认勾选此选项，否则隐藏。轻卸使用软件登记的 `QuietUninstallString`，已验证产品编号的 MSI 则调用 `msiexec /x {产品编号} /qn /norestart`。批量卸载中不支持静默的应用仍走普通流程。取消勾选会改用交互式卸载，若队列中存在仅支持静默的项目，需重新勾选或调整选择。Windows 仍可能要求管理员授权。
- **停止与复查**　停止队列不会终止已启动的外部程序。需要重启、卸载结果无法确认时先复查系统状态，再按 F5 刷新。父进程退出且登记消失也不能证明所有子进程已结束。
- **卸载程序卡住**　普通 Win32 卸载程序仍在运行时，可点击“已卸载完成？强制结束卸载进程”。先确认卸载向导已完成，再核对程序路径与进程 ID。确认后仅结束本次启动的进程，不终止子进程、同名进程、Steam 客户端或 Windows Installer。强制结束可能损坏仍在写入的数据，权限不足时可能无法结束。
- **单窗口操作**　详情、卸载确认、进度、残留复核、历史记录和设置都在主窗口内显示。外部卸载程序、Steam、资源管理器、浏览器以及 Windows 权限和回收站提示仍可能另开窗口。
- **返回**　点击主内容区标题左侧的箭头，按鼠标后退侧键（XButton1）或 Alt+← 均可逐级返回。确认结束进程、清理、恢复或回收时，返回会取消本次确认。任务执行中请使用停止按钮或等待完成。操作结束后返回会刷新列表。
- **快捷键**　在列表中按 Ctrl+F 定位搜索，Esc 清空搜索，F5 刷新。其他页面可按 Esc 返回。

### 残留与恢复

桌面卸载时，轻卸等待启动器及检测到的子进程退出，并复核安装登记已移除后再深度扫描。等待期间不再预扫。启动器退出后若相关进程超过 90 秒仍未退出，暂停扫描。安装登记未及时移除时也会提示稍后补扫。独立服务、已运行的外部进程或快速转交的任务可能无法跟踪。商店应用和 Steam 游戏继续使用各自的卸载流程。

卸载前，轻卸结合显示名称、安装目录名、图标来源和主程序文件名识别应用。历史记录保存程序文件名供补扫使用，不保存可重新执行的卸载命令。扫描时会显示当前检查的区域。若安装登记发生变化或仍有同名应用，轻卸会暂停相关清理并说明原因。

| 扫描方式 | 扫描范围 |
| --- | --- |
| 深度扫描的基础范围 | 常用安装目录、AppData、ProgramData、更新组件、桌面和开始菜单快捷方式、当前用户及系统的 32 位和 64 位配置、App Paths、文件关联、自启动项及启动审批记录 |
| 自动扩展扫描范围 | 临时目录、本地固定磁盘的常见安装位置、模糊名称匹配、右键菜单、协议、计划任务、服务、COM、环境变量、防火墙规则、使用记录和兼容性设置。部分检测器来自 BCU |

1. “建议清理”默认勾选已空的原安装目录、指向已消失且曾核实过的原程序的快捷方式及兼容性设置。“需确认”默认不勾选，包含可能有存档的目录、用户配置，以及常用软件目录下通过路径检查的相似名称目录等。系统服务、驱动及无法安全操作的共享信息列在操作报告中，不计入可清理残留。
2. 两组都可手动调整。勾选整个应用会同时选中需确认项，取消勾选单个文件后，上级显示部分选中。重叠目录中同一路径只列出一次。请核对个人设置和存档，也可点击“跳过”保留全部。
3. 有可清理的文件或目录时，在列表下方选择 **移至回收站** 或 **永久删除**，点击“清理所选”后再确认。每次新扫描都默认移至回收站，可在 Windows 回收站中恢复。无法回收时会跳过并报告。选择永久删除后须再次确认，文件不进入回收站，轻卸也无法恢复。两种方式都会重新核对登记和路径，跳过检测到变化的文件，只处理已空的文件夹，不递归删除整棵目录。
4. 当前用户的应用专属注册表项会在原处改名隔离，包括与应用名或程序文件名明确匹配的 32 位配置。对共享位置的自启动、文件关联通知或原安装目录中程序的兼容性设置，只备份并核验所选的单个值，再移除该值。通过“历史记录 → 恢复”可以还原，原名称已被占用时不会覆盖。旧版隔离目录仍可恢复或移至回收站。
5. 超时后可到“历史记录 → 补扫残留”重新核验，无需再次运行卸载程序。仅保存了名称的旧记录只能预览匹配路径。
6. 点击“停止清理”后，已完成的操作不会自动撤销。请在结果页查看已处理的数量和失败项目。若历史文件有损坏或写入中断，历史页会提示跳过的记录数，保留原始文件及其他可读记录。

**文件处理方式只影响轻卸清理的残留。** 软件自带的卸载程序可能直接删除数据，轻卸无法改变或撤销此行为。

**强制清理**仅适合卸载程序损坏的普通桌面应用。它会跳过官方卸载程序，直接进入残留扫描与复核，可能使原应用无法运行。它不会强删驱动、服务、MSI 数据库或卸载登记。需要额外权限或无法确定归属的内容可能保留。

### 已知边界

- Steam 无法提供有效游戏库时，识别可能不完整。客户端本地类型缓存缺失或格式不支持时，工具软件可能显示在游戏列表。等待 Steam 确认超过一分钟会停止队列。
- 不直接运行不明确的脚本宿主命令、未验证的 MSI 命令及网络路径。部分软件需要使用系统设置或厂商工具卸载。
- 本机测试覆盖了 Windows 11 的界面、应用枚举和隔离样例。没有用真实用户软件执行破坏性回归测试。不同厂商的退出码、包移除限制和权限要求可能影响结果。

### 本机数据

| 路径 | 内容 |
| --- | --- |
| `%LOCALAPPDATA%\LightUninstall\theme.txt` | 当前用户主题偏好 |
| `%LOCALAPPDATA%\LightUninstall\request-admin.txt` | 当前用户是否启用启动时请求管理员权限 |
| `%LOCALAPPDATA%\LightUninstall\history.jsonl` | 操作时间、软件名称、结果和隔离位置。恢复依赖此文件，请勿随意清空 |

隔离目录与注册表项留在各自的父目录或父键下，单个注册表值单独备份到 `HKCU\Software\LightUninstall-Backup-<随机编号>`。日志中可能包含用户名和本地路径，提交问题前请脱敏。

## 从源码构建

需要 Git、Visual Studio 2026 的“.NET 桌面开发”工作负载、支持 C# 14 的 SDK、.NET Framework 4.8 开发人员工具包和 Windows SDK 10.0.26100.0。上游组件使用 COMReference，由 Visual Studio 的 MSBuild 构建。打包 MSI 时脚本自动还原项目本地的 WiX 5 工具。首次还原需要访问 GitHub 和 NuGet。

```powershell
git clone --recurse-submodules https://github.com/yyckn/app-uninstaller.git
Set-Location app-uninstaller
.\build.ps1 -Package
```

已有工作区可直接运行 `git submodule update --init --recursive`，再打开 `LightUninstall.slnx`。将 LightUninstall.Framework 设为启动项目。切换分支后也请检查子模块版本。

| 命令 | 作用 |
| --- | --- |
| `.\build.ps1 -Configuration Debug` | 编译调试版 |
| `.\build.ps1 -Check` | 在仅有测试和应用两个 EXE 的目录中检查导航、主题、排序、勾选、应用包图标、卸载命令与结果、清理确认、历史文件容错和三轮本机只读枚举 |
| `.\build.ps1 -Integration` | 包含上述检查。使用随机命名的临时用户卸载记录、配置键和文件模拟卸载流程，验证隔离、恢复、取消、永久删除以及回收站中的实际结果。测试会在回收站留下测试文件和空目录 |
| `.\build.ps1 -Package` | 在 `artifacts/<版本号>/<yyyyMMdd-HHmmss-fff>/` 生成便携 EXE、安装 MSI 及 `SHA256SUMS.txt`。检查 MSI 的版本、安装范围、交互模式、快捷方式和嵌入文件。任一包达到 10,000,000 字节时停止打包 |
| `.\build.ps1 -PortableOnly -Package` | 只打包便携版，兼容旧参数 `-LiteOnly` |
| `.\build.ps1 -IncludeStandalone -Package` | 额外生成内置 .NET 10 的 Standalone 版，需要 .NET 10 SDK 和 .NET 8 目标包 |

## 源码与上游

- [主窗口](src/LightUninstall/MainWindow.xaml) 使用 [Fluent 风格主题](src/FrameworkApp/FrameworkTheme.xaml)和系统标准高度标题栏。支持深浅色与系统强调色，窗口按钮、阴影、圆角和贴靠布局交给 Windows。
- [便携版构建](src/FrameworkApp/LightUninstall.Framework.csproj) 引用[适配 .NET Framework 的 BCU](src/FrameworkBcu/UninstallTools.csproj)，依赖库作为资源嵌入 EXE，运行时[按需加载](src/FrameworkApp/EmbeddedLibraries.cs)。[安装包](tools/Setup.wxs) 使用同一份 EXE，版本号来自 [Version.props](src/Version.props)。
- [软件枚举](src/LightUninstall/Inventory.cs) 与 [Steam 库读取](src/LightUninstall/SteamCatalog.cs) 在后台执行，列表按需提取图标。
- [卸载调度](src/LightUninstall/Removal.cs)、[标准扫描](src/LightUninstall/ScanProfile.cs)、[注册表匹配](src/LightUninstall/ScanProfile.Registry.cs)、[深度扫描](src/LightUninstall/ScanProfile.Deep.cs)、[隔离与恢复](src/LightUninstall/Recovery.cs) 和 [测试](tests/InventoryChecks/Program.cs) 分开维护。
- [BCU 子模块](vendor/BCU) 固定到 `2e53fc13be5481029c9f7b7c2597becd1f3394fa`。通过 [Directory.Build.targets](Directory.Build.targets) 排除旧启动项管理窗口及 ObjectListView，替换[安装器识别逻辑](src/BcuAdapter/UninstallerTypeAdder.cs)，减少枚举时读取卸载程序文件的开销。
- BCU 采用 [Apache-2.0](https://github.com/BCUninstaller/Bulk-Crap-Uninstaller/blob/v6.3/Licence.txt)，其 [NOTICE](https://github.com/BCUninstaller/Bulk-Crap-Uninstaller/blob/v6.3/NOTICE) 和许可嵌入安装版和便携版的 EXE。轻卸是独立改造项目。
