<div align="center">
  <img src="app_logo.png" alt="TurtleClean Logo" width="128" height="128" />
  <h1>🐢 TurtleClean · 小龟卸载</h1>
  <p><b>一个和 AI（Antigravity）边聊边搓出来的 Windows 卸载 &amp; 清理小工具</b></p>

  <p>
    <img src="https://img.shields.io/badge/Built%20by-Antigravity%20AI-3B82F6?style=flat-square" alt="Built by Antigravity AI" />
    <img src="https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D6?style=flat-square" alt="Windows x64" />
    <img src="https://img.shields.io/badge/Size-~480%20KB-10B981?style=flat-square" alt="Tiny Size" />
    <img src="https://img.shields.io/badge/License-MIT-8B5CF6?style=flat-square" alt="MIT License" />
  </p>
</div>

---

## 这个项目是怎么来的？

这个项目其实是 **Antigravity（AI 助手）** 全程帮我写出来的 ✨

最开始只是吐槽电脑上原来的卸载工具老是有两个毛病：
- 有些软件压根扫不出来；
- 扫出来的软件体积也不对（比如《无畏契约》明明占了三十多 G，注册表里压根没记或者只指着个小小的启动壳）。

于是干脆让 AI 从零用原生 C# / WinForms 搓了一个，结果越聊越上头：加了深色圆角界面、加了全家桶批量卸载、加了全盘安全垃圾清理、加了大文件雷达 / 自启总管 / 文件解锁 / 开发缓存百宝箱，最后还在右下角养了只可以摸头、投喂、转圈的像素小乌龟 🐢

纯属折腾自用 + 顺手分享给朋友，不追求商业软件那么严肃，好用就行！

---

## 都有啥实用功能？

- **软件卸载 & 真实体积统计**：不只看注册表，还会自己去找 Steam / Riot / WeGame（比如国服《无畏契约》）/ Epic / Microsoft Store 以及自定义绿色目录，多线程算真实硬盘占用，虚标太离谱的会标橙色 `!` 提醒你。
- **全家桶一口气清理**：自动把 360、2345、金山、百度、搜狗、腾讯、Adobe 以及同目录、同一天安装的捆绑软件归成组，勾选后按顺序卸完再合并扫一次残留。
- **全盘安全清理**：扫描各个盘的回收站、临时文件、浏览器网页缓存、更新缓存和崩溃日志（已避开游戏/模拟器着色器缓存，绝不碰个人文档和浏览器密码）。
- **小龟百宝箱（4 合 1）**：
  - **大文件透视雷达**：几秒揪出每个盘最占空间的 Top 100 大文件；
  - **开机自启总管**：可逆开关，禁用后随时能一键恢复；
  - **文件占用解锁器**：把删不掉的文件拖进去，秒查是谁锁住了它；
  - **开发缓存清理**：顺手清掉 `npm / pnpm / pip / uv / NuGet / Cargo / Go / VS Code` 这些吃盘大户。
- **后悔药机制**：删残留默认优先进回收站，删注册表前自动导出 `.reg` 备份，不怕手滑。
- **右下角互动小乌龟**：左键摸头、右键投喂、双击转圈，清得越多还能升级称号～

---

## 直接下载用

去 [Releases 页面](https://github.com/moumougui/TurtleClean/releases) 下就行：
- **`TurtleClean_Setup_v1.2.exe`**：安装包，装完会自动建桌面快捷方式；
- **`TurtleClean.exe`**：单文件绿色版，480 KB，Windows 10/11 直接双击运行（无需装任何运行库）。

> 注：因为是个人用 AI 编译的免费小工具，没有买商业签名证书，首次运行如果遇到 Windows SmartScreen 蓝框提示，点「更多信息 → 仍要运行」即可，不放心也可以直接看源码自己编。

---

## 自己编译（不用装 VS）

直接用 Windows 自带的 `.NET Framework 4.x` 编译器就能编：

```powershell
# 编译绿色单文件版
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1

# 编译并打包安装程序
powershell -NoProfile -ExecutionPolicy Bypass -File .\Installer\build_setup.ps1
```

---

## 致谢 & 协议

- 代码与界面由 **Antigravity AI** 编写，创意与测试来自 [@moumougui](https://github.com/moumougui)
- 开源协议：[MIT License](LICENSE)，随便拿去用、随便改！
