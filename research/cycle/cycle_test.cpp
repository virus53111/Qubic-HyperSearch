// Exact bounded periodic-orbit acceleration, offline only.
// Brent checkpoints use full state equality, never a probabilistic hash.
// A repeat proves all subsequent states and emissions are periodic.
#include "score_bpp9000.h"
#include "fixed_point.h"
#include "live/resident_control.h"
#include <algorithm>
#include <array>
#include <chrono>
#include <cstring>
#include <iostream>
#include <memory>
#include <random>
#include <stdexcept>
#include <vector>

struct CycleStats {
    uint64_t rollouts=0, evaluated=0, skipped=0, fixed=0, periodic=0, silent=0;
};
template<size_t N,size_t W,uint64_t T,class M>
auto periodicAdvance(M& m,CycleStats& stats)->decltype(m.advanceShift()){
    using Rating=decltype(m.advanceShift());
    constexpr unsigned Cap=2048; // stop checking long chaotic orbits
    constexpr unsigned char NoEmit=3;
    std::array<unsigned char,N> a,b,checkpoint;
    std::array<unsigned char,W> ring;
    std::array<unsigned char,Cap> pattern;
    std::memcpy(a.data(),m.curInitial,N);
    std::memcpy(checkpoint.data(),a.data(),N);
    auto* prev=a.data();auto* next=b.data();
    unsigned power=1,len=0,period=0,phase=0;
    bool detect=true;
    const auto first=m.shift;
    uint64_t emitted=0,tick=0;
    unsigned errors=0;
    ++stats.rollouts;
    while(++tick<T){
        unsigned char symbol;
        if(period){
            symbol=pattern[phase];
            if(++phase==period)phase=0;
            ++stats.skipped;
        }else{
            for(size_t n=0;n<N;++n){
                const auto* l=m.neighborIndices+3*n;
                next[n]=m.curLut[27*n+prev[l[0]]+3u*prev[l[1]]+9u*prev[l[2]]];
            }
            std::swap(prev,next);
            ++stats.evaluated;
            symbol=prev[m.controlIndex]==M::TRIT_UNKNOWN?NoEmit:prev[m.outputIndex];
            if(detect){
                pattern[len++]=symbol;
                if(std::memcmp(prev,checkpoint.data(),N)==0){
                    period=len;phase=0;
                    if(period==1)++stats.fixed;else ++stats.periodic;
                    if(std::all_of(pattern.begin(),pattern.begin()+period,
                        [](unsigned char x){return x==NoEmit;})){
                        ++stats.silent;
                        stats.skipped+=T-1-tick;
                        return Rating{M::INFINITE_ERROR,static_cast<unsigned>(m.shift)};
                    }
                }else if(len==power){
                    if(power==Cap)detect=false;
                    else{
                        std::memcpy(checkpoint.data(),prev,N);
                        power*=2;len=0;
                    }
                }
            }else if((tick&31u)==1u && std::memcmp(prev,next,N)==0){
                // Preserve the established fixed-point fallback on long orbits.
                period=1;phase=0;pattern[0]=symbol;++stats.fixed;
                if(symbol==NoEmit){
                    ++stats.silent;stats.skipped+=T-1-tick;
                    return Rating{M::INFINITE_ERROR,static_cast<unsigned>(m.shift)};
                }
            }
        }
        if(symbol==NoEmit)continue;
        if(emitted>=first){
            auto offset=emitted-first,slot=offset%W;
            unsigned char miss=symbol!=m.outputs[emitted][0];
            if(offset>=W)errors-=ring[slot];
            ring[slot]=miss;errors+=miss;
        }
        ++emitted;
        if(emitted==m.shift+W){
            if(errors>M::advanceThreshold||m.shift>=m.shiftLimit)
                return Rating{errors,static_cast<unsigned>(m.shift)};
            ++m.shift;
        }
    }
    return Rating{M::INFINITE_ERROR,static_cast<unsigned>(m.shift)};
}
static bool same(auto a,auto b){return a.error==b.error&&a.shift==b.shift;}
static void synthetic(){
    using M=score_bpp9000::Miner<18,1,60,48,240,3,32,1000,30,12>;
    auto a=std::make_unique<M>(),b=std::make_unique<M>();
    std::mt19937 rng(193715);CycleStats counts;
    for(unsigned i=0;i<600;++i){
        a->controlIndex=0;a->outputIndex=1;
        for(auto& n:a->curInitial)n=rng()%3;
        for(auto& n:a->curLut)n=rng()%3;
        for(auto& n:a->neighborIndices)n=rng()%32;
        for(auto& n:a->outputs)n[0]=rng()%2;
        a->shift=i%13;a->shiftLimit=12;
        if(i%6<4){
            // Isolated self loops force exact period 1, 2 or 3;
            // exercise sparse emits, output unknown, and silent cycles.
            for(unsigned n=0;n<32;++n){
                for(unsigned j=0;j<3;++j)a->neighborIndices[3*n+j]=n;
                a->curInitial[n]=n%3;
                for(unsigned j=0;j<27;++j){
                    auto x=j%3;
                    a->curLut[27*n+j]=i%6==0?0:
                      i%6==1?(x==0?1:0):i%6==2?(x+1)%3:
                      n==0?2:(x+1)%3;
                }
            }
            if(i%6==0)for(auto& n:a->outputs)n[0]=0;
            if(i%6==2 && i%12==2)
                for(unsigned j=0;j<27;++j)a->curLut[j]=j%3==0?2:j%3==2?0:1;
        }
        *b=*a;auto r=a->advanceShift();
        auto q=periodicAdvance<32,48,240>(*b,counts);
        if(!same(r,q)||a->shift!=b->shift)throw std::runtime_error("periodic synthetic mismatch");
    }
    if(!counts.periodic||!counts.fixed||!counts.silent||!counts.skipped)
        throw std::runtime_error("cycle branches not exercised");
    std::cout<<"PERIODIC SYNTHETIC MATCH 600/600 fixed="<<counts.fixed
      <<" periodic="<<counts.periodic<<" silent="<<counts.silent<<" skipped="<<counts.skipped<<std::endl;
}
using Live=score_bpp9000::Miner<18,1,8928,8760,100000,3,1024,1000,4350,168>;
using Clock=std::chrono::steady_clock;
static double replay(const walk_fixture::Case& c,bool periodic,CycleStats& stats){
    auto m=std::make_unique<Live>();auto ctl=std::make_unique<resident::Control>();
    std::memcpy(m->neighborIndices,c.links,sizeof(c.links));
    std::memcpy(m->curLut,c.lut,sizeof(c.lut));
    std::memcpy(m->curInitial,c.initial,sizeof(c.initial));
    for(unsigned i=0;i<8928;++i)m->outputs[i][0]=c.targets[i];
    m->controlIndex=c.control;m->outputIndex=c.output;
    m->shift=c.start;m->shiftLimit=c.limit;
    auto t=Clock::now();
    while(!ctl->finished){
        auto r=periodic?periodicAdvance<1024,8760,100000>(*m,stats):
            fixedPointAdvance<1024,8760,100000>(*m);
        resident::complete(*ctl,m->neighborIndices,c,{r.error,r.shift});
        m->shift=ctl->start;
    }
    resident::verify(*ctl,m->neighborIndices,c);
    return std::chrono::duration<double>(Clock::now()-t).count();
}
int main(int argc,char** argv){
    try{
        synthetic();
        if(argc==1)return 0;
        if(argc!=2)throw std::runtime_error("usage: cycle-test [full-walk.bin]");
        auto fixtures=walk_fixture::load(argv[1]);
        std::vector<double> base,cycle;
        CycleStats stats;
        for(unsigned round=0;round<3;++round){
            double a=0,b=0;
            for(const auto& c:fixtures){
                if(round%2==0){a+=replay(c,false,stats);b+=replay(c,true,stats);}
                else{b+=replay(c,true,stats);a+=replay(c,false,stats);}
            }
            base.push_back(a);cycle.push_back(b);
            std::cout<<"PERIODIC ROUND "<<round+1<<" fixed_s="<<a<<" cycle_s="<<b
                <<" ratio="<<a/b<<std::endl;
        }
        std::sort(base.begin(),base.end());std::sort(cycle.begin(),cycle.end());
        std::cout<<"PERIODIC LIVE MATCH 18/18 fixed_median_s="<<base[1]
            <<" cycle_median_s="<<cycle[1]<<" ratio="<<base[1]/cycle[1]
            <<" rollouts="<<stats.rollouts<<" evaluated_ticks="<<stats.evaluated
            <<" skipped_ticks="<<stats.skipped<<" fixed="<<stats.fixed
            <<" periodic="<<stats.periodic<<" silent="<<stats.silent<<std::endl;
        return 0;
    }catch(const std::exception& e){std::cerr<<e.what()<<std::endl;return 1;}
}
