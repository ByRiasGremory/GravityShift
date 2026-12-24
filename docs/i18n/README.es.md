<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="../assets/gravityshift-logo-dark.svg">
  <source media="(prefers-color-scheme: light)" srcset="../assets/gravityshift-logo-light.svg">
  <img alt="GravityShift by HBY Software" src="../assets/gravityshift-logo-dark.svg" width="420">
</picture>

<br />

**Gestor de Cuentas Antigravity y Centro de Cuotas Multi-Modelo para Windows 10/11**

[![Descarga Oficial](https://img.shields.io/badge/Descargar-gravity--shift.que.ink-00F0FF?style=for-the-badge&logo=windows&logoColor=0B0F19)](https://gravity-shift.que.ink/download?lang=es)
[![Vídeo y Demo](https://img.shields.io/badge/Ver%20Demo-8%20Idiomas-8B5CF6?style=for-the-badge&logo=youtube&logoColor=white)](https://gravity-shift.que.ink/demo?lang=es)
[![Licencia: MIT](https://img.shields.io/badge/Licencia-MIT-10B981?style=for-the-badge)](../../LICENSE)

<p>
  <strong>🌐 Idiomas:</strong>
  <a href="../../README.md">English</a> ·
  <a href="README.tr.md">Türkçe</a> ·
  <a href="README.de.md">Deutsch</a> ·
  <a href="README.ru.md">Русский</a> ·
  <a href="README.zh.md">中文 (简体)</a> ·
  <b>Español</b> ·
  <a href="README.fr.md">Français</a> ·
  <a href="README.ja.md">日本語</a>
</p>

<img src="../assets/gravityshift-banner.png" alt="GravityShift Banner" width="100%" />

</div>

---

> **Aviso importante:** GravityShift **NO vende** servicios de IA, créditos API, tokens ni suscripciones de pago, y no está afiliado ni respaldado por Google ni por el equipo de Antigravity. Es una herramienta gratuita y de código abierto (MIT) para gestionar tus propias cuentas de Antigravity en Windows 10/11.

## Descarga Oficial y Verificación

👉 **[Descargar Instalador de GravityShift (`gravity-shift.que.ink/download`)](https://gravity-shift.que.ink/download?lang=es)**

- Incluye **checksum SHA-256** e **informe de VirusTotal** en cada versión.
- **Aviso de Chrome / SmartScreen:** Al ser una publicación independiente sin certificado EV comercial aún, Chrome puede mostrar *«Descarga poco común»* o Windows SmartScreen puede avisar. El instalador es 100 % limpio: selecciona **Conservar → Conservar de todos modos** y **Más información → Ejecutar de todas formas**.

## Vídeo y Demo Interactiva

👉 **[Ver Vídeo y Demo Interactiva (`gravity-shift.que.ink/demo?lang=es`)](https://gravity-shift.que.ink/demo?lang=es)**

## Funciones Principales
- **Cambio Dual (Desktop App + Antigravity IDE):** Cambia de cuenta en **Antigravity Desktop App**, **Antigravity IDE** (`state.vscdb`) o ambos simultáneamente con copia de seguridad automática.
- **Matriz de Cuotas de 7 Familias:** Supervisa `min(5h, semanal)` en **Gemini Neon, Carbon, Helium, Hydrogen, Flash, Claude 5.5 e Image/Nano**.
- **Bóveda Windows DPAPI y `.gsbackup`:** Cero telemetría en la edición `PUBLIC_OSS` y copias cifradas con PBKDF2-SHA256 + AES-256-GCM.
- **Para Agentes de IA:** Consulta [AGENTS.md](../../AGENTS.md) y [llms.txt](../../llms.txt).

## Compilar desde el Código Fuente
```powershell
dotnet build AntigravityAccountSwitcher/AntigravityAccountSwitcher.csproj -c Debug -p:Platform=x64
./scripts/publish-release.ps1
```


> **GravityShift Cloud:** La sincronización en la nube está **activa exclusivamente en las versiones descargadas desde [gravity-shift.que.ink/download](https://gravity-shift.que.ink/download?lang=es)**. Esta edición PUBLIC_OSS de GitHub funciona 100 % en local.
> **Requisitos de SDK (compilación):** Asegúrate de tener instalados **.NET 10 SDK (x64)**, **Windows 10/11 SDK (10.0.19041.0+)** y las herramientas **Windows App SDK (WinUI 3)** sin componentes faltantes.

| Panel y Matriz de Cuotas | Cambio Dual (App + IDE) |
| :---: | :---: |
| ![Dashboard](../assets/screenshots/screen-dashboard-quota.png) | ![App + IDE](../assets/screenshots/screen-dual-app-ide-switch.png) |

---
<div align="center">
Desarrollado por **Hasan Berat Yıldız** ([www.beratyildiz.com.tr](https://www.beratyildiz.com.tr)) — **HBY Software** ([www.hby.biz](https://www.hby.biz)) · [Licencia MIT](../../LICENSE)
</div>
