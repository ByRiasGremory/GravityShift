<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="../assets/gravityshift-logo-dark.svg">
  <source media="(prefers-color-scheme: light)" srcset="../assets/gravityshift-logo-light.svg">
  <img alt="GravityShift by HBY Software" src="../assets/gravityshift-logo-dark.svg" width="420">
</picture>

<br />

**Менеджер аккаунтов Antigravity и центр мониторинга квот для Windows 10/11**

[![Скачать](https://img.shields.io/badge/Скачать-gravity--shift.que.ink-00F0FF?style=for-the-badge&logo=windows&logoColor=0B0F19)](https://gravity-shift.que.ink/download?lang=ru)
[![Видео и Демо](https://img.shields.io/badge/Видео%20Демо-8%20Языков-8B5CF6?style=for-the-badge&logo=youtube&logoColor=white)](https://gravity-shift.que.ink/demo?lang=ru)
[![Лицензия: MIT](https://img.shields.io/badge/Лицензия-MIT-10B981?style=for-the-badge)](../../LICENSE)

<p>
  <strong>🌐 Языки:</strong>
  <a href="../../README.md">English</a> ·
  <a href="README.tr.md">Türkçe</a> ·
  <a href="README.de.md">Deutsch</a> ·
  <b>Русский</b> ·
  <a href="README.zh.md">中文 (简体)</a> ·
  <a href="README.es.md">Español</a> ·
  <a href="README.fr.md">Français</a> ·
  <a href="README.ja.md">日本語</a>
</p>

<img src="../assets/gravityshift-banner.png" alt="GravityShift Banner" width="100%" />

</div>

---

> **Важно:** GravityShift **НЕ продаёт** ИИ-услуги, API-кредиты, токены или платные подписки и не аффилирован с Google или командой Antigravity. Это бесплатная утилита с открытым исходным кодом (MIT) для управления вашими собственными аккаунтами Antigravity.

## Официальная загрузка и проверка

👉 **[Скачать установщик GravityShift (`gravity-shift.que.ink/download`)](https://gravity-shift.que.ink/download?lang=ru)**

- Для каждого релиза публикуется **SHA-256** и отчёт **VirusTotal**.
- **Предупреждения Chrome / SmartScreen:** Поскольку у независимого релиза ещё нет коммерческого EV-сертификата подписи, браузер или Windows SmartScreen могут показать стандартное предупреждение. Файл полностью безопасен — нажмите **Сохранить → Всё равно сохранить** (Chrome) или **Подробнее → Выполнить в любом случае** (SmartScreen).

## Видеообзор и интерактивное демо

👉 **[Смотреть видео и демо (`gravity-shift.que.ink/demo?lang=ru`)](https://gravity-shift.que.ink/demo?lang=ru)**

## Основные возможности
- **Переключение Desktop App + Antigravity IDE:** Атомарная смена аккаунта в **Antigravity Desktop App**, **Antigravity IDE** (`state.vscdb`) или сразу в обоих приложениях с автоматическим бэкапом.
- **Матрица квот 7 семейств моделей:** Отслеживание `min(5ч, неделя)` для **Gemini Neon, Carbon, Helium, Hydrogen, Flash, Claude 5.5 и Image/Nano**.
- **Хранилище Windows DPAPI и `.gsbackup`:** Локальное шифрование, ноль телеметрии в сборке `PUBLIC_OSS`, резервные копии PBKDF2-SHA256 + AES-256-GCM.
- **Для ИИ-агентов:** См. [AGENTS.md](../../AGENTS.md) и [llms.txt](../../llms.txt).

## Сборка из исходников
```powershell
dotnet build AntigravityAccountSwitcher/AntigravityAccountSwitcher.csproj -c Debug -p:Platform=x64
./scripts/publish-release.ps1
```


> **GravityShift Cloud:** Облачная синхронизация активна **только в официальных сборках с [gravity-shift.que.ink/download](https://gravity-shift.que.ink/download?lang=ru)**. Эта версия с открытым исходным кодом (PUBLIC_OSS) работает на 100 % локально.
> **Требования к SDK (сборка из исходников):** Убедитесь, что установлены **.NET 10 SDK (x64)**, **Windows 10/11 SDK (10.0.19041.0+)** и компоненты **Windows App SDK (WinUI 3)** — без них сборка завершится ошибкой.

| Панель управления и квоты | Переключение App + IDE |
| :---: | :---: |
| ![Dashboard](../assets/screenshots/screen-dashboard-quota.png) | ![App + IDE](../assets/screenshots/screen-dual-app-ide-switch.png) |

---
<div align="center">
Разработчик: **Hasan Berat Yıldız** ([www.beratyildiz.com.tr](https://www.beratyildiz.com.tr)) — **HBY Software** ([www.hby.biz](https://www.hby.biz)) · [Лицензия MIT](../../LICENSE)
</div>
