<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="../assets/gravityshift-logo-dark.svg">
  <source media="(prefers-color-scheme: light)" srcset="../assets/gravityshift-logo-light.svg">
  <img alt="GravityShift by HBY Software" src="../assets/gravityshift-logo-dark.svg" width="420">
</picture>

<br />

**Commutateur de Comptes Antigravity & Centre de Quotas Multi-Modèles pour Windows 10/11**

[![Téléchargement Officiel](https://img.shields.io/badge/Télécharger-gravity--shift.que.ink-00F0FF?style=for-the-badge&logo=windows&logoColor=0B0F19)](https://gravity-shift.que.ink/download?lang=fr)
[![Vidéo & Démo](https://img.shields.io/badge/Voir%20la%20Démo-8%20Langues-8B5CF6?style=for-the-badge&logo=youtube&logoColor=white)](https://gravity-shift.que.ink/demo?lang=fr)
[![Licence: MIT](https://img.shields.io/badge/Licence-MIT-10B981?style=for-the-badge)](../../LICENSE)

<p>
  <strong>🌐 Langues :</strong>
  <a href="../../README.md">English</a> ·
  <a href="README.tr.md">Türkçe</a> ·
  <a href="README.de.md">Deutsch</a> ·
  <a href="README.ru.md">Русский</a> ·
  <a href="README.zh.md">中文 (简体)</a> ·
  <a href="README.es.md">Español</a> ·
  <b>Français</b> ·
  <a href="README.ja.md">日本語</a>
</p>

<img src="../assets/gravityshift-banner.png" alt="GravityShift Banner" width="100%" />

</div>

---

> **Avertissement :** GravityShift ne vend **PAS** de services d'IA, de crédits API, de jetons ni d'abonnements payants, et n'est ni affilié ni approuvé par Google ou l'équipe Antigravity. C'est un utilitaire open source gratuit (licence MIT) pour gérer vos propres comptes Antigravity sous Windows 10/11.

## Téléchargement Officiel & Vérification

👉 **[Télécharger l'Installateur GravityShift (`gravity-shift.que.ink/download`)](https://gravity-shift.que.ink/download?lang=fr)**

- Chaque version inclut une **somme de contrôle SHA-256** et un **rapport VirusTotal**.
- **Note Chrome / Windows SmartScreen :** En l'absence de certificat EV commercial, Chrome peut afficher *« Téléchargement peu courant »* ou Windows SmartScreen peut prévenir. L'installateur est 100 % sain : cliquez sur **Conserver → Conserver quand même** et **Informations complémentaires → Exécuter quand même**.

## Vidéo & Démo Interactive

👉 **[Regarder la Vidéo & la Démo (`gravity-shift.que.ink/demo?lang=fr`)](https://gravity-shift.que.ink/demo?lang=fr)**

## Fonctionnalités Clés
- **Bascule Double Cible (Desktop App + Antigravity IDE) :** Basculez vos comptes dans **Antigravity Desktop App**, **Antigravity IDE** (`state.vscdb`) ou les deux simultanément avec sauvegarde automatique.
- **Matrice de Quotas (7 Familles) :** Suivi en direct de `min(5h, hebdo)` sur **Gemini Neon, Carbon, Helium, Hydrogen, Flash, Claude 5.5 et Image/Nano**.
- **Coffre Windows DPAPI & `.gsbackup` :** Zéro télémétrie en édition `PUBLIC_OSS`, sauvegardes chiffrées PBKDF2-SHA256 + AES-256-GCM.
- **Pour les Agents IA :** Consultez [AGENTS.md](../../AGENTS.md) et [llms.txt](../../llms.txt).

## Compiler depuis les Sources
```powershell
dotnet build AntigravityAccountSwitcher/AntigravityAccountSwitcher.csproj -c Debug -p:Platform=x64
./scripts/publish-release.ps1
```


> **GravityShift Cloud :** La synchronisation Cloud est **exclusivement active dans les versions téléchargées sur [gravity-shift.que.ink/download](https://gravity-shift.que.ink/download?lang=fr)**. Cette édition open source (PUBLIC_OSS) fonctionne à 100 % en local.
> **Prérequis SDK (compilation) :** Assurez-vous que le **.NET 10 SDK (x64)**, le **Windows 10/11 SDK (10.0.19041.0+)** et les outils **Windows App SDK (WinUI 3)** sont tous installés sans composant manquant.

| Tableau de Bord & Quotas | Bascule App + IDE |
| :---: | :---: |
| ![Dashboard](../assets/screenshots/screen-dashboard-quota.png) | ![App + IDE](../assets/screenshots/screen-dual-app-ide-switch.png) |

---
<div align="center">
Développé par **Hasan Berat Yıldız** ([www.beratyildiz.com.tr](https://www.beratyildiz.com.tr)) — **HBY Software** ([www.hby.biz](https://www.hby.biz)) · [Licence MIT](../../LICENSE)
</div>
