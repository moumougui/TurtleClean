<div align="center">
  <img src="app_logo.png" alt="TurtleClean Logo" width="128" height="128" />
  <h1>TurtleClean · 小龟卸载</h1>
  <p><b>轻量、零依赖、原生 64 位 Windows 增强卸载、真实体积分析与全盘清理工具</b></p>

  <p>
    <img src="https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011%20x64-0078D6?style=flat-square&logo=windows" alt="Windows x64" />
    <img src="https://img.shields.io/badge/Runtime-.NET%20Framework%204.x%20(Built--in)-512BD4?style=flat-square" alt=".NET Framework 4.x" />
    <img src="https://img.shields.io/badge/License-MIT-10B981?style=flat-square" alt="MIT License" />
    <img src="https://img.shields.io/badge/Version-v1.2.0-3B82F6?style=flat-square" alt="Version v1.2.0" />
  </p>
</div>

---

## 为什么做 TurtleClean？

传统的 Windows 卸载工具通常存在两个痛点：
1. **部分软件扫不出来**：很多绿色便携软件、独立游戏平台（Steam / WeGame / Riot / Epic）托管的游戏或隐藏组件，不会出现在标准注册表卸载列表中。
2. **显示占用空间严重失真**：例如《无畏契约》等大型软件，卸载注册表项往往没有填写 `InstallLocation` 和 `EstimatedSize`，或仅指向一个几十 MB 的启动器/卸载壳目录，导致传统卸载工具显示的体积与实际几十 GB 的硬盘占用相差甚远。

**TurtleClean（小龟卸载）** 从零使用原生 C# / WinForms + Win32 API 构建，单文件仅约 **480 KB**，无需安装任何额外运行库，开箱即用。

---

## 核心特性

### 1. 多源程序发现 + 真实磁盘体积统计
- **全源扫描**：原生 64 位视角同时扫描 64/32 位 `HKLM` / `HKCU` 卸载项、Microsoft Store (UWP) 应用，并专项解析 **Riot Client**、**Tencent / WeGame（如《无畏契约》）**、**Steam (`libraryfolders.vdf` + `appmanifest_*.acf`)**、**Epic Games** 以及用户自定义的**绿色/便携软件目录**。
- **高速真实体积引擎**：调用 Win32 `FindFirstFileExW`（`FIND_FIRST_EX_LARGE_FETCH`）多线程递归统计真实硬盘占用（自动跳过 NTFS 符号链接/联接点，防止死循环与重复计算），并在列表中对比**「实际磁盘大小 vs 注册表大小」**，自动橙色高亮标注体积虚标项。
- **精确下载/安装时间**：综合注册表 `InstallDate`、Steam `LastUpdated` 与真实目录创建时间展示软件安装时间。

### 2. 深度卸载与「安全后悔药」
- **原厂卸载 + 子进程树跟踪**：调用原厂卸载程序（或 `Remove-AppxPackage`）并等待主进程及派生子进程退出后自动扫描残留。
- **全方位残留清理**：扫描关联本体目录、`AppData` / `ProgramData`（含安全的二级厂商子目录）、快捷方式、开机自启项（`Run` / `RunOnce`）、第三方 Windows 计划任务及注册表配置。
- **清理前占用进程检测**：通过 `QueryFullProcessImageNameW` 自动检测并提示结束正在占用目标目录的进程；无法立即删除的文件自动标记 `MoveFileExW` 重启删除。
- **安全后悔药**：支持**「优先移入回收站」**与**「删除注册表前自动导出 `.reg` 备份」**（保存至 `%LOCALAPPDATA%\TurtleClean\RegBackups`），手滑也能一键还原。

### 3. 全家桶 / 捆绑软件一键批量清理
- 自动识别 **360 全家桶、2345 全家桶、金山/猎豹、百度、搜狗、腾讯/WeGame、Adobe** 等品牌家族，以及**共享同一安装父目录**、**同厂商**和**同一天安装（同期捆绑）**的软件组。
- 智能排程：将带内核保护的安全软件主程序排在同家族队列最后卸载，优先尝试静默卸载参数，并在全部完成后**合并做一次统一的深度残留扫描**。

### 4. 多盘安全垃圾清理
- 可视化展示本机所有固定分区（`C:`、`D:`、`E:` ...）的容量进度条与剩余空间。
- 严格区分**「安全推荐（默认勾选）」**（用户/系统临时文件、Windows 更新缓存、崩溃日志、浏览器网页缓存、各盘回收站、过期 `.tmp/.dmp`）与**「按需可选（默认不勾选）」**（显卡着色器缓存、缩略图缓存），自动保护游戏/模拟器着色器缓存（如 Steam / Cemu `shaderCache`）与所有个人文档、浏览器密码和登录态。

### 5. 小龟百宝箱（4 合 1 效率工具）
- **大文件透视雷达**：高速扫描任意磁盘或目录的 Top 100 巨型文件，一眼定位空间杀手。
- **开机自启总管（可逆开关）**：管理注册表 `Run` 与启动文件夹，支持**一键禁用与随时恢复**。
- **文件占用解锁器**：基于 Windows 原生 `Restart Manager (rstrtmgr.dll)`，直接拖入删不掉的文件或目录，秒查占用进程并一键解锁。
- **开发缓存清理**：一键扫描并清理 `npm / pnpm / yarn / pip / uv / NuGet / Gradle / Maven / Cargo / Go / VS Code` 缓存。

### 6. 现代 Fluent 界面 & 可互动小龟宠物
- 支持深色/浅色双主题切换、高清应用图标自动提取、高 DPI 自适应排版与平滑水波纹点击动效。
- 右下角常驻一只纯抠图**互动像素小乌龟**（左键摸头、右键投喂、双击转圈），随累计释放空间自动升级成长称号！

---

## 下载使用

直接前往 [Releases 页面](https://github.com/moumougui/TurtleClean/releases) 下载：
- **`TurtleClean_Setup_v1.2.exe`**：完整图形化安装程序（自动创建桌面/开始菜单快捷方式与卸载项，推荐给普通用户）；
- **`TurtleClean.exe`**：单文件绿色便携版（双击即可运行）。

> **系统要求**：Windows 10 / 11（64 位），自带 .NET Framework 4.8 即可运行，无需额外安装运行库。

---

## 从源码一键编译（零 SDK 依赖）

无需安装 Visual Studio 或 .NET SDK！直接使用 Windows 系统内置的 .NET Framework 4.x C# 编译器即可完成编译：

```powershell
# 仅编译单文件主程序 TurtleClean.exe
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1

# 编译主程序并打包自包含安装程序 TurtleClean_Setup_v1.2.exe
powershell -NoProfile -ExecutionPolicy Bypass -File .\Installer\build_setup.ps1
```

---

## 开源协议

本项目基于 [MIT License](LICENSE) 开源。
