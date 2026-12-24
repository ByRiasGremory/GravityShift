<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="../assets/gravityshift-logo-dark.svg">
  <source media="(prefers-color-scheme: light)" srcset="../assets/gravityshift-logo-light.svg">
  <img alt="GravityShift by HBY Software" src="../assets/gravityshift-logo-dark.svg" width="420">
</picture>

<br />

**Windows 10/11 平台 Antigravity 多账号切换与全模型配额指挥中心**

[![官方下载](https://img.shields.io/badge/官方下载-gravity--shift.que.ink-00F0FF?style=for-the-badge&logo=windows&logoColor=0B0F19)](https://gravity-shift.que.ink/download?lang=zh)
[![产品视频与演示](https://img.shields.io/badge/产品演示视频-8种语言-8B5CF6?style=for-the-badge&logo=youtube&logoColor=white)](https://gravity-shift.que.ink/demo?lang=zh)
[![MIT 协议](https://img.shields.io/badge/协议-MIT-10B981?style=for-the-badge)](../../LICENSE)

<p>
  <strong>🌐 语言：</strong>
  <a href="../../README.md">English</a> ·
  <a href="README.tr.md">Türkçe</a> ·
  <a href="README.de.md">Deutsch</a> ·
  <a href="README.ru.md">Русский</a> ·
  <b>中文 (简体)</b> ·
  <a href="README.es.md">Español</a> ·
  <a href="README.fr.md">Français</a> ·
  <a href="README.ja.md">日本語</a>
</p>

<img src="../assets/gravityshift-banner.png" alt="GravityShift Banner" width="100%" />

</div>

---

> **重要声明：** GravityShift **不出售**任何 AI 服务、API 额度、Token 或付费订阅，与 Google 及 Antigravity 官方团队无任何关联。它是一款面向 Windows 10/11 的免费开源（MIT）桌面辅助工具，用于本地安全管理您自有的 Antigravity 账号。

## 官方下载与安全校验

👉 **[下载 GravityShift 安装包 (`gravity-shift.que.ink/download`)](https://gravity-shift.que.ink/download?lang=zh)**

- 每个版本均提供 **SHA-256 校验值** 与 **VirusTotal 安全报告**。
- **Chrome / Windows SmartScreen 提示说明：** 由于独立开源软件尚未购买商业 EV 代码签名证书，Chrome 可能提示*“不常见下载”*，SmartScreen 可能提示拦截。安装包 100% 安全无害：在 Chrome 中点击 **保留 → 仍然保留**，在 Windows 中点击 **更多信息 → 仍要运行**。

## 产品演示视频与交互体验

👉 **[观看 1080p 中文视频与交互式演示 (`gravity-shift.que.ink/demo?lang=zh`)](https://gravity-shift.que.ink/demo?lang=zh)**

## 核心特性
- **双端账号切换（Desktop App + Antigravity IDE）：** 一键切换桌面端（`app_storage.json`）与 IDE（`state.vscdb`），支持自动备份与安全回滚。
- **7 大模型家族配额矩阵：** 实时追踪 **Gemini Neon、Carbon、Helium、Hydrogen、Flash、Claude 5.5 与 Image/Nano** 的 `min(5小时, 每周)` 有效剩余配额。
- **Windows DPAPI 硬件保险库与 `.gsbackup`：** 开源版（`PUBLIC_OSS`）**零遥测**，支持 PBKDF2-SHA256 + AES-256-GCM 加密备份。
- **AI 编程代理指南：** 请参阅 [AGENTS.md](../../AGENTS.md) 与 [llms.txt](../../llms.txt)。

## 从源码构建
```powershell
dotnet build AntigravityAccountSwitcher/AntigravityAccountSwitcher.csproj -c Debug -p:Platform=x64
./scripts/publish-release.ps1
```


> **GravityShift Cloud 说明：** 云端多端同步功能**仅在官方网站 [gravity-shift.que.ink/download](https://gravity-shift.que.ink/download?lang=zh) 下载的正式安装包中激活**。GitHub 开源版（PUBLIC_OSS）为 100% 纯本地离线运行。
> **源码编译 SDK 要求：** 请确保完整安装 **.NET 10 SDK (x64)**、**Windows 10/11 SDK (10.0.19041.0+)** 及 **Windows App SDK (WinUI 3)** 工具链，缺少任一 SDK 将导致编译失败。

| 控制面板与配额矩阵 | App + IDE 双端切换 |
| :---: | :---: |
| ![Dashboard](../assets/screenshots/screen-dashboard-quota.png) | ![App + IDE](../assets/screenshots/screen-dual-app-ide-switch.png) |

---
<div align="center">
开发者：**Hasan Berat Yıldız** ([www.beratyildiz.com.tr](https://www.beratyildiz.com.tr)) — **HBY Software** ([www.hby.biz](https://www.hby.biz)) · [MIT 协议](../../LICENSE)
</div>
