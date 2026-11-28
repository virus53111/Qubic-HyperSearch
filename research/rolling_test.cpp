#include "score_bpp9000.h"
#include "rolling_window.h"
#include <algorithm>
#include <chrono>
#include <iostream>
#include <memory>
#include <random>
#include <stdexcept>
#include <string>
#include <vector>

using Clock=std::chrono::steady_clock;
struct Totals { double base=0,fast=0; unsigned tests=0; };
template<std::size_t N,std::size_t W,std::size_t S,std::uint64_t T,unsigned Floor>
void suite(unsigned count, Totals& sum, unsigned type, bool measure=true) {
    using M=score_bpp9000::Miner<18,1,W+S,W,T,3,N,4,Floor,S>;
    auto m=std::make_unique<M>();
    std::mt19937 rng(704191u+type);
    for(unsigned i=0;i<count;++i) {
        m->controlIndex=0; m->outputIndex=1;
        for(auto& n:m->curInitial) n=rng()%3;
        for(auto& n:m->neighborIndices) n=rng()%N;
        for(auto& n:m->curLut) n=rng()%3;
        for(auto& n:m->outputs) n[0]=rng()%2;
        if(type!=0) {
            // Controlled fixtures: guaranteed advance, first failing frame, or timeout.
            for(unsigned k=0;k<27;++k) {
                m->curLut[k]=type==3?2:0;
                m->curLut[27+k]=0;
            }
            for(std::size_t k=0;k<W+S;++k) m->outputs[k][0]=type==2 && k>=W?1:0;
        }
        const unsigned begin=(i%3==0)?0:rng()%(S+1);
        const unsigned limit=begin+(rng()%(S-begin+1));
        // Large fixtures include a full-window advancement.
        m->shiftLimit=(type==1&&i==0)?S:limit;
        const unsigned start=(type==1&&i==0)?0:begin;
        m->shift=start;
        auto t=Clock::now(); const auto base=m->advanceShift();
        auto u=Clock::now(); m->shift=start;
        const auto fast=rollingAdvance<N,W,T>(*m);
        auto v=Clock::now();
        if(base.error!=fast.error || base.shift!=fast.shift || m->shift!=base.shift)
            throw std::runtime_error("rating mismatch");
        if(measure){sum.base+=std::chrono::duration<double>(u-t).count();sum.fast+=std::chrono::duration<double>(v-u).count();}
        ++sum.tests;
    }
}
int main() {
    try {
        Totals small;
        for(unsigned type=0;type<4;++type) suite<32,48,12,240,30>(120,small,type);
        Totals random,advancing,timeout;
        suite<1024,8760,168,100000,4350>(2,random,0);
        suite<1024,8760,168,100000,4350>(1,advancing,1);
        suite<1024,8760,168,100000,4350>(1,timeout,3);
        auto print=[](const char* name,Totals t) {std::cout<<name<<",cases="<<t.tests<<",reference_s="<<t.base<<",candidate_s="<<t.fast<<",ratio="<<(t.fast>0?t.base/t.fast:0)<<"\n";};
        print("small_controlled",small); print("production_dimensions_random",random);
        print("production_dimensions_forced_advance",advancing);print("production_dimensions_timeout",timeout);
        std::cout<<"MATCH: "<<small.tests+random.tests+advancing.tests+timeout.tests<<" / "<<small.tests+random.tests+advancing.tests+timeout.tests<<"\n";
        return 0;
    } catch(const std::exception& e){std::cerr<<e.what()<<"\n";return 1;}
}
