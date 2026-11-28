# Offline CUDA correctness prototype

First independent CUDA scorer for the BPP9000 recurrence, population 1024, frame width 8760, shift cap 168 and gate 3504. One thread block per candidate, shared double-buffered states and error ring. Only synthetic fixtures; no mining, protocol, wallet or network access. Independent replay CPU reference and explicit known-result tests. Includes timeout, end-window, shifted frame and exact-gate cases.

The CI builds for SM 86 (RTX 3060) and runs CPU fixture checks. The hosted runner has no GPU, so the GPU differential check is not executed there. A real Windows/GPU test and watchdog-aware short launches are required before integration. No mining acceleration measured. This correctness-first kernel is not tuned or intended to replace JetSki as-is.

Local developer build (requires compatible CUDA toolkit and C++ compiler): nvcc -std=c++17 -O3 -arch=sm_86 offline_score.cu -o offline-score. Run with --cpu-only to avoid GPU work. Do not run full GPU test on user's PC until safe bounded launches and power/temperature supervision are in place.
