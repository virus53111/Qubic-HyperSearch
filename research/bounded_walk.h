#pragma once
#include <array>
#include <cstdint>
#include <utility>
#include <cstring>
#include <algorithm>
#include <limits>
struct BoundCounters {std::uint64_t rollouts=0,rejected=0,avoidedFirstFrameEmits=0;};

// Offline research adapter for qubic/Qiner c4fa10edb78104153b5e90c677dbc7bd475ce43f.
// The upstream scorer is fetched separately and remains under its Anti-Military License.
// Return an internal rejection sentinel only when caller proves the candidate cannot be accepted.
// This is NOT a consensus rating and must never be submitted.
// Does not connect to a pool or submit any data.
template<std::size_t Population, std::size_t Width, std::uint64_t MaxTicks, class M>
auto boundedAdvance(M& m, unsigned bound, BoundCounters& counts) -> decltype(m.advanceShift()) {
    ++counts.rollouts;
    using Rating = decltype(m.advanceShift());
    // Also handles the final window, without falling back to repeated state evaluation.
    std::array<unsigned char, Population> a{}, b{};
    std::array<unsigned char, Width> errors{};
    for (std::size_t n=0;n<Population;++n) a[n]=m.curInitial[n];
    auto* prev=a.data();
    auto* next=b.data();
    const auto first=m.shift;
    std::uint64_t emitted=0, ticks=0;
    unsigned failure=0;
    bool fixed=false;
    while(true) {
        if(++ticks >= MaxTicks) return Rating{M::INFINITE_ERROR, static_cast<unsigned>(m.shift)};
        if(!fixed){
        for(std::size_t n=0;n<Population;++n) {
            const auto* links=m.neighborIndices+3*n;
            const auto index=prev[links[0]]+3u*prev[links[1]]+9u*prev[links[2]];
            next[n]=m.curLut[27*n+index];
        }
        // Exact equality, not a hash. The recurrence is deterministic.
        if((ticks & 31u)==1u && std::memcmp(prev,next,Population)==0) fixed=true;
        std::swap(prev,next);
        }
        if(fixed && prev[m.controlIndex]==M::TRIT_UNKNOWN)
            return Rating{M::INFINITE_ERROR, static_cast<unsigned>(m.shift)};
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
        if(m.shift==first && failure>bound){++counts.rejected;counts.avoidedFirstFrameEmits+=first+Width-emitted;return Rating{M::INFINITE_ERROR,static_cast<unsigned>(m.shift)};}
        if(emitted==m.shift+Width) {
            if(failure>M::advanceThreshold || m.shift>=m.shiftLimit)
                return Rating{failure,static_cast<unsigned>(m.shift)};
            ++m.shift;
        }
    }
}

template<std::size_t N,std::size_t W,std::uint64_t T,std::size_t Steps,class M>
auto boundedWalk(M& m,unsigned L,unsigned K,unsigned char mode,BoundCounters& counts)->decltype(m.advanceShift()){
 constexpr unsigned unlimited=std::numeric_limits<unsigned>::max();
 auto current=boundedAdvance<N,W,T>(m,unlimited,counts),best=current;
 m.parentRating=current;m.snapshotBest();
 for(std::size_t step=0;step<Steps;++step){
  m.snapshotPrev();auto old=m.shift;
  for(unsigned j=0;j<L;++j)m.mutate(mode,m.mutationSeed[step*score_bpp9000::MAX_CHANGES_PER_STEP+j]);
  unsigned bound=unlimited;
  // Exploit only. At the same starting shift the candidate must not have
  // more errors than current, unless it advances to a later shift.
  // An error count above the advance gate excludes that possibility.
  if(step>=K&&current.isValid()&&old==current.shift)
   bound=old==m.shiftLimit?current.error:std::max(current.error,M::advanceThreshold);
  auto trial=boundedAdvance<N,W,T>(m,bound,counts);
  bool keep=trial.isValid()&&(step<K?trial.errorWorseOrEqual(current):trial.isNotWorseThan(current));
  if(keep)current=trial;else{m.rollbackPrev();m.shift=old;}
  if(step>=K&&current.isValid()&&current.isNotWorseThan(best)){best=current;m.snapshotBest();}
 }
 m.shift=best.shift;return best;
}
