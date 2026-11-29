# HyperSearch Quantus Windows 0.1.0

A separate visible Windows x64 controller for voluntarily authorized local Quantus mining. The default **public** QTC address is the address explicitly supplied for this campaign. The recipient is displayed, editable, and must be confirmed before every start. A worker ID is generated locally. No auto-start, remote control, hidden deployment, or automatic executable download.

- Portable client; download the independently distributed qpow-cuda v1.0.8 from the [pool's native guide](https://quantusminer.com/native), then select the EXE. The controller checks the published SHA-256 from https://quantusminer.com/downloads/SHA256SUMS at every start. If upstream changes the binary, the old hash blocks it until a reviewed client update.
- Uses the documented pool WebSocket endpoint on port 9901 (unencrypted ws as documented by the pool), one NVIDIA GPU, driver 580 or newer. Browser mining uses the same pool and public address; never run both on one GPU simultaneously.
- Requires a previously configured GPU power limit <=110 W; starts <=60 C, stops at >=75 C, telemetry failure, power limit change, >125 W draw, process exit or 60 minutes. The controller never modifies system settings. Windows Job Object kills the miner on controller exit. Not a guarantee against hardware failure.
- Updates button opens the repository's QTC releases. Close the old version, download and verify the replacement, then start manually. No silent updates, unsigned binary, no antivirus bypass.
- Build CI only: no mining, pool connection, GPU test, or confirmed earnings. Initial release is experimental. Engine remains third-party; no claim of our own performance improvements.

## 0.1.1 — простой установщик
Стандартный Inno Setup для текущего пользователя и ярлык на рабочем столе. ПУСК показывает адрес получателя, расходы, явное разрешение и только после согласия загружает официальный v1.0.8 по HTTPS в локальный каталог, с ограничением размера и закреплённой SHA-256; затем повторно проверяет хеш и условия безопасности. Кнопка подготовки ядра только скачивает с согласия, не майнит. Нет автозапуска, скрытой установки, обхода Windows Security или раздачи стороннего бинарника. Обновление проверяет релизы qtc-v, размер, точный URL и SHA-256 GitHub, предлагает запуск обычного видимого установщика только после согласия. Сохраняется имя воркера. Драйвер 580+, лимит GPU <=110 W, стоп 75 C, до 60 минут; настройки оборудования не меняются. CI проверяет сборку и установку без майнинга и сетевой загрузки ядра. Реальный GPU запуск не проверен.

## 0.1.2
Dashboard tabs, fixed metric cards, local graph, forecast and user-editable tariff, whole-PC watts and EUR override. See PROJECT_HANDOVER.md. No engine/safety changes. Pool actual stats only via official network address page; no invented balances. CI tests forecast parser and math; live API availability and UI on user's hardware remain unverified.

## 0.1.3
Read-only Quantus pool balance and worker tab; pending/in-flight/paid divided by 10^12, missing data shown as unknown. Payout history via official address page. See PROJECT_HANDOVER.md. Browser address persists locally on official site after first launch; URL prefill unsupported.

## 0.1.4
The earlier 60-minute limit is removed at the owner's request. Explicitly started local sessions continue until manual stop, window close, miner exit or existing protective stop. All GPU safety checks remain. No automatic restart or startup. Earlier version notes above are historical.
