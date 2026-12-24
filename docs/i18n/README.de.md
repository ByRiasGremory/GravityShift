<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="../assets/gravityshift-logo-dark.svg">
  <source media="(prefers-color-scheme: light)" srcset="../assets/gravityshift-logo-light.svg">
  <img alt="GravityShift by HBY Software" src="../assets/gravityshift-logo-dark.svg" width="420">
</picture>

<br />

**Antigravity Kontowechsler & Multi-Modell-Quoten-Kommandozentrale für Windows 10/11**

[![Offizieller Download](https://img.shields.io/badge/Download-gravity--shift.que.ink-00F0FF?style=for-the-badge&logo=windows&logoColor=0B0F19)](https://gravity-shift.que.ink/download?lang=de)
[![Demo-Video](https://img.shields.io/badge/Demo%20Video-8%20Sprachen-8B5CF6?style=for-the-badge&logo=youtube&logoColor=white)](https://gravity-shift.que.ink/demo?lang=de)
[![Lizenz: MIT](https://img.shields.io/badge/Lizenz-MIT-10B981?style=for-the-badge)](../../LICENSE)

<p>
  <strong>🌐 Sprachen:</strong>
  <a href="../../README.md">English</a> ·
  <a href="README.tr.md">Türkçe</a> ·
  <b>Deutsch</b> ·
  <a href="README.ru.md">Русский</a> ·
  <a href="README.zh.md">中文 (简体)</a> ·
  <a href="README.es.md">Español</a> ·
  <a href="README.fr.md">Français</a> ·
  <a href="README.ja.md">日本語</a>
</p>

<img src="../assets/gravityshift-banner.png" alt="GravityShift Banner" width="100%" />

</div>

---

> **Hinweis:** GravityShift verkauft **KEINE** KI-Dienste, API-Guthaben, Tokens oder kostenpflichtigen Abonnements und steht in keiner Verbindung zu Google oder dem Antigravity-Team. Es ist ein kostenloses, quelloffenes (MIT) Windows-10/11-Begleitprogramm für Ihre eigenen Antigravity-Konten.

## Offizieller Download & Prüfung

👉 **[GravityShift-Installer herunterladen (`gravity-shift.que.ink/download`)](https://gravity-shift.que.ink/download?lang=de)**

- Jede Veröffentlichung enthält eine **SHA-256-Prüfsumme** und einen **VirusTotal-Bericht**.
- **Chrome / SmartScreen-Hinweis:** Da noch kein kommerzielles EV-Code-Signing-Zertifikat vorliegt, zeigen Chrome (*„Ungewöhnlicher Download“*) oder Windows SmartScreen gelegentlich eine Warnung an. Die Datei ist 100 % sauber — wählen Sie **Behalten → Trotzdem behalten** bzw. **Weitere Informationen → Trotzdem ausführen**.

## Produktvideo & Interaktive Demo

👉 **[Offizielles Video & Interaktive Demo ansehen (`gravity-shift.que.ink/demo?lang=de`)](https://gravity-shift.que.ink/demo?lang=de)**

## Hauptfunktionen
- **Dual-Ziel-Kontowechsel (Desktop App + IDE):** Schaltet Konten in der **Antigravity Desktop App** (`app_storage.json`), der **Antigravity IDE** (`state.vscdb`) oder beiden gleichzeitig mit automatischem Backup um.
- **7-Modell-Quotenmatrix:** Effektive Restquote (`min(5h, wöchentlich)`) für **Gemini Neon, Carbon, Helium, Hydrogen, Flash, Claude 5.5 und Image/Nano**.
- **Windows DPAPI Tresor & `.gsbackup`:** Lokale Hardware-Verschlüsselung, null Telemetrie im `PUBLIC_OSS`-Build und PBKDF2-SHA256 + AES-256-GCM Backups.
- **Für KI-Agenten:** Siehe [AGENTS.md](../../AGENTS.md) und [llms.txt](../../llms.txt).

## Selbst kompilieren
```powershell
dotnet build AntigravityAccountSwitcher/AntigravityAccountSwitcher.csproj -c Debug -p:Platform=x64
./scripts/publish-release.ps1
```


> **GravityShift Cloud:** Die Cloud-Synchronisierung ist **ausschließlich in den offiziellen Builds von [gravity-shift.que.ink/download](https://gravity-shift.que.ink/download?lang=de) aktiv**. Diese GitHub-Open-Source-Version (PUBLIC_OSS) läuft 100 % lokal.
> **SDK-Hinweis (Quellcode-Build):** Stellen Sie sicher, dass das **.NET 10 SDK (x64)**, das **Windows 10/11 SDK (10.0.19041.0+)** und die **Windows App SDK (WinUI 3)**-Buildtools vollständig installiert sind.

| Dashboard & Quotenmatrix | Dual-Wechsel (App + IDE) |
| :---: | :---: |
| ![Dashboard](../assets/screenshots/screen-dashboard-quota.png) | ![App + IDE](../assets/screenshots/screen-dual-app-ide-switch.png) |

---
<div align="center">
Entwickelt von **Hasan Berat Yıldız** ([www.beratyildiz.com.tr](https://www.beratyildiz.com.tr)) — **HBY Software** ([www.hby.biz](https://www.hby.biz)) · [MIT-Lizenz](../../LICENSE)
</div>
