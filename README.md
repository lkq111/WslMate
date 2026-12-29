# WslMate

一个轻量的 Windows 托盘工具，用来查看和管理 WSL2 的状态、进程与磁盘占用，也可以在确认后关闭或重启 WSL。

[界面预览](#界面预览) · [从源码构建](#从源码构建) · [许可证](LICENSE)

## 使用 WSL 开发时，常会遇到这些事

在 Windows 上使用 WSL2 跑 AI CLI、开发服务或长时间任务时，任务管理器通常只显示一个整体的 `vmmemWSL`，不容易看出里面具体哪些进程在占用资源。终端窗口关掉了，后台任务却可能还在运行；临时文件和缓存越积越多时，也很难快速找到占空间的目录。要把资源还给 Windows，常常还得切回终端执行 `wsl --shutdown`，而这会结束整个 WSL 环境里的任务。

WslMate 把这些常用检查和操作放进系统托盘：先查看状态和占用，再决定要不要结束某个进程、清理已识别的缓存，或关闭 WSL。它是一个原生 WinForms 小程序，不需要额外安装 .NET SDK、Electron 或第三方运行时；Windows 自带的 `csc.exe` 就能从源码构建。

## 界面预览

| 托盘快捷卡片 | 内存与进程 |
| :---: | :---: |
| <img src="docs/screenshots/popup.png" alt="托盘快捷卡片" width="260" /> | <img src="docs/screenshots/processes.png" alt="内存与进程" width="520" /> |

| 磁盘与清理 | 项目与设置 |
| :---: | :---: |
| <img src="docs/screenshots/disk.png" alt="磁盘与清理" width="420" /> | <img src="docs/screenshots/projects.png" alt="项目与设置" width="420" /> |

## 可以做什么

- **查看 WSL 状态**：托盘图标随内存占用变化；快捷卡片显示 WSL 状态、内存、虚拟磁盘实际占用、常见活动工具和最近打开的目录。
- **查看和结束进程**：按进程名或命令行搜索，按内存或 CPU 平均占用排序；结束前会再次核对 PID 对应的进程信息，并报告进程是否实际退出。
- **检查磁盘占用**：查看 WSL 文件系统空间、可清理缓存和大目录。大目录扫描遇到无权限访问的目录时，会标出结果可能不完整。
- **清理缓存和临时文件**：选择要清理的项目后再确认；`/tmp` 仅清理已识别的白名单项，不会把未知目录或项目目录当作垃圾删除。
- **关闭或重启 WSL**：操作前会检查 OpenCode、Codex、Claude、Gemini、Ollama、Aider 和 tmux 等常见工具或会话，并列出检测结果供确认。
- **快速打开项目**：查看最近使用的默认发行版目录，并通过 VS Code 或资源管理器打开。

### 托盘操作

| 操作 | 效果 |
| :--- | :--- |
| 左键单击托盘图标 | 打开快捷卡片，查看状态和最近目录 |
| 右键单击托盘图标 | 打开控制中心、重启 WSL、设置开机启动或退出托盘 |

在右键菜单中启用「开机自动启动」，WslMate 就会随 Windows 登录启动。控制中心关闭时会释放界面资源，托盘监控仍会继续运行。

## 自动探测与资源显示

WslMate 从 Windows 注册表读取当前默认 WSL2 发行版和对应的 `ext4.vhdx` 路径，并尝试定位 VS Code。需要显示 WSL 主目录时才读取 `$HOME`；如果 WSL 尚未启动，不会仅为探测主目录而启动它。

磁盘页显示 VHDX 文件在宿主机上的实际占用，而不是只显示逻辑长度。该数值可能与 WSL 内部文件系统已用空间不同；执行 `fstrim` 后，VHDX 是否缩小还取决于 `.wslconfig` 中的 `sparseVhd` 设置。

## 系统要求与限制

- Windows 10 / 11 和 WSL2。当前仓库暂未提供预编译 Release；按下方步骤构建 `WslTray.exe` 后即可运行。
- 当前管理默认的一个 WSL2 发行版，不提供多发行版切换。
- 关机前的提醒基于已识别的常见工具和 tmux；其他程序或自定义后台任务不一定能被识别。需要关闭前仍应确认没有重要任务运行。
- 清理 APT 缓存、释放 Linux 文件缓存、执行 `fstrim` 等系统级操作需要 WSL 中配置可用的 `sudo` 权限。缓存回收不会结束应用进程，短时间内也可能增加后续磁盘读取。
- 未启用 `sparseVhd` 时，`fstrim` 不一定会让 VHDX 文件变小；需要时可使用 `diskpart` 或 `Optimize-VHD` 手动压缩。

## 从源码构建

项目没有第三方代码依赖。Windows 自带的 .NET Framework 编译器 `csc.exe` 即可完成构建，不需要安装 Visual Studio 或 .NET SDK。

在项目目录运行：

```bat
build.bat
```

也可以在 PowerShell 中手动编译：

```powershell
& "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe" `
  /nologo /target:winexe /optimize+ /codepage:65001 `
  /win32icon:app.ico /out:WslTray.exe `
  /reference:System.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll `
  Core.cs Controls.cs MonitorForm.cs WslTray.cs
```

## 项目结构

```text
Core.cs         # WSL 探测、进程与磁盘信息、清理和配置
Controls.cs     # 自绘界面控件
MonitorForm.cs  # 内存与进程、磁盘与清理、项目与设置
WslTray.cs      # 托盘图标、快捷卡片、菜单与程序入口
build.bat       # 一键构建脚本
app.ico         # 应用图标
```

## 参考项目

设计和功能调研时参考过以下 WSL 托盘与管理工具的公开思路。WslMate 为独立实现，没有复制这些项目的代码。

- [ideaconnect/wsl-tray](https://github.com/ideaconnect/wsl-tray) — WSL2 托盘状态指示与一键关闭
- [owu/wsl-dashboard](https://github.com/owu/wsl-dashboard) — 基于 Rust 和 Slint 的 WSL 管理面板
- [ryan-haver/wsl-tamer](https://github.com/ryan-haver/wsl-tamer) — WSL2 资源与发行版管理工具
- [derekbsnider/WSLTux](https://github.com/derekbsnider/WSLTux) — WSL 发行版状态托盘工具

## 许可证

本项目使用 [MITNC-1.1（MIT + No Capture License）](LICENSE)。它不是标准 MIT 许可证，也不是 OSI 认可的开源许可证；完整许可范围以 LICENSE 文件为准。该协议按其中定义的条件保留对特定机构及用途的权利，并非对所有个人使用 Claude 的一概禁令。使用、修改或分发前，请阅读完整条款。协议文本来自 [the-shop/mitnc](https://github.com/the-shop/mitnc)，本项目仅替换了版权声明。
