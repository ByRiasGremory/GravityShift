<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/gravityshift-logo-dark.svg">
  <source media="(prefers-color-scheme: light)" srcset="docs/assets/gravityshift-logo-light.svg">
  <img alt="GravityShift by HBY Software" src="docs/assets/gravityshift-logo-dark.svg" width="420">
</picture>

<br />

**Antigravity Account Switcher & Multi-Model Quota Command Center for Windows 10/11**

[![Official Download](https://img.shields.io/badge/Download-gravity--shift.que.ink-00F0FF?style=for-the-badge&logo=windows&logoColor=0B0F19)](https://gravity-shift.que.ink/download)
[![Interactive Demo & Video](https://img.shields.io/badge/Watch%20Demo%20Video-8%20Languages-8B5CF6?style=for-the-badge&logo=youtube&logoColor=white)](https://gravity-shift.que.ink/demo)
[![License: MIT](https://img.shields.io/badge/License-MIT-10B981?style=for-the-badge)](LICENSE)

<p>
  <strong>🌐 Languages:</strong>
  <b>English</b> ·
  <a href="docs/i18n/README.tr.md">Türkçe</a> ·
  <a href="docs/i18n/README.de.md">Deutsch</a> ·
  <a href="docs/i18n/README.ru.md">Русский</a> ·
  <a href="docs/i18n/README.zh.md">中文 (简体)</a> ·
  <a href="docs/i18n/README.es.md">Español</a> ·
  <a href="docs/i18n/README.fr.md">Français</a> ·
  <a href="docs/i18n/README.ja.md">日本語</a>
</p>

<img src="docs/assets/gravityshift-banner.png" alt="GravityShift Cover Banner" width="100%" />

</div>

---

> **Important Disclaimer & EULA:** GravityShift **does NOT sell** AI services, LLM API credits, tokens, or paid subscriptions, and is **not affiliated with or endorsed by Google or the Antigravity team**. It is an independent, free, MIT open-source Windows 10/11 desktop companion where you manage your own existing Antigravity accounts locally. **HBY Software & Hasan Berat Yıldız bear zero liability** if Google or any third-party provider restricts or terminates an account due to unusual usage, abuse, illegal activity, or violation of third-party terms — see [EULA.md](EULA.md) and [Terms of Service](https://gravity-shift.que.ink/terms).

## Official Download, Editions & Verification

Download the latest Windows 10/11 (x64) self-contained installer directly from our official Download Center (**no .NET or Windows SDK installation required for end users**):

👉 **[Download GravityShift Official Installer (`gravity-shift.que.ink/download`)](https://gravity-shift.que.ink/download)**

> **Edition Difference — GravityShift Cloud:**
> - **Official Website Edition (`gravity-shift.que.ink/download`):** Includes **GravityShift Cloud** (encrypted multi-PC vault sync, OAuth 2.0 PKCE pairing, web portal, remote wipe, and cloud auto-updates). **GravityShift Cloud is exclusively active in builds downloaded from our official website.**
> - **GitHub Open-Source Edition (`PUBLIC_OSS` — this repository):** Runs **100% locally** on Windows DPAPI with **zero telemetry** and tracks updates via GitHub Releases.

- Includes **SHA-256 checksum** and **VirusTotal scan report** for every release.
- **Chrome / Windows SmartScreen Note:** Because GravityShift is an independent release without a commercial EV code-signing certificate yet, Chrome may occasionally show *"Uncommon download"* or Windows SmartScreen may show *"Windows protected your PC"*. The installer is 100% clean — click **Keep → Keep anyway** (Chrome) or **More info → Run anyway** (SmartScreen), and verify the SHA-256 hash on the download page.

---

## In-App Screenshots

| Control Deck & 7-Model Quota Matrix | Dual Switch (Antigravity Desktop App + IDE) |
| :---: | :---: |
| ![Dashboard & Quota Matrix](docs/assets/screenshots/screen-dashboard-quota.png) | ![Dual App & IDE Account Switch](docs/assets/screenshots/screen-dual-app-ide-switch.png) |
| **Smart Validation & Dead-Account Detection** | **GravityShift Cloud Web Portal *(Official Website Edition)*** |
| ![Validation & Recovery](docs/assets/screenshots/screen-validation-guide.png) | ![GravityShift Cloud Portal](docs/assets/screenshots/screen-cloud-portal.png) |

---

## Product Video Walkthrough & Interactive Demo

Click below to watch the full 1080p walkthrough (available in **8 languages**) showing dual **Antigravity Desktop App + Antigravity IDE** switching, real-time quota tracking, and setup:

<div align="center">
  <a href="https://gravity-shift.que.ink/demo?lang=en">
    <img src="docs/assets/demo-poster-en.jpg" alt="Watch GravityShift Official Demo Video" width="88%" />
  </a>
  <br />
  <a href="https://gravity-shift.que.ink/demo?lang=en"><strong>▶ Watch Full Video & Interactive Demo on gravity-shift.que.ink/demo</strong></a>
</div>

---

## Key Capabilities

| Feature | Description |
| :--- | :--- |
| **Dual-Target Switching (App + IDE)** | Switch accounts seamlessly in **Antigravity Desktop App** (`app_storage.json`), **Antigravity IDE** (`state.vscdb` SQLite + Protobuf), or **Both** simultaneously — with atomic writes, automatic backups, and rollback safety. |
| **7-Model Real-Time Quota Matrix** | Tracks effective remaining quota (`min(5h, weekly)`) and reset timers across **Gemini Neon, Carbon, Helium, Hydrogen, Flash, Claude 5.5, and Image/Nano**, plus `VALIDATION_REQUIRED` and revoked account detection. |
| **Windows DPAPI Hardware Vault** | Credentials are encrypted locally with Windows DPAPI bound to your Windows user profile. This `PUBLIC_OSS` build sends **zero telemetry**. |
| **Safe Dry-Run Mode** | Enabled by default so you can inspect paths and token freshness in an isolated sandbox before touching live Antigravity sessions. |
| **Encrypted `.gsbackup` Archives** | Export & restore your vault and settings with passphrase-derived **PBKDF2-SHA256 + AES-256-GCM** encryption. |
| **Usage Analytics & System Tray** | Optional Windows startup + tray mode with daily/hourly usage charts, CSV export, and background token keep-alive. |
| **8 Languages + Dark/Light Themes** | TR, EN, DE, RU, ZH, ES, FR, JA with automatic OS language and theme detection on first launch. |
| **GitHub Releases Auto-Updater** | Built-in `PUBLIC_OSS` updater checks GitHub Releases, verifies SHA-256 checksums, and installs updates cleanly. |

---

## For AI Coding Agents

If you are an AI coding assistant (Antigravity, Claude, GitHub Copilot, Cursor, Codex, etc.), please read:
- **[AGENTS.md](AGENTS.md)** — Complete architecture map, safety rules (`IsDryRunMode = true`, SQLite WAL protocol, WinUI 3 XBF/PRI rules, 8-language parity), and build commands.
- **[llms.txt](llms.txt)** — Machine-readable product identity and official links.

---

## Building from Source (Developers)

> **Important SDK Requirement:** To compile GravityShift from source without XAML / `.xbf` / `.pri` build errors, **none of the required SDKs below may be missing**:
> - **OS:** Windows 10 (1809+) or Windows 11 (x64)
> - **.NET 10 SDK (x64):** [dotnet.microsoft.com](https://dotnet.microsoft.com/) (`dotnet --version` ≥ `10.0`)
> - **Windows 10/11 SDK (`10.0.19041.0` or newer)** & **Windows App SDK (WinUI 3)** build tools (Visual Studio *".NET desktop development"* + *"Windows application development"* workloads)
>
> *If you only want to use the app without installing SDKs, download the ready-to-run self-contained installer from [gravity-shift.que.ink/download](https://gravity-shift.que.ink/download).*

```powershell
# Debug build
dotnet build AntigravityAccountSwitcher/AntigravityAccountSwitcher.csproj -c Debug -p:Platform=x64

# Self-contained WinUI 3 Release bundle (includes XBF, PRI & Assets)
./scripts/publish-release.ps1
```

---

<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/hby-software-dark.svg">
  <source media="(prefers-color-scheme: light)" srcset="docs/assets/hby-software-light.svg">
  <img alt="HBY Software — Digital Solutions & Engineering" src="docs/assets/hby-software-dark.svg" width="210">
</picture>

<br />

Developed by **Hasan Berat Yıldız** ([www.beratyildiz.com.tr](https://www.beratyildiz.com.tr)) — **HBY Software** ([www.hby.biz](https://www.hby.biz))<br />
Official Site: [gravity-shift.que.ink](https://gravity-shift.que.ink) · Docs: [gravity-shift.que.ink/docs](https://gravity-shift.que.ink/docs) · [EULA & Liability Disclaimer](EULA.md) · License: [MIT](LICENSE)

</div>
