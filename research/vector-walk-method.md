# Full mutation walk / AVX2 experiment

Previous fixed point test: https://github.com/virus53111/Qubic-HyperSearch/actions/runs/46165843642, 756/756 matches; synthetic stable nonconstant 544.545x vs rolling, random 1.01018x. Desktop v0.1.9 published. No mining acceleration measured.

New benchmark: eight-neuron SIMD via AVX2 gathers, exact full mutation walk differential comparison. 24 small 1000-step walks plus 15 production-dimension 16-step walks. Synthetic material and targets, including deliberately stable and timeout cases. Compare returned rating, parent rating, final shift, best ANN and current ANN byte-for-byte. Timings include LUT conversion. This is CPU-only, does not submit solutions, and does not change installed miner. Ryzen 2600 supports AVX2; actual speed on that CPU not measured. Next: isolate dense random timings, use independent live-compatible task fixtures when legitimately available, then CUDA implementation and actual shares per kWh comparison.
