#include "score_bpp9000.h"
#include "rolling_window.h"
#include "fixed_point.h"
#include <chrono>
#include <iostream>
#include <memory>
#include <random>
#include <stdexcept>
#include <algorithm>
#include <cstring>
using Clock=std::chrono::steady_clock;
struct Totals{double base=0,rolling=0,fast=0;unsigned cases=0;};
template<std::size_t N,std::size_t W,std::size_t S,std::uint64_t T,unsigned Floor>
void suite(unsigned count,unsigned kind,Totals& total){
 using M=score_bpp9000::Miner<18,1,W+S,W,T,3,N,4,Floor,S>;
 auto m=std::make_unique<M>();std::mt19937 rng(914719+kind);
 for(unsigned i=0;i<count;++i){
  m->controlIndex=rng()%N;m->outputIndex=(m->controlIndex+1+rng()%(N-1))%N;
  for(auto& n:m->curInitial)n=rng()%3;
  for(auto& n:m->neighborIndices)n=rng()%N;
  for(auto& n:m->curLut)n=rng()%3;
  for(auto& n:m->outputs)n[0]=rng()%2;
  if(kind==1||kind==2||kind==3){
   // Nonconstant random LUTs, engineered stable initial state.
   m->curInitial[m->controlIndex]=kind==2?M::TRIT_UNKNOWN:0;
   for(std::size_t n=0;n<N;++n){const auto* l=m->neighborIndices+3*n;
    auto idx=m->curInitial[l[0]]+3*m->curInitial[l[1]]+9*m->curInitial[l[2]];
    m->curLut[27*n+idx]=m->curInitial[n];}
   if(kind==3)for(auto& out:m->outputs)out[0]=m->curInitial[m->outputIndex];
  }
  if(kind==4){ // delayed fixed point; chain of copy LUTs
   m->controlIndex=0;m->outputIndex=1;
   for(std::size_t n=0;n<N;++n){
    m->neighborIndices[n*3]=n? n-1:0;
    for(unsigned j=0;j<27;++j)m->curLut[27*n+j]=n?j%3:0;
   }
  }
  if(kind==5){ // two-cycle, must NOT be treated as a fixed point
   for(std::size_t n=0;n<N;++n){m->curInitial[n]=rng()%2;m->neighborIndices[3*n]=n;
    for(unsigned j=0;j<27;++j)m->curLut[27*n+j]=(j%3==0)?1:0;}
  }
  const unsigned start=i%3==0?0:rng()%(S+1);
  m->shiftLimit=i%5==0?start:(kind==3?S:start+rng()%(S-start+1));
  m->shift=start;auto a=Clock::now();auto r=m->advanceShift();auto b=Clock::now();auto rs=m->shift;
  m->shift=start;auto x=rollingAdvance<N,W,T>(*m);auto c=Clock::now();auto xs=m->shift;
  m->shift=start;auto y=fixedPointAdvance<N,W,T>(*m);auto d=Clock::now();
  if(r.error!=x.error||r.shift!=x.shift||r.error!=y.error||r.shift!=y.shift||rs!=xs||rs!=m->shift)throw std::runtime_error("fixed point mismatch");
  total.base+=std::chrono::duration<double>(b-a).count();total.rolling+=std::chrono::duration<double>(c-b).count();total.fast+=std::chrono::duration<double>(d-c).count();++total.cases;
 }
}
int main(){
 try{
  Totals small;for(unsigned k=0;k<6;++k)suite<32,48,12,240,30>(120,k,small);
  auto print=[](const char* n,Totals t){std::cout<<n<<",cases="<<t.cases<<",reference_s="<<t.base<<",rolling_s="<<t.rolling<<",fixed_s="<<t.fast<<",rolling_over_fixed="<<t.rolling/t.fast<<"\n";};
  print("small",small);
  unsigned total=small.cases;const char* names[]={"random","stable_nonconstant","stable_timeout","stable_advance","delayed_fixed","two_cycle"};
  for(unsigned k=0;k<6;++k){Totals s;suite<1024,8760,168,100000,4350>(6,k,s);print(names[k],s);total+=s.cases;}
  std::cout<<"FIXED MATCH "<<total<<"/"<<total<<"\n";return 0;
 }catch(const std::exception& e){std::cerr<<e.what()<<"\n";return 1;}
}
