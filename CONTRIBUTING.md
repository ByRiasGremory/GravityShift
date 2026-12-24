# Contributing to GravityShift

Thank you for your interest in contributing to **GravityShift**!

## Development Setup

1. Install **Windows 10 (1809+) or Windows 11 (x64)**.
2. Install the **.NET 10 SDK** and **Visual Studio 2022/2026** (with the *Windows App SDK / WinUI 3* workload).
3. Clone the repository and open `GravityShift.slnx` (or build via CLI):
   ```powershell
   dotnet build AntigravityAccountSwitcher/AntigravityAccountSwitcher.csproj -c Debug -p:Platform=x64
   ```

## Safety Rules for Contributors

- **Dry-Run Mode** defaults to `true` so development testing never disrupts an active Antigravity Desktop App or Antigravity IDE session.
- Never commit OAuth tokens, `.dat` vault files, `.gsbackup` archives, or personal credentials.
- All UI strings must be added to `Services/LocalizationService.cs` across all 8 supported languages (`TR, EN, DE, RU, ZH, ES, FR, JA`).

## Submitting Pull Requests

1. Fork the repository and create a descriptive feature branch.
2. Ensure `dotnet build -c Release -p:Platform=x64` succeeds with **0 Errors**.
3. Open a Pull Request describing what changed and how it was tested.
