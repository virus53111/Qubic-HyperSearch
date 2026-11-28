#include "score_bpp9000.h"
#include "rolling_window.h"
#include "dependency_cone.h"
#include <chrono>
#include <iostream>
#include <memory>
#include <random>
#include <stdexcept>
using Clock=std::chrono::steady_clock;
struct Totals{double reference=0,rolling=0,cone=0,hybrid=0;unsigned cases=0;};
template<std::size_t N,std::size_t W,std::size_t S,std::uint64_t T,unsigned Floor>
void suite(unsigned count,unsigned kind,Totals& totals){
 using M=score_bpp9000::Miner<18,1,W+S,W,T,3,N,4,Floor,S>;
 auto m=std::make_unique<M>();std::mt19937 rng(193472u+kind);
 for(unsigned i=0;i<count;++i){
  m->controlIndex=0;m->outputIndex=1;
  for(auto& n:m->curInitial)n=rng()%3;
  for(auto& n:m->neighborIndices)n=rng()%N;
  for(auto& n:m->curLut)n=rng()%3;
  for(auto& n:m->outputs)n[0]=rng()%2;
  if(kind==1){ // sparse synthetic cone, with nonconstant LUTs
   auto k=N/8;
   for(std::size_t n=0;n<k;++n)for(unsigned j=0;j<3;++j)m->neighborIndices[3*n+j]=rng()%k;
  }
  if(kind==2){ // constant nodes, including constant output and control
   for(std::size_t n=0;n<N;++n)if(n<2||rng()%4==0){auto v=rng()%2;for(unsigned j=0;j<27;++j)m->curLut[27*n+j]=v;}
  }
  if(kind==3){ // timeout
   for(unsigned j=0;j<27;++j)m->curLut[j]=M::TRIT_UNKNOWN;
  }
  if(kind>=5){ // upstream root material layout and mutation operations, synthetic seeds and targets
   for(auto& n:m->rootMaterial.lut)n=static_cast<unsigned char>(rng());
   for(auto& n:m->rootMaterial.start)n=static_cast<unsigned char>(rng());
   for(auto& n:m->rootMaterial.wire)n=(static_cast<unsigned long long>(rng())<<32)|rng();
   m->applyRootMaterial();m->controlIndex=rng()%N;m->outputIndex=(m->controlIndex+1+rng()%(N-1))%N;
   if(kind==6)for(unsigned j=0;j<64;++j)m->mutate(2,(static_cast<unsigned long long>(rng())<<32)|rng());
  }
  if(kind==4){ // known output with initially different constant input (tick-zero semantics)
   for(unsigned j=0;j<27;++j){m->curLut[j]=0;m->curLut[54+j]=1;m->curLut[27+j]=j%3;}
   m->neighborIndices[3]=2;m->curInitial[2]=0;
  }
  unsigned start=i%3==0?0:rng()%(S+1);m->shiftLimit=start+rng()%(S-start+1);
  m->shift=start;auto a=Clock::now();auto r=m->advanceShift();auto b=Clock::now();
  auto finalRef=m->shift;m->shift=start;auto x=rollingAdvance<N,W,T>(*m);auto c=Clock::now();
  auto finalRolling=m->shift;m->shift=start;auto y=coneAdvance<N,W,T>(*m);auto d=Clock::now();auto finalCone=m->shift;m->shift=start;auto z=hybridAdvance<N,W,T>(*m);auto e=Clock::now();
  if(r.error!=x.error||r.shift!=x.shift||r.error!=y.error||r.shift!=y.shift||finalRef!=finalRolling||finalRef!=finalCone||r.error!=z.error||r.shift!=z.shift||finalRef!=m->shift)throw std::runtime_error("dependency cone mismatch");
  totals.reference+=std::chrono::duration<double>(b-a).count();totals.rolling+=std::chrono::duration<double>(c-b).count();totals.cone+=std::chrono::duration<double>(d-c).count();totals.hybrid+=std::chrono::duration<double>(e-d).count();++totals.cases;
 }
}
int main(){
 try{
  Totals small;for(unsigned k=0;k<7;++k)suite<32,48,12,240,30>(120,k,small);
  auto print=[](const char* n,Totals t){std::cout<<n<<",cases="<<t.cases<<",reference_s="<<t.reference<<",rolling_s="<<t.rolling<<",cone_s="<<t.cone<<",rolling_over_cone="<<t.rolling/t.cone<<",hybrid_s="<<t.hybrid<<",rolling_over_hybrid="<<t.rolling/t.hybrid<<"\n";};
  print("small",small);
  unsigned total=small.cases;const char* names[]={"random","sparse_synthetic","constant_synthetic","timeout","initial_constant_transition","upstream_root_layout","upstream_mutated_layout"};
  for(unsigned k=0;k<7;++k){Totals s;suite<1024,8760,168,100000,4350>(8,k,s);print(names[k],s);total+=s.cases;}
  std::cout<<"MATCH "<<total<<"/"<<total<<"\n";return 0;
 }catch(const std::exception& e){std::cerr<<e.what()<<"\n";return 1;}
}
