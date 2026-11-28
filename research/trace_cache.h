#pragma once
#include <array>
#include <cstdint>
#include <cstddef>
#include <cstring>
#include <utility>

// Trace of the exact LUT entries read during a deterministic rollout.
// All states are trits. A mutation to an unread entry cannot alter any
// state through the last graded emit, by induction on the recurrence.
template<std::size_t N>
using LutTrace=std::array<std::uint32_t,N>;
struct TraceCounters {std::uint64_t skipped=0,scored=0;};

template<std::size_t N,std::size_t W,std::uint64_t T,class M>
auto tracedAdvance(M& m,LutTrace<N>& used)->decltype(m.advanceShift()){
 using Rating=decltype(m.advanceShift());
 std::array<unsigned char,N> a,b;
 std::array<unsigned char,W> errors{};
 used.fill(0);
 for(std::size_t i=0;i<N;++i)a[i]=m.curInitial[i];
 auto* prev=a.data();auto* next=b.data();
 const auto first=m.shift;std::uint64_t emitted=0,ticks=0;unsigned failure=0;bool fixed=false;
 while(true){
  if(++ticks>=T)return Rating{M::INFINITE_ERROR,static_cast<unsigned>(m.shift)};
  if(!fixed){
   for(std::size_t n=0;n<N;++n){
    const auto* l=m.neighborIndices+3*n;
    unsigned idx=prev[l[0]]+3u*prev[l[1]]+9u*prev[l[2]];
    used[n]|=std::uint32_t(1)<<idx;
    next[n]=m.curLut[27*n+idx];
   }
   if((ticks&31u)==1u && std::memcmp(prev,next,N)==0)fixed=true;
   std::swap(prev,next);
  }
  if(prev[m.controlIndex]==M::TRIT_UNKNOWN){
   if(fixed)return Rating{M::INFINITE_ERROR,static_cast<unsigned>(m.shift)};
   continue;
  }
  if(emitted>=first){
   auto off=emitted-first;auto slot=off%W;
   auto mismatch=static_cast<unsigned char>(prev[m.outputIndex]!=m.outputs[emitted][0]);
   if(off>=W)failure-=errors[slot];
   errors[slot]=mismatch;failure+=mismatch;
  }
  ++emitted;
  if(emitted==m.shift+W){
   if(failure>M::advanceThreshold||m.shift>=m.shiftLimit)return Rating{failure,static_cast<unsigned>(m.shift)};
   ++m.shift;
  }
 }
}

// Never reuse a trace across identities, tasks, start/wire mutations or
// invalid results. When the current final shift is the next start shift,
// the final scored window is unchanged, and the same stop condition holds.
// The trace includes every tick from the original initial state, even
// before the first graded window.
template<std::size_t N,std::size_t W,std::uint64_t T,std::size_t Steps,class M>
auto traceWalk(M& m,unsigned L,unsigned K,unsigned char mode,TraceCounters& counters)->decltype(m.advanceShift()){
 LutTrace<N> saved{},trialTrace{};
 auto current=tracedAdvance<N,W,T>(m,saved),best=current;
 ++counters.scored;m.parentRating=current;m.snapshotBest();
 for(std::size_t step=0;step<Steps;++step){
  m.snapshotPrev();const auto old=m.shift;
  bool reuse=mode==score_bpp9000::BPP9000_MODE_LUT&&current.isValid()&&old==current.shift;
  for(unsigned j=0;j<L;++j){
   auto seed=m.mutationSeed[step*score_bpp9000::MAX_CHANGES_PER_STEP+j];
   if(reuse){
    auto idx=(seed>>1)%(N*27);
    if(saved[idx/27]&(std::uint32_t(1)<<(idx%27)))reuse=false;
   }
   m.mutate(mode,seed);
  }
  auto trial=current;
  if(reuse)++counters.skipped;
  else {trial=tracedAdvance<N,W,T>(m,trialTrace);++counters.scored;}
  bool keep=trial.isValid()&&(step<K?trial.errorWorseOrEqual(current):trial.isNotWorseThan(current));
  if(keep){
   current=trial;
   if(!reuse)saved.swap(trialTrace);
  }else{m.rollbackPrev();m.shift=old;}
  if(step>=K&&current.isValid()&&current.isNotWorseThan(best)){best=current;m.snapshotBest();}
 }
 m.shift=best.shift;return best;
}
