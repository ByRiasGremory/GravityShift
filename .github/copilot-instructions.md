# GitHub Copilot Instructions for GravityShift

Please read and follow [AGENTS.md](../AGENTS.md) before making any changes.

Key rules:
- Preserve `PUBLIC_OSS` zero-telemetry behavior and `AppSettings.IsDryRunMode = true` default.
- Never kill live `Antigravity.exe` or mutate live `%APPDATA%\Antigravity` / `state.vscdb` in tests.
- Add all new UI strings to all 8 languages in `AntigravityAccountSwitcher/Services/LocalizationService.cs`.
- Use `./scripts/publish-release.ps1` for self-contained WinUI 3 packaging so `App.xbf`, `MainWindow.xbf`, `GravityShift.pri`, `Themes/`, `Views/`, and `Assets/` are preserved.
