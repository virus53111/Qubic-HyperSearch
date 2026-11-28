# RTX 3060 first user GPU test (2026-11-28)

User-provided HyperSearch 0.2.0 diagnostic (private identifiers omitted). Windows 10 19045 x64; NVIDIA GeForce RTX 3060. CPU reference 12 cases; CPU slice 48/48; GPU 12/12 at each block size; exit 0, passed true.

| Block | Launches | Max launch wall seconds | Total elapsed seconds |
|---|---:|---:|---:|
| 128 | 782 | 0.000466 | 0.190651 |
| 256 | 782 | 0.000222 | 0.151207 |

256 threads was 1.2609x faster in this single synthetic run. GPU sampled maximum 42.19 C, energy 0.0000 kWh due to sparse sampling; actual peak and energy not established. No shares, no pool connection by native test, no payout, no live mining speedup. Old QLI WER events unrelated to this result.

Next v0.2.1: independent dense random 96-candidate suite, same inputs and scores for baseline256, packed128 and packed256; three rotated rounds (864 comparisons), median end-to-end rollout time excluding one-time uploads and CPU reference. Packed 54-bit LUTs loaded per neuron per slice. Same 128-tick bound. CPU validates every packed LUT entry, not GPU execution. Existing 24 edge-case GPU checks retained. No actual tasks or JetSki comparison. GUI safety unchanged; test remains opt-in.
