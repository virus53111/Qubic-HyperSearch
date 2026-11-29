# HyperSearch Quantus Windows 0.1.0

A separate visible Windows x64 controller for voluntarily authorized local Quantus mining. The default **public** QTC address is the address explicitly supplied for this campaign. The recipient is displayed, editable, and must be confirmed before every start. A worker ID is generated locally. No auto-start, remote control, hidden deployment, or automatic executable download.

- Portable client; download the independently distributed qpow-cuda v1.0.8 from the [pool's native guide](https://quantusminer.com/native), then select the EXE. The controller checks the published SHA-256 from https://quantusminer.com/downloads/SHA256SUMS at every start. If upstream changes the binary, the old hash blocks it until a reviewed client update.
- Uses the documented pool WebSocket endpoint on port 9901 (unencrypted ws as documented by the pool), one NVIDIA GPU, driver 580 or newer. Browser mining uses the same pool and public address; never run both on one GPU simultaneously.
- Requires a previously configured GPU power limit <=110 W; starts <=60 C, stops at >=75 C, telemetry failure, power limit change, >125 W draw, process exit or 60 minutes. The controller never modifies system settings. Windows Job Object kills the miner on controller exit. Not a guarantee against hardware failure.
- Updates button opens the repository's QTC releases. Close the old version, download and verify the replacement, then start manually. No silent updates, unsigned binary, no antivirus bypass.
- Build CI only: no mining, pool connection, GPU test, or confirmed earnings. Initial release is experimental. Engine remains third-party; no claim of our own performance improvements.
