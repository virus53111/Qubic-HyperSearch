# Offline CUDA correctness prototype

Initial compile on GitHub (SM 86) and CPU reference check: 12/12 passed, https://github.com/virus53111/Qubic-HyperSearch/actions/runs/46166459889. No GPU execution.

Second prototype: bounded launches of at most 128 recurrence ticks, persistent full network state, rolling error ring, emit counter and exact timeout. CPU emulator compares the resumable transition logic against independent replay at slice sizes 1, 31, 127 and 128 (48 comparisons). Device test uses two thread-block sizes and records maximum host-observed launch duration and total elapsed time. The 60-second host budget is checked between synchronous launches; it cannot guarantee recovery if a driver hangs.

Synthetic data only. No pool access, wallet, live task, or mining. Running without arguments or with --cpu-only never launches GPU kernels. --gpu-test is a developer-only path; Windows packaging, power/temperature supervision and actual GPU verification remain prerequisites to user testing. Current desktop JetSki release stays unchanged.

Compile: nvcc -std=c++17 -O3 -arch=sm_86 offline_score.cu -o offline-score. CI runs only the CPU checks, not GPU code.
