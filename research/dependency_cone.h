#pragma once
#include <array>
#include <cstdint>
#include <cstddef>
#include <utility>
#include "rolling_window.h"

// Offline only. Evaluate the transitive dependency cone of control and output.
// A constant LUT needs no input dependencies, but its original state at tick zero
// must remain intact because a downstream node may read that initial state.
template<std::size_t Population,std::size_t Width,std::uint64_t MaxTicks,bool Hybrid=false,class M>
auto coneAdvance(M& m) -> decltype(m.advanceShift()) {
    using Rating=decltype(m.advanceShift());
    if(m.shift==m.shiftLimit) return m.advanceShift();
    if constexpr(Hybrid){
        const auto* control=m.curLut+27*m.controlIndex;
        bool neverEmits=true;
        for(unsigned j=0;j<27;++j)if(control[j]!=M::TRIT_UNKNOWN){neverEmits=false;break;}
        if(neverEmits)return Rating{M::INFINITE_ERROR,static_cast<unsigned>(m.shift)};
    }
    std::array<unsigned char,Population> a{},b{},seen{};
    std::array<unsigned char,Width> errors{};
    std::array<std::size_t,Population> queue{},active{},constants{};
    std::array<unsigned char,Population> values{};
    std::size_t tail=0,na=0,nc=0;
    auto add=[&](std::size_t n){if(!seen[n]){seen[n]=1;queue[tail++]=n;}};
    add(m.controlIndex);add(m.outputIndex);
    for(std::size_t i=0;i<tail;++i){
        // Abort discovery early on dense graphs. Threshold is a heuristic, not a proof of speed.
        if constexpr(Hybrid)if(tail>Population/2)return rollingAdvance<Population,Width,MaxTicks>(m);
        auto n=queue[i];const auto* lut=m.curLut+27*n;
        bool constant=true;
        for(unsigned j=1;j<27;++j)if(lut[j]!=lut[0]){constant=false;break;}
        if(constant){constants[nc++]=n;values[n]=lut[0];}
        else {active[na++]=n;const auto* links=m.neighborIndices+3*n;for(unsigned j=0;j<3;++j)add(links[j]);}
    }
    for(std::size_t i=0;i<tail;++i){auto n=queue[i];a[n]=m.curInitial[n];}
    auto* prev=a.data();auto* next=b.data();
    const auto first=m.shift;std::uint64_t emitted=0,ticks=0;unsigned failure=0;
    while(true){
        if(++ticks>=MaxTicks)return Rating{M::INFINITE_ERROR,static_cast<unsigned>(m.shift)};
        for(std::size_t j=0;j<nc;++j){auto n=constants[j];next[n]=values[n];}
        for(std::size_t j=0;j<na;++j){auto n=active[j];const auto* links=m.neighborIndices+3*n;auto index=prev[links[0]]+3u*prev[links[1]]+9u*prev[links[2]];next[n]=m.curLut[27*n+index];}
        std::swap(prev,next);
        if(prev[m.controlIndex]==M::TRIT_UNKNOWN)continue;
        if(emitted>=first){auto offset=emitted-first;auto slot=offset%Width;auto mismatch=static_cast<unsigned char>(prev[m.outputIndex]!=m.outputs[emitted][0]);if(offset>=Width)failure-=errors[slot];errors[slot]=mismatch;failure+=mismatch;}
        ++emitted;
        if(emitted==m.shift+Width){if(failure>M::advanceThreshold||m.shift>=m.shiftLimit)return Rating{failure,static_cast<unsigned>(m.shift)};++m.shift;}
    }
}

 template<std::size_t Population,std::size_t Width,std::uint64_t MaxTicks,class M>
 auto hybridAdvance(M& m)->decltype(m.advanceShift()){return coneAdvance<Population,Width,MaxTicks,true>(m);}
