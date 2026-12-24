<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="../assets/gravityshift-logo-dark.svg">
  <source media="(prefers-color-scheme: light)" srcset="../assets/gravityshift-logo-light.svg">
  <img alt="GravityShift by HBY Software" src="../assets/gravityshift-logo-dark.svg" width="420">
</picture>

<br />

**Windows 10/11 向け Antigravity アカウント切替 & マルチモデルクォータ指令センター**

[![公式ダウンロード](https://img.shields.io/badge/ダウンロード-gravity--shift.que.ink-00F0FF?style=for-the-badge&logo=windows&logoColor=0B0F19)](https://gravity-shift.que.ink/download?lang=ja)
[![デモ動画](https://img.shields.io/badge/デモ動画-8言語対応-8B5CF6?style=for-the-badge&logo=youtube&logoColor=white)](https://gravity-shift.que.ink/demo?lang=ja)
[![ライセンス: MIT](https://img.shields.io/badge/ライセンス-MIT-10B981?style=for-the-badge)](../../LICENSE)

<p>
  <strong>🌐 言語：</strong>
  <a href="../../README.md">English</a> ·
  <a href="README.tr.md">Türkçe</a> ·
  <a href="README.de.md">Deutsch</a> ·
  <a href="README.ru.md">Русский</a> ·
  <a href="README.zh.md">中文 (简体)</a> ·
  <a href="README.es.md">Español</a> ·
  <a href="README.fr.md">Français</a> ·
  <b>日本語</b>
</p>

<img src="../assets/gravityshift-banner.png" alt="GravityShift Banner" width="100%" />

</div>

---

> **免責事項：** GravityShift は AI サービス、API クレジット、トークン、有料サブスクリプションを販売しておらず、Google および Antigravity チームとは提携していません。ユーザー自身の既存 Antigravity アカウントを Windows 10/11 上で安全に管理するための無料・オープンソース（MIT）ユーティリティです。

## 公式ダウンロードと安全性検証

👉 **[GravityShift インストーラーをダウンロード (`gravity-shift.que.ink/download`)](https://gravity-shift.que.ink/download?lang=ja)**

- 全リリースに **SHA-256 チェックサム** と **VirusTotal レポート** を添付しています。
- **Chrome / Windows SmartScreen 警告について：** 商用 EV コード署名証明書を未取得のため、Chrome で*「一般的なダウンロードではありません」*や Windows SmartScreen の警告が出る場合がありますが 100% 安全です。Chrome では **保存 → このまま保存**、Windows では **詳細情報 → 実行** を選択してください。

## 紹介動画 & インタラクティブデモ

👉 **[1080p 動画とインタラクティブデモを見る (`gravity-shift.que.ink/demo?lang=ja`)](https://gravity-shift.que.ink/demo?lang=ja)**

## 主な機能
- **デュアルターゲット切替（Desktop App + Antigravity IDE）：** **Antigravity Desktop App**（`app_storage.json`）と **Antigravity IDE**（`state.vscdb`）を自動バックアップ付きでワンクリック切替。
- **7 モデルファミリー・クォータ監視：** **Gemini Neon、Carbon、Helium、Hydrogen、Flash、Claude 5.5、Image/Nano** の `min(5時間, 週間)` 実効残枠を表示。
- **Windows DPAPI 保管庫 & `.gsbackup`：** `PUBLIC_OSS` 版は**テレメトリ完全ゼロ**。PBKDF2-SHA256 + AES-256-GCM 暗号化バックアップ対応。
- **AI コーディングエージェント向け：** [AGENTS.md](../../AGENTS.md) および [llms.txt](../../llms.txt) を参照してください。

## ソースからビルド
```powershell
dotnet build AntigravityAccountSwitcher/AntigravityAccountSwitcher.csproj -c Debug -p:Platform=x64
./scripts/publish-release.ps1
```


> **GravityShift Cloud について：** クラウド同期機能は**公式サイト [gravity-shift.que.ink/download](https://gravity-shift.que.ink/download?lang=ja) からダウンロードした公式版のみで有効**です。本 GitHub オープンソース版（PUBLIC_OSS）は 100% ローカル動作となります。
> **ビルド時の SDK 要件：** ソースからビルドする場合は **.NET 10 SDK (x64)**、**Windows 10/11 SDK (10.0.19041.0+)**、**Windows App SDK (WinUI 3)** ツールが欠けずにインストールされている必要があります。

| コントロール画面・クォータ一覧 | App + IDE デュアル切替 |
| :---: | :---: |
| ![Dashboard](../assets/screenshots/screen-dashboard-quota.png) | ![App + IDE](../assets/screenshots/screen-dual-app-ide-switch.png) |

---
<div align="center">
開発：**Hasan Berat Yıldız** ([www.beratyildiz.com.tr](https://www.beratyildiz.com.tr)) — **HBY Software** ([www.hby.biz](https://www.hby.biz)) · [MIT ライセンス](../../LICENSE)
</div>
