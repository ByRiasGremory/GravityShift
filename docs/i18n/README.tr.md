<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="../assets/gravityshift-logo-dark.svg">
  <source media="(prefers-color-scheme: light)" srcset="../assets/gravityshift-logo-light.svg">
  <img alt="GravityShift — HBY Software" src="../assets/gravityshift-logo-dark.svg" width="420">
</picture>

<br />

**Windows 10/11 için Antigravity Hesap Değiştirici & Çoklu Model Kota Komuta Merkezi**

[![Resmi İndirme](https://img.shields.io/badge/İndir-gravity--shift.que.ink-00F0FF?style=for-the-badge&logo=windows&logoColor=0B0F19)](https://gravity-shift.que.ink/download?lang=tr)
[![Tanıtım Videosu & Demo](https://img.shields.io/badge/Tanıtım%20Videosu-8%20Dil-8B5CF6?style=for-the-badge&logo=youtube&logoColor=white)](https://gravity-shift.que.ink/demo?lang=tr)
[![Lisans: MIT](https://img.shields.io/badge/Lisans-MIT-10B981?style=for-the-badge)](../../LICENSE)

<p>
  <strong>🌐 Diller:</strong>
  <a href="../../README.md">English</a> ·
  <b>Türkçe</b> ·
  <a href="README.de.md">Deutsch</a> ·
  <a href="README.ru.md">Русский</a> ·
  <a href="README.zh.md">中文 (简体)</a> ·
  <a href="README.es.md">Español</a> ·
  <a href="README.fr.md">Français</a> ·
  <a href="README.ja.md">日本語</a>
</p>

<img src="../assets/gravityshift-banner.png" alt="GravityShift Kapak" width="100%" />

</div>

---

> **Önemli Bilgilendirme & EULA:** GravityShift yapay zeka hizmeti, API kredisi, token veya ücretli abonelik **SATMAZ**; Google veya Antigravity ekibiyle resmi bir bağı yoktur. Olağan dışı kullanım, kötüye kullanım veya yasa dışı (illegal) faaliyetler nedeniyle hesabınızın Google tarafından kısıtlanması veya kapatılması tamamen kullanıcının kendi kullanımından kaynaklanır; **HBY Software ve Hasan Berat Yıldız kesinlikle sorumlu değildir** — bkz. [EULA.md](../../EULA.md) ve [Kullanım Koşulları](https://gravity-shift.que.ink/terms?lang=tr).

## Resmi İndirme & Güvenlik Doğrulaması

En güncel Windows 10/11 (x64) kurulum paketini doğrudan resmi indirme merkezimizden indirin:

👉 **[GravityShift Kurulum Paketini İndir (`gravity-shift.que.ink/download`)](https://gravity-shift.que.ink/download?lang=tr)**

- Her sürüm **SHA-256 doğrulama özeti** ve **VirusTotal güvenlik raporu** ile yayınlanır.
- **Chrome / Windows SmartScreen Notu:** Yeni sürümlerde henüz ticari EV kod imzalama sertifikası bulunmadığı için Chrome bazen *"Sık indirilmeyen dosya"* veya Windows SmartScreen *"Windows bilgisayarınızı korudu"* uyarısı gösterebilir. Dosya %100 temiz ve zararsızdır — Chrome'da **Sakla → Yine de sakla**, Windows'ta **Ek bilgi → Yine de çalıştır** adımlarını izleyip SHA-256 özetini doğrulayabilirsiniz.

---

## Ürün Tanıtım Videosu & Etkileşimli Demo

**Antigravity Desktop App + Antigravity IDE** çift hedefli hesap geçişini, 7 model ailesi canlı kota matrisini ve kurulum adımlarını 1080p Türkçe videoda izleyin:

<div align="center">
  <a href="https://gravity-shift.que.ink/demo?lang=tr">
    <img src="../assets/demo-poster-tr.jpg" alt="GravityShift Resmi Tanıtım Videosu" width="88%" />
  </a>
  <br />
  <a href="https://gravity-shift.que.ink/demo?lang=tr"><strong>▶ Tanıtım Videosunu & Canlı Demoyu İzle (gravity-shift.que.ink/demo)</strong></a>
</div>

---

## Öne Çıkan Özellikler

- **Çift Hedefli Hesap Geçişi (Desktop App + IDE):** Hem **Antigravity Desktop App** (`app_storage.json`) hem de **Antigravity IDE** (`state.vscdb` SQLite + Protobuf) oturumlarını tek tıkla, otomatik yedekleme ve geri alma güvenliğiyle değiştirir.
- **7 Model Ailesi Canlı Kota Matrisi:** **Gemini Neon, Carbon, Helium, Hydrogen, Flash, Claude 5.5 ve Görsel/Nano** için `min(5s, haftalık)` gerçek kalan kota, sıfırlanma geri sayımı, `VALIDATION_REQUIRED` ve ölü hesap tespiti.
- **Windows DPAPI Donanım Kasası:** Tüm kimlik bilgileri Windows kullanıcı profilinize bağlı donanım korumalı yerel kasada saklanır. Açık kaynak (`PUBLIC_OSS`) derleme **sıfır telemetri** gönderir.
- **Güvenli Dry-Run Test Modu:** Varsayılan olarak aktiftir; canlı oturuma dokunmadan önce tüm dosya yollarını ve token sağlığını izole ortamda doğrular.
- **Şifreli `.gsbackup` Yedekleme:** Kasanızı ve ayarlarınızı **PBKDF2-SHA256 + AES-256-GCM** ile şifreli olarak dışa/içe aktarın.
- **8 Dil & Otomatik Tema:** Türkçe, İngilizce, Almanca, Rusça, Çince, İspanyolca, Fransızca, Japonca + Koyu/Açık tema.

---

## Yapay Zeka Ajanları İçin (AI Agents)

Bu depoda çalışan yapay zeka kodlama ajanları için mimari rehber ve güvenlik kuralları:
- **[AGENTS.md](../../AGENTS.md)** — Temiz mimari haritası, güvenlik kuralları (`IsDryRunMode = true`, SQLite WAL, WinUI 3 XBF/PRI, 8 dil kuralı) ve derleme komutları.
- **[llms.txt](../../llms.txt)** — Makine tarafından okunabilir proje özeti ve resmi bağlantılar.

## Kaynak Koddan Derleme

```powershell
dotnet build AntigravityAccountSwitcher/AntigravityAccountSwitcher.csproj -c Debug -p:Platform=x64
./scripts/publish-release.ps1
```

---

<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="../assets/hby-software-dark.svg">
  <source media="(prefers-color-scheme: light)" srcset="../assets/hby-software-light.svg">
  <img alt="HBY Software" src="../assets/hby-software-dark.svg" width="210">
</picture>

<br />

Geliştirici: **Hasan Berat Yıldız** ([www.beratyildiz.com.tr](https://www.beratyildiz.com.tr)) — **HBY Software** ([www.hby.biz](https://www.hby.biz))<br />
Resmi Site: [gravity-shift.que.ink](https://gravity-shift.que.ink) · Dokümantasyon: [gravity-shift.que.ink/docs](https://gravity-shift.que.ink/docs) · Lisans: [MIT](../../LICENSE)

</div>
