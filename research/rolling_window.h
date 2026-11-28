#pragma once
#include <array>
#include <cstdint>
#include <utility>

// Offline research adapter for qubic/Qiner c4fa10edb78104153b5e90c677dbc7bd475ce43f.
// The upstream scorer is fetched separately and remains under its Anti-Military License.
// Preserve exactly the first failing window, timeout boundary and shift of advanceShift().
// Does not connect to a pool or submit any data.
template<std::size_t Population, std::size_t Width, std::uint64_t MaxTicks, class M>
auto rollingAdvance(M& m) -> decltype(m.advanceShift()) {
    using Rating = decltype(m.advanceShift());
    if (m.shift == m.shiftLimit) return m.advanceShift();
    std::array<unsigned char, Population> a{}, b{};
    std::array<unsigned char, Width> errors{};
    for (std::size_t n=0;n<Population;++n) a[n]=m.curInitial[n];
    auto* prev=a.data();
    auto* next=b.data();
    const auto first=m.shift;
    std::uint64_t emitted=0, ticks=0;
    unsigned failure=0;
    while(true) {
        if(++ticks >= MaxTicks) return Rating{M::INFINITE_ERROR, static_cast<unsigned>(m.shift)};
        for(std::size_t n=0;n<Population;++n) {
            const auto* links=m.neighborIndices+3*n;
            const auto index=prev[links[0]]+3u*prev[links[1]]+9u*prev[links[2]];
            next[n]=m.curLut[27*n+index];
        }
        std::swap(prev,next);
        if(prev[m.controlIndex]==M::TRIT_UNKNOWN) continue;
        if(emitted >= first) {
            const auto offset=emitted-first;
            const auto slot=offset%Width;
            const auto mismatch=static_cast<unsigned char>(prev[m.outputIndex]!=m.outputs[emitted][0]);
            if(offset>=Width) failure-=errors[slot];
            errors[slot]=mismatch;
            failure+=mismatch;
        }
        ++emitted;
        if(emitted==m.shift+Width) {
            if(failure>M::advanceThreshold || m.shift>=m.shiftLimit)
                return Rating{failure,static_cast<unsigned>(m.shift)};
            ++m.shift;
        }
    }
}
