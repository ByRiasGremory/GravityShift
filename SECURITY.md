# Security Policy

## Supported Versions

| Version | Supported |
| ------- | --------- |
| 1.0.x   | Yes       |

## Security Architecture
- **Local Vault:** Credentials are encrypted using **Windows DPAPI** (`ProtectedData`, `DataProtectionScope.CurrentUser`), bound to your Windows user profile.
- **Portable Backups (`.gsbackup`):** Encrypted with user passphrase via **PBKDF2-SHA256** + **AES-256-GCM**.
- **Public Open-Source Build (`PUBLIC_OSS`):** Sends **zero telemetry** and performs update checks only against GitHub Releases with **SHA-256 checksum verification** before executing any installer.
- **Chrome / Windows SmartScreen Verification:** Official installers are published with SHA-256 checksums and VirusTotal scan reports at [gravity-shift.que.ink/download](https://gravity-shift.que.ink/download).

## Reporting a Vulnerability

Please do **not** open a public GitHub issue for security vulnerabilities. Instead, report privately via:
- Website: https://www.hby.biz / https://www.beratyildiz.com.tr
- Include steps to reproduce, affected version, and impact assessment.
