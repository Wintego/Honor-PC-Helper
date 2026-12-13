# Honor PC Helper — 在 Windows 托盘中控制荣耀 MagicBook 硬件

[English](README.md) | [Русский](README.ru.md)

[![最新版本](https://img.shields.io/github/v/release/Wintego/Honor-PC-Helper?label=%E4%B8%8B%E8%BD%BD)](https://github.com/Wintego/Honor-PC-Helper/releases/latest)
[![下载量](https://img.shields.io/github/downloads/Wintego/Honor-PC-Helper/total)](https://github.com/Wintego/Honor-PC-Helper/releases)
[![平台](https://img.shields.io/badge/%E5%B9%B3%E5%8F%B0-Windows%2010%20%7C%2011%20x64-blue)](#系统要求)

**Honor PC Helper** 通过 BIOS WMI 接口控制荣耀笔记本的充电、性能、屏幕刷新率、键盘背光、触控板手势和功能键，并可检查荣耀驱动更新。无需安装荣耀电脑管家。左键单击 Windows 托盘图标打开控制中心，右键打开快捷菜单。界面跟随系统主题。

单个绿色 `.exe` 文件（约 49 MB，自包含）：免安装、无服务、无遥测。唯一的后台网络请求是检查程序自身的新版本（GitHub Releases）：启动 2 分钟后一次，此后每 6 小时一次。荣耀的驱动目录只在打开**驱动程序**时才会查询。

![Honor PC Helper 的处理器温度图](Assets/ControlCenter-zh.png)

*截图使用模拟读数。实际运行时，无法读取的项目显示为短横线。*

## 控制中心

- **概览** 显示电量、处理器和电池温度、两个风扇的转速及电池功率。正数表示充电，负数表示放电。无法根据该读数判断整机的插座功耗。点击指标可查看最近五分钟的曲线。历史记录只保存在窗口内存中。
- **电池** 在 Windows 提供数据时显示设计容量、满充容量、损耗和循环次数。自定义充电范围的起始阈值为 0–95%，停止阈值为 40–100%，两者至少相差五个百分点，例如 60–80%。固件必须支持回读。若设置被拒绝，程序会尝试恢复原来的阈值。
- **充至 100%** 可在接通电源时临时取消已有的充电限制。可点击“恢复”提前结束。拔掉电源或经过 24 小时后会恢复原来的设置。若程序已退出，将在下次启动时检查。出行前可开启自动启动。
- **配置** 支持手动选择、按电源切换和指定夜间时段。自动配置默认关闭，使用前请先在“概览”中启用传感器。游戏模式需要接通电源且电量不低于 20%。HUNTER 由电脑管家管理。
- **设备** 可调整键盘背光、超时和刷新率。仅在连接一台兼容显示器时可临时调整色温。如果其他应用没有更改伽马曲线，正常退出时会恢复原值。也可以打开 Windows 夜间模式。仅当当前电源计划提供散热策略时，才显示主动或被动散热选项。无法直接设置风扇转速。
- **快捷键** 支持为 F7、F8 和 F12 分配操作，需要固件提供对应事件。F10、F11 仅在分配后注册为 Windows 全局快捷键。支持选择自定义截图程序。
- **设置** 可管理开机启动和通知，并以 JSON 迁移配置、按键、背光计划、刷新率和充电阈值。导入前需要确认。开机启动、程序路径、传感器读数和单次充满状态不会迁移。导入后须手动应用充电限制。

| 配置 | 模式 | 键盘背光 | 目标刷新率 |
| --- | --- | --- | --- |
| 办公 | 智能 | 低 | 120 Hz |
| 游戏 | 高性能 | 高 | 120 Hz |
| 节能 | 智能 | 关闭 | 60 Hz |
| 夜间 | 智能 | 低 | 60 Hz |

程序会选择最接近的可用刷新率。多台显示器或全屏保护可能阻止切换。夜间时段可跨越午夜。

## 托盘菜单

![荣耀 MagicBook 上的 Honor PC Helper 托盘菜单：充电限制、键盘背光、性能模式与触控板设置](Assets/Screenshot-en.png)

| 菜单项 | 可选值 | 作用 |
| --- | --- | --- |
| **充电限制** | 不限制 0–100%、居家 40–70%、办公 70–90%、出行 95–100%、单次充满 | 控制器在重启后保留充电阈值 |
| **键盘 → 背光** | 关闭、弱、强 | 设置背光亮度。用键盘所做的更改会反映在菜单中 |
| **键盘 → 超时** | 不关闭、15 秒、30 秒、1 分钟（默认）、5 分钟 | 空闲多久后由固件熄灭背光 |
| **键盘 → 计划** | 开关、开启时间、关闭时间、亮度 | 在整点自动开启和关闭背光。手动更改亮度会让计划暂停到下一个时间点 |
| **触控板 → 振动强度** | 低、中、高 | 压感触控板的振动反馈强度。仅在配备该触控板的机型上显示 |
| **触控板 → 边缘手势** | 亮度（左边缘）、音量（右边缘） | 启用或禁用单指沿边缘的垂直滑动 |
| **刷新率** | 开关、电池供电：60/120 Hz、接通电源：60/120 Hz、全屏时跳过 | 插拔电源时切换屏幕刷新率。默认关闭；仅在连接单个显示器时生效，外接显示器或无线投屏时保持原样。全屏游戏和视频不受影响 |
| **显卡（实验性）** | 双显卡（默认）、仅集成显卡、按供电方式 | 独立显卡 NVIDIA 空闲 30 秒后将其关闭。按供电方式：电池供电时仅用集成显卡，接通电源时使用双显卡。有显示输出经由独立显卡（例如接在 NVIDIA 接口上的外接显示器）或处于 HUNTER 模式时不会关闭，退出应用时会重新开启。仅在固件支持显卡热切换的机型上显示。尚未在配备独立显卡的真机上测试 |
| **高性能模式** | 复选框 | 与 **Fn+P** 等效。需要连接电源且电量不低于 20%；进入睡眠或拔掉电源时自动关闭。开启期间托盘图标为实心。在支持 HUNTER 模式的机型（MagicBook Pro 16 HUNTER）上，HUNTER 开启期间该项不可用：此模式只能在 PC Manager 中切换 |
| **驱动程序** | — | 打开驱动与 BIOS 窗口，见[驱动程序](#驱动程序) |
| **开机自启动** | 复选框 | 添加或移除 `HKCU\…\Run` 项 |

悬停在托盘图标上或打开控制中心时，传感器大约每五秒刷新一次。最小化控制中心可暂停窗口轮询。曲线会保留读数中断的空白。

## 功能键

F7、F8 和 F12 使用固件事件。可在快捷键页面修改默认操作。只有分配操作后，应用才会注册 F10 和 F11 全局快捷键。

**F7** 静音或取消静音默认录音设备，即 Windows 声音设置中显示的那个静音开关，并让按键上的指示灯与之保持一致。通过音量合成器等其他途径进行的静音同样会反映到指示灯上；启动时与唤醒后也会重新同步。

默认情况下，**F8** 请求内置摄像头驱动程序切换状态。通知仅表示已发送请求，某些驱动程序可能会忽略它。请检查视频预览或使用物理遮挡。首次使用可能需要管理员授权。

**F12** 打开屏幕区域截图，与 Win+Shift+S 相同。Windows 本身无法为这个键指定功能：它发出的是固件事件和一个没有虚拟键码的扫描码。

**Fn+P** 切换高性能模式，与托盘菜单中的开关相同。

背光亮度、振动强度和边缘手势会在唤醒后（包括新式待机）以及触控板重新连接后重新应用。唤醒后还会检查充电限制：若电源控制器丢失了阈值，应用会把所选区间写回去。刷新率同样会在唤醒后复核：驱动会把固件的默认值带回来。独立显卡也会复核，因为固件可能在睡眠期间将其开启。

界面语言跟随 Windows 显示语言：简体中文、英语、俄语。

## 系统要求

- Windows 10 或 11，x64
- 提供荣耀 BIOS WMI 接口（`root\WMI` 中的 `OemWMIMethod`）的荣耀笔记本 —— MagicBook 系列均具备
- 无需安装 .NET 运行时：发布版本为自包含程序
- **无需**安装或运行荣耀电脑管家

原托盘版已在 HONOR MagicBook Pro 14 2026（`ZQC-P`，BIOS 1.10，Windows 11 26200）上测试。传感器支持取决于机型和 BIOS，触觉反馈和边缘手势需要压感触控板。可按[硬件检查清单](tests/README.md#magicbook-hardware-checklist)在自己的设备上验证新功能。

## 安装与运行

1. 从[最新发布版本](https://github.com/Wintego/Honor-PC-Helper/releases/latest)下载 `HonorPCHelper.exe`。
2. 直接运行 —— 无需安装、无需依赖。图标会出现在系统托盘中。
3. 左键单击托盘图标或运行 `HonorPCHelper.exe --panel`，右键打开快捷菜单。关闭面板后程序继续在托盘运行。

### 管理员权限

点击“启用传感器”或首次手动修改硬件设置时，Windows 可能请求提权。名为 **Honor PC Helper Privileged Hardware** 的计划任务以提升的权限运行当前程序并执行单条命令。请将 EXE 保存在仅可信用户可修改的固定目录中。后台传感器查询仅使用已注册的任务。

左边缘的亮度手势还需要对 ACPI-WMI 数据块 `abbc0f5b-8ea1-11d1-a000-c90629100000`（`HKLM\SYSTEM\CurrentControlSet\Control\WMI\Security`）授予一次性权限。首次使用时由上述计划任务为你的账户授权；在此之前亮度将通过备用方式 `WmiSetBrightness` 调整 —— 每次 3%，但不会显示 Windows 原生 OSD。

## 驱动程序

打开“驱动程序与 BIOS”、刷新列表或成功导入驱动程序后，会重新读取已安装的版本。列表可滚动。仅点击“显示”后才读取序列号。兼容性检查会向荣耀发送机型、操作系统和组件版本。关闭窗口将取消等待中的网络请求。

- 通过 BIOS 中的 `DeviceTypeEx`/`CVersion`、主板与产品标识、处理器型号和内存容量，将机型与荣耀目录进行匹配。
- 软件包来自荣耀更新平台（`update.platform.hihonorcloud.com`），并以官方支持目录（`selfservice-ap/eu/cn.honor.com`）作为备选。返回 404/410 的链接会被剔除。
- 红色表示有更新，绿色表示已验证为最新版本，灰色表示未验证。某个服务不可用时，仍可显示另一个服务的结果。
- 点击版本即可下载并校验软件包，然后保存到你指定的位置：服务器提供时校验 SHA-256，对每个 `.exe` 校验数字签名；若文件并非来自荣耀官方主机，还要求签名者为 Honor/Huawei。压缩包解压时带有路径穿越防护。
- **不会自动运行安装程序。** 你得到的是一个已校验的文件，是否运行由你决定。
- **驱动程序的导出与导入。** 列表标题栏中的按钮可将系统中所有第三方驱动程序保存为一个 zip（`pnputil /export-driver`），也可以从这样的存档或单个 `.inf` 重新安装（`pnputil /add-driver … /subdirs /install`）。两项操作都在子进程中执行，每次操作通过 UAC 提权一次；导入完成后列表会重新收集，若需要重启会另行提示。

窗口顶部仅统计荣耀提供的驱动程序和 BIOS 更新。Honor PC Helper 行单独检查 GitHub 上的程序版本。无法连接 GitHub 或尚无正式版时，该行用灰色显示已安装的版本。等待 GitHub 响应期间仍可查看或刷新驱动列表。

## 应用更新

应用在启动两分钟后检查一次 [GitHub 发布页面](https://github.com/Wintego/Honor-PC-Helper/releases)，此后每六小时及检查驱动时再次检查。只接受包含 `HonorPCHelper.exe` 和 GitHub SHA-256 摘要的正式版本，例如 `v1.15.0`。有新版本时，托盘图标右上角会出现红点。点击菜单中的**更新到 …**或驱动列表中的版本号即可安装。

更新下载后会与发布文件大小、GitHub 公布的 `sha256` 摘要、PE 头以及版本资源进行核对。随后将正在运行的 exe 改名，让新版本就位并以普通用户身份启动 —— 不会弹出管理员提示，除非该 exe 位于 `Program Files` 之类不可写的目录。若任何环节失败，会还原原先的版本。残留文件在下次启动时清除。

## 数据存放位置

| 内容 | 位置 |
| --- | --- |
| 设置与状态缓存 | `HKCU\Software\HonorPCHelper` |
| 开机自启动项 | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` → `HonorPCHelper` |
| 摄像头状态 | `HKLM\SOFTWARE\HONOR\ASvidDMFT\Settings\CameraStatus` |
| 日志（1 MB，轮转为 `.1`） | `%LocalAppData%\HonorPCHelper\HonorPCHelper.log` |
| 临时文件 | `%LocalAppData%\HonorPCHelper\DriverUpdates` 在操作后清理，`…\AppUpdates` 在更新后或下次启动时清理 |
| "应用已关闭 NVIDIA 显卡"标记 | `%LocalAppData%\HonorPCHelper\dgpu-restore.flag` |
| 特权计划任务 | 任务计划程序 → `Honor PC Helper Privileged Hardware` |

固件保留充电阈值和背光超时，Windows 用户配置中保留偏好及单次充满的恢复计划。

## 命令行参数

不带参数运行时程序作为托盘图标运行。

| 参数 | 用途 |
| --- | --- |
| `--panel` | 打开控制中心，如已有实例则激活现有实例 |
| `--set-battery-mode <Disabled\|Home\|Office\|Travel\|60-80>` | 使用管理员权限时，应用预设或数值范围并注册计划任务 |
| `--set-keyboard-backlight <Off\|Low\|High>` | 同上，用于背光亮度 |
| `--set-keyboard-backlight-timeout <秒>` | 同上，用于熄灭超时（0 表示不关闭） |
| `--set-power-unlock <true\|false>` | 同上，用于高性能模式 |
| `--set-camera-off <true\|false>` | 同上，用于摄像头开关 |
| `--apply-…` | 同样这些设置，由特权任务静默执行 |
| `--install-privileged-tasks` | 仅创建特权计划任务，不改动任何设置 |
| `--uninstall-privileged-tasks` | 删除该任务（需在管理员命令行中运行） |
| `--export-drivers <存档.zip>` | 将驱动程序存储导出为存档（需要管理员权限） |
| `--import-drivers <存档.zip\|文件夹\|文件.inf>` | 将驱动程序加入存储并安装到设备上 |
| `--restart-after <pid>` | 供自更新使用：等待旧进程退出后启动托盘 |

退出码：`0` 成功，`1` 失败，`2` 参数值无法解析。

## 疑难解答

**菜单中缺少部分项目。** 说明这些功能未被该机型的 BIOS 或触控板暴露。

**设置没有生效。** 查看 `%LocalAppData%\HonorPCHelper\HonorPCHelper.log`：每一条被拒绝的 BIOS 命令都会连同错误码一起记录。如果计划任务被删除或 exe 被移动，下一次修改会重新注册它，并弹出一次 UAC 提示。

**菜单中没有“显卡”。** 请启用传感器并检查固件是否支持热切换。性能模式未知、独立显卡正在输出画面或 HUNTER 已启用时，程序不会关闭 NVIDIA 显卡。分享日志前请删除个人信息。

**Fn+P 没有反映在菜单中。** 应用监听 `OemWMIEvent` 事件；若订阅未能启动，原因会记录在日志中。

**F7、F8 或 F12 没有反应。** 这三个键与 Fn+P 依赖同一个 `OemWMIEvent` 订阅，请先在日志中检查订阅是否正常。MagicBook Pro 14 上的事件代码为 `0x287`（麦克风）、`0x288`（摄像头）与 `0x28E`（截图）；若你的机器发送其他代码，请提交 issue 并附上这些代码。

**按下 F8 后画面仍在。** 驱动可能忽略 `CameraStatus`。请在应用中停止视频，或在 Windows 隐私设置中禁止访问摄像头。

**左边缘滑动能调亮度，但没有 OSD。** 说明尚未授予 ACPI-WMI 权限：先修改任意一项硬件设置以创建特权任务，然后再次滑动。

**驱动检查没有任何结果。** 本程序忽略系统代理，但防火墙仍可能拦截 `hihonorcloud.com` 与 `honor.com`。

## 卸载

卸载前请结束单次充满并选择所需的长期阈值。如希望充至 100%，请选择“无限制”。

1. 取消勾选**开机自启动**，然后选择**退出**。
2. 在管理员命令行中执行：`HonorPCHelper.exe --uninstall-privileged-tasks`。
3. 删除 `HKCU\Software\HonorPCHelper`、`%LocalAppData%\HonorPCHelper` 以及 exe 文件。

## 从源码构建

安装 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)，在项目根目录中使用 PowerShell 运行以下命令。

```powershell
.\build.ps1
```

脚本运行测试并生成独立的 `dist\HonorPCHelper.exe` 及 `dist\HonorPCHelper.exe.sha256`。运行 `Get-FileHash .\dist\HonorPCHelper.exe -Algorithm SHA256` 可核对校验和。在 Windows 构建时还会检查界面。

## 捐赠（支持项目）

Honor PC Helper 免费、开源，没有广告与遥测。如果它让你不必再安装 HONOR PC Manager，欢迎支持后续开发——金额随意，完全自愿。

[![Support me on Ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)](https://ko-fi.com/wintego)

---

本项目与荣耀（HONOR）无关，未获其认可或支持。HONOR 与 MagicBook 为各自所有者的商标。
