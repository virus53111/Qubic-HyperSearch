# Research checkpoint — 2026-11-28

Hybrid benchmark run https://github.com/virus53111/Qubic-HyperSearch/actions/runs/46164991141 : 896/896 differential cases passed. Compared with rolling, synthetic sparse 6.70328x, constant 340.672x, random 0.995588x, upstream-shaped mutated 1.01177x. Constructed constant UNKNOWN timeout 188468x; not real mining.

New experiment: sample full network state every 32 ticks, exact equality with preceding state proves a deterministic fixed point. Preserve emitted target comparisons and tick limit; if fixed control is UNKNOWN no future emits can occur. No hash collision shortcut. Test random, nonconstant stable states, stable timeout/advance, delayed convergence and non-fixed two-cycle. No actual task data, CUDA or real payout proof yet.

Desktop v0.1.9 adds an explicitly started, GPU-only 15-minute baseline test, automatic stop and existing temperature/power limits. The production JetSki engine is unchanged. No mining or update starts mining automatically. Reports stay local. Pool reward API integration remains pending.
