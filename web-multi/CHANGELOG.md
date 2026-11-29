# Verified deployment log

## 2026-11-29 — web v30–32, Windows 0.1.5
- v30: Multi Mining catalog, per-engine/mode profiles, net profit estimator, fixed official external launch links; market endpoint owner 200/public 401. QTC live; CPAY and TRAI unavailable. Original QTC monitor preserved.
- v31: Clipboard fallback, release list and verified 0.1.4 link. Source mirror updated here.
- v32: 0.1.5 installer link updated after GitHub CI passed.
- Windows commit 50d7e153183353a27381ee815243f8bcb0888558; Actions run https://github.com/virus53111/Qubic-HyperSearch/actions/runs/46255824628 completed successfully: build, offline self-test, installer, installed self-test, release publication. Release https://github.com/virus53111/Qubic-HyperSearch/releases/tag/qtc-v0.1.5, 49,269,333 bytes, SHA-256 1ac0c5b4a80a1252cf7ae71f92d12ac17b7b13cdebd8e7fd3b965ea55b2f2719. Experimental/unsigned. Real GPU, browser rendering, live updater execution and non-QTC integrated mining remain untested/not implemented.
- Keep qtc-manager/PROJECT_HANDOVER.md as the architectural handover. This log is outside qtc-manager/ so recording a deployment does not trigger a duplicate release build. Do not start mining remotely or silently; no shared wallet substitution, no fake profitability. Never publish unverified native downloads.

## 2026-11-29 — Mining Studio v33–35
- Bespoke SVG GPU artwork, multicolor responsive UI, beginner journey, FAQ, explicit wallet/pool links, WebGPU adapter availability check (not mining benchmark). Portal and admin retained. HTML/JS ID consistency: no missing or duplicate IDs.
- Direct CPAY API returned 502. Official legacy pool /api/pools worked, exact CPAY mainnet block reward and network hash rate. CoinPaprika id cpay-cryptix-network with fresh EUR quote. Cryptix site documents 1 BPS. Market API 200 confirmed two of three networks, CPAY 0.0004563156 EUR, network ~16.14 GH/s, reward ~2.806 CPAY/block, volume ~133 EUR/day. Low liquidity flagged. TRAI upstream price zero, null source; not a verified price and no net ranking. Temporary diagnostics removed. v35 deployment clean. Market calculation assumes fresh snapshot, not actual payouts. Browser visual/runtime interaction QA still required.
- 0.1.6 source commit 5da8f579b89b86fd06f186a82b8b1db3a815299b, native CPAY CUDA adapter only (single NVIDIA, CPU/OpenCL disabled), pinned ZIP and local permission, existing QTC safety guard/stop, no real GPU validation. See Actions run 46257217416. TRAI native official release endpoint unavailable; no unverified executables. Do not claim universal device compatibility.
