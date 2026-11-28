# First verified live-target benchmark, epoch 241
Run https://github.com/virus53111/Qubic-HyperSearch/actions/runs/46168110889 completed successfully. Public peer supplied epoch 241, anchor 92409345, shift limit 77; first-frame K12 matched its epoch context. Synthetic identity and anchor digest, full canonical wiring walks, no submissions.
| L/K | Rating | Reference sec | Fixed point sec | Ratio |
|---|---|---|---|---|
| 1/0 | 5586/0 | 19.6692 | 17.2639 | 1.13933 |
| 4/64 | 5374/0 | 19.5717 | 17.1897 | 1.13857 |
| 10/128 | 5580/0 | 19.6827 | 17.1734 | 1.14612 |
All three walks and state buffers matched. CPU hosted runner, not RTX 3060 or JetSki, no reward-qualified solutions at default floor 4350. Approx. 1.14x CPU reference speed, not mining speedup.

Next: exact exploit-phase branch-and-bound. During the first window errors cannot decrease. If errors exceed both current score and advance threshold, the candidate cannot be accepted at same or higher shift. At the final allowed window current score alone is the bound. Explore phase and invalid current rating remain unbounded. Rejection sentinel is internal only; always roll back, never submit. Compare full state against upstream and count early rejects on 60 synthetic 1000-step walks plus three live-target walks. Timing and actual mining benefit remain unverified.
