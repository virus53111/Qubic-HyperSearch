#include "score_bpp9000.h"
#include "rolling_window.h"
#include "vector_walk.h"
#include <iostream>
#include <chrono>
#include <random>
#include <memory>
#include <cstring>
#include <stdexcept>
using Clock=std::chrono::steady_clock;
struct Totals{double reference=0,rolling=0,vector=0;unsigned cases=0;};
template<std::size_t N,std::size_t W,std::size_t S,std::uint64_t T,std::size_t Steps,unsigned Floor>
void suite(unsigned count,Totals& sum){
 using M=score_bpp9000::Miner<18,1,W+S,W,T,3,N,Steps,Floor,S>;
 auto a=std::make_unique<M>(),b=std::make_unique<M>(),c=std::make_unique<M>();std::mt19937 rng(481121+Steps);
 auto same=[](const auto& x,const auto& y){return x.error==y.error&&x.shift==y.shift;};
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
  if(i%5==1){for(unsigned j=0;j<27;++j)a->curLut[27*a->controlIndex+j]=M::TRIT_UNKNOWN;}
  if(i%5==2){for(unsigned j=0;j<27;++j){a->curLut[27*a->controlIndex+j]=0;a->curLut[27*a->outputIndex+j]=1;}for(auto& n:a->outputs)n[0]=1;}
  a->shift=rng()%(S+1);a->shiftLimit=i%5==2?S:a->shift+rng()%(S-a->shift+1);
  unsigned L=1+i%10,K=i%3==0?0:Steps/3;unsigned char mode=1+i%3;
  *b=*a;*c=*a;
  auto t=Clock::now();auto r=a->computeScoreFromCurrent(L,K,mode);auto u=Clock::now();
  auto x=candidateWalk<Steps>(*b,L,K,mode,[](M& m){return rollingAdvance<N,W,T>(m);});auto v=Clock::now();
  auto y=candidateWalk<Steps>(*c,L,K,mode,[](M& m){return vectorAdvance<N,W,T>(m);});auto w=Clock::now();
  if(!same(r,x)||!same(r,y)||!same(a->parentRating,b->parentRating)||!same(a->parentRating,c->parentRating)||!buffers(*a,*b)||!buffers(*a,*c))throw std::runtime_error("complete walk mismatch");
  sum.reference+=std::chrono::duration<double>(u-t).count();sum.rolling+=std::chrono::duration<double>(v-u).count();sum.vector+=std::chrono::duration<double>(w-v).count();++sum.cases;
 }
}
int main(){
 try{
  Totals small,dense;
  suite<32,48,12,240,1000,30>(24,small);
  suite<1024,8760,168,100000,16,4350>(15,dense);
  auto print=[](const char* n,Totals t){std::cout<<n<<",cases="<<t.cases<<",reference_s="<<t.reference<<",rolling_s="<<t.rolling<<",vector_s="<<t.vector<<",rolling_over_vector="<<t.rolling/t.vector<<"\n";};
  print("1000_steps_small",small);print("16_steps_production_dimensions",dense);
  std::cout<<"WALK MATCH "<<small.cases+dense.cases<<"/"<<small.cases+dense.cases<<"\n";return 0;
 }catch(const std::exception& e){std::cerr<<e.what()<<"\n";return 1;}
}
