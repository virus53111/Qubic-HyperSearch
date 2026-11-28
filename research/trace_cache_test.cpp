#include "score_bpp9000.h"
#include "rolling_window.h"
#include "fixed_point.h"
#include "vector_walk.h"
#include "trace_cache.h"
#include <iostream>
#include <chrono>
#include <random>
#include <memory>
#include <cstring>
#include <stdexcept>
using Clock=std::chrono::steady_clock;
struct Totals{double reference=0,fixed=0,cache=0;unsigned cases=0;TraceCounters counters;};
template<std::size_t N,std::size_t W,std::size_t S,std::uint64_t T,std::size_t Steps,unsigned Floor>
void suite(unsigned count,unsigned kind,Totals& sum){
 using M=score_bpp9000::Miner<18,1,W+S,W,T,3,N,Steps,Floor,S>;
 auto a=std::make_unique<M>(),b=std::make_unique<M>(),c=std::make_unique<M>();std::mt19937 rng(19471+Steps+kind);
 auto same=[](auto x,auto y){return x.error==y.error&&x.shift==y.shift;};
 auto buffers=[](const M& x,const M& y){
  return x.shift==y.shift&&std::memcmp(x.bestInitial,y.bestInitial,sizeof(x.bestInitial))==0&&std::memcmp(x.bestLut,y.bestLut,sizeof(x.bestLut))==0&&std::memcmp(x.bestNeighborIndices,y.bestNeighborIndices,sizeof(x.bestNeighborIndices))==0&&std::memcmp(x.curInitial,y.curInitial,sizeof(x.curInitial))==0&&std::memcmp(x.curLut,y.curLut,sizeof(x.curLut))==0&&std::memcmp(x.neighborIndices,y.neighborIndices,sizeof(x.neighborIndices))==0;
 };
 for(unsigned i=0;i<count;++i){
  a->controlIndex=rng()%N;a->outputIndex=(a->controlIndex+1+rng()%(N-1))%N;
  for(auto& n:a->rootMaterial.lut)n=static_cast<unsigned char>(rng());
  for(auto& n:a->rootMaterial.start)n=static_cast<unsigned char>(rng());
  for(auto& n:a->rootMaterial.wire)n=(static_cast<unsigned long long>(rng())<<32)|rng();
  a->applyRootMaterial();
  for(auto& n:a->outputs)n[0]=rng()%2;
  for(auto& n:a->mutationSeed)n=(static_cast<unsigned long long>(rng())<<32)|rng();
  if(kind==1||kind==2){ // nonconstant LUTs, engineered stable state
   a->curInitial[a->controlIndex]=kind==2?M::TRIT_UNKNOWN:0;
   for(std::size_t n=0;n<N;++n){
    const auto* l=a->neighborIndices+3*n;unsigned idx=a->curInitial[l[0]]+3*a->curInitial[l[1]]+9*a->curInitial[l[2]];
    a->curLut[27*n+idx]=a->curInitial[n];
   }
  }
  if(kind==3){ // sparse topology, still nonconstant LUTs
   a->controlIndex=0;a->outputIndex=1;for(std::size_t n=0;n<N/8;++n)for(unsigned j=0;j<3;++j)a->neighborIndices[3*n+j]=rng()%(N/8);
  }
  a->shift=i%2==0?0:rng()%(S+1);a->shiftLimit=i%3==0?a->shift:std::min<unsigned>(S,a->shift+2);
  unsigned L=1+i%10,K=i%3==0?0:Steps/3;
  unsigned char mode=kind==4?1+i%2:3;
  *b=*a;*c=*a;
  auto t=Clock::now();auto r=a->computeScoreFromCurrent(L,K,mode);auto u=Clock::now();
  auto x=candidateWalk<Steps>(*b,L,K,mode,[](M& m){return fixedPointAdvance<N,W,T>(m);});auto v=Clock::now();
  auto y=traceWalk<N,W,T,Steps>(*c,L,K,mode,sum.counters);auto w=Clock::now();
  if(!same(r,x)||!same(r,y)||!same(a->parentRating,b->parentRating)||!same(a->parentRating,c->parentRating)||!buffers(*a,*b)||!buffers(*a,*c))throw std::runtime_error("trace walk mismatch");
  sum.reference+=std::chrono::duration<double>(u-t).count();sum.fixed+=std::chrono::duration<double>(v-u).count();sum.cache+=std::chrono::duration<double>(w-v).count();++sum.cases;
 }
}
int main(){
 try{
  Totals small;for(unsigned k=0;k<5;++k)suite<32,48,12,240,1000,30>(6,k,small);
  auto print=[](const char* n,Totals t){std::cout<<n<<",cases="<<t.cases<<",reference_s="<<t.reference<<",fixed_s="<<t.fixed<<",cache_s="<<t.cache<<",fixed_over_cache="<<t.fixed/t.cache<<",skipped="<<t.counters.skipped<<",scored="<<t.counters.scored<<"\n";};
  print("1000_steps_small",small);
  unsigned total=small.cases;const char* names[]={"dense_random","engineered_stable","engineered_timeout","sparse_synthetic","non_lut_mutations"};
  for(unsigned k=0;k<5;++k){Totals s;suite<1024,8760,168,100000,16,4350>(6,k,s);print(names[k],s);total+=s.cases;}
  std::cout<<"TRACE MATCH "<<total<<"/"<<total<<"\n";return 0;
 }catch(const std::exception& e){std::cerr<<e.what()<<"\n";return 1;}
}
