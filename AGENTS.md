# AGENTS.md — AI Coding Agent Guide for GravityShift

This file provides structured context, architecture rules, and safety boundaries for AI coding assistants (Antigravity, Claude, GitHub Copilot, Cursor, Codex, etc.) working on **GravityShift**.

## 1. Project Identity & Scope
- **What GravityShift IS:** A free, MIT-licensed open-source Windows 10/11 (`.NET 10 / WinUI 3`) companion utility created by **Hasan Berat Yıldız** (`https://www.beratyildiz.com.tr`) under **HBY Software** (`https://www.hby.biz`). Users bring their own existing Antigravity accounts to store them in a local **Windows DPAPI** vault, monitor real-time 5-hour & weekly effective quotas (`min(5h, weekly)`), and switch accounts safely across **Antigravity Desktop App** and **Antigravity IDE**.
- **What GravityShift IS NOT:** GravityShift **does NOT sell** AI services, LLM API credits, tokens, or paid subscriptions, and is **not affiliated with or endorsed by Google or the Antigravity team**.
- **Edition (`PUBLIC_OSS`):** This public repository compiles with `PUBLIC_OSS` defined in `AntigravityAccountSwitcher.csproj`. In `PUBLIC_OSS` mode:
  - Runs 100% locally with **zero telemetry**.
  - Tracks software updates exclusively via **GitHub Releases API** (`AppUpdateService.cs`).
  - Official installer downloads, interactive demo, and 8-language video walkthroughs are hosted at `https://gravity-shift.que.ink`.

## 2. Clean Architecture / MVVM Layout
All source code lives under `AntigravityAccountSwitcher/`:
- `Core/Models/` — Data models (`AccountProfile`, `AppSettings`, `QuotaModels`, `DesktopSessionStatus`, `ActivityLogEntry`, `UsageSample`, `EncryptedBackupModels`).
- `Core/Constants/` — OAuth scopes (`AntigravityConstants.StandardScopes`, including required `https://www.googleapis.com/auth/aicode`), endpoints, and model family rules.
- `Services/` — Pure business logic & OS integrations:
  - `VaultService.cs`: Windows DPAPI (`ProtectedData`) encrypted local storage (`%LOCALAPPDATA%\GravityShift\vault.dat`).
  - `OAuthService.cs`: Loopback PKCE OAuth, token refresh, and `aicode` scope pre-flight validation.
  - `QuotaService.cs`: Real-time 5-hour + weekly quota polling across 7 model families (`Neon, Carbon, Helium, Hydrogen, Flash, Claude 5.5, Image/Nano`) with `min(5h, weekly)` effective quota and `VALIDATION_REQUIRED` / dead-account detection.
  - `AntigravityPathDetector.cs`: Auto-detection of both Antigravity Desktop App (`Antigravity.exe` + `%APPDATA%\Antigravity`) and Antigravity IDE (`Antigravity IDE.exe` + `state.vscdb`), disambiguated via `product.json`.
  - `AntigravityIdeStateDbService.cs`: Pure C# SQLite (`Microsoft.Data.Sqlite`) + Protobuf wire helper for IDE `state.vscdb` (`antigravityUnifiedStateSync.oauthToken`, `jetskiStateSync.agentManagerInitState`, `antigravityAuthStatus`, `antigravityOnboarding`) with `BEGIN IMMEDIATE` + `wal_checkpoint(TRUNCATE)`.
  - `AntigravityInjectionService.cs`: Dual-target atomic switcher (`Both`, `DesktopAppOnly`, `IdeOnly`) with automatic backups (including `-wal`/`-shm`), rollback on failure, and isolated Dry-Run sandbox.
  - `EncryptedBackupService.cs`: Portable `.gsbackup` archives (PBKDF2-SHA256 + AES-256-GCM).
  - `LocalizationService.cs`: Runtime dynamic 8-language localization (`tr-TR, en-US, de-DE, ru-RU, zh-CN, es-ES, fr-FR, ja-JP`).
  - `AppUpdateService.cs`: Dual-channel updater (`#if PUBLIC_OSS` → GitHub Releases API + SHA-256 verification + silent Inno Setup launch).
- `ViewModels/` — `CommunityToolkit.Mvvm` observable ViewModels (`MainViewModel`, `DashboardViewModel`, `AccountCardViewModel`, `AnalyticsViewModel`, `SettingsViewModel`, `AddAccountViewModel`).
- `Views/` & `Themes/` & `Controls/` — WinUI 3 XAML pages, `DarkTheme.xaml` / `LightTheme.xaml`, and `PagePreloader`.

## 3. Mandatory Safety Rules for AI Agents
1. **Never disrupt a live Antigravity session during development/testing:** Never kill `Antigravity.exe` / `Antigravity IDE.exe` or modify live `%APPDATA%\Antigravity` / `state.vscdb` in automated tests. Always keep `AppSettings.IsDryRunMode = true` and `ConfirmBeforeLiveSwitch = true` as defaults.
2. **WinUI 3 Unpackaged Build Rule:** WinUI 3 (`WindowsAppSDKSelfContained=true`) requires physical `.xbf`, `.pri`, and `Assets\` files beside `GravityShift.exe`. Never ship `PublishSingleFile=true` without preserving WinUI 3 XBF/PRI assets; always use `scripts/publish-release.ps1`.
3. **8-Language Localization Parity:** Every new UI string must be added to all 8 language dictionaries in `Services/LocalizationService.cs` — never hardcode user-facing text in XAML or ViewModels.
4. **Zero Secret Leaks:** Never commit `.dat` vault files, `.gsbackup` archives, OAuth refresh tokens, or API keys.

## 4. Build & Verification Commands
```powershell
# Debug build
dotnet build AntigravityAccountSwitcher/AntigravityAccountSwitcher.csproj -c Debug -p:Platform=x64

# Release build (PUBLIC_OSS)
dotnet build AntigravityAccountSwitcher/AntigravityAccountSwitcher.csproj -c Release -p:Platform=x64

# Complete WinUI 3 self-contained Release bundle (copies XBF/PRI/Assets)
./scripts/publish-release.ps1
```
