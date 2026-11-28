#include "score_bpp9000.h"
#include "bounded_walk.h"
#include <iostream>
#include <random>
#include <memory>
#include <cstring>
#include <stdexcept>
using M=score_bpp9000::Miner<18,1,60,48,240,3,32,1000,30,12>;
static bool same(auto x,auto y){return x.error==y.error&&x.shift==y.shift;}
int main(){
 try{
 auto a=std::make_unique<M>(),b=std::make_unique<M>();std::mt19937 rng(597412);
 BoundCounters all;
 for(unsigned i=0;i<60;++i){
  a->controlIndex=0;a->outputIndex=1;
  for(auto& n:a->curInitial)n=rng()%3;for(auto& n:a->curLut)n=rng()%3;
  for(auto& n:a->neighborIndices)n=rng()%32;for(auto& n:a->outputs)n[0]=rng()%2;
  for(auto& n:a->mutationSeed)n=(static_cast<unsigned long long>(rng())<<32)|rng();
  if(i%4==0){for(unsigned j=0;j<27;++j)a->curLut[j]=0;}
  if(i%4==1){for(unsigned j=0;j<27;++j)a->curLut[j]=2;}
  if(i%4==2){for(unsigned j=0;j<27;++j){a->curLut[j]=0;a->curLut[27+j]=0;}for(auto& n:a->outputs)n[0]=0;}
  a->shift=i%3==0?0:rng()%13;a->shiftLimit=i%5==0?a->shift:12;
  unsigned L=1+i%10,K=i%3==0?0:i%3==1?255:1000;
  *b=*a;
  auto r=a->computeScoreFromCurrent(L,K,2);auto q=boundedWalk<32,48,240,1000>(*b,L,K,2,all);
  if(!same(r,q)||!same(a->parentRating,b->parentRating)||a->shift!=b->shift||std::memcmp(a->bestInitial,b->bestInitial,sizeof(a->bestInitial))||std::memcmp(a->bestNeighborIndices,b->bestNeighborIndices,sizeof(a->bestNeighborIndices))||std::memcmp(a->bestLut,b->bestLut,sizeof(a->bestLut))||std::memcmp(a->curInitial,b->curInitial,sizeof(a->curInitial))||std::memcmp(a->neighborIndices,b->neighborIndices,sizeof(a->neighborIndices))||std::memcmp(a->curLut,b->curLut,sizeof(a->curLut)))throw std::runtime_error("bounded walk mismatch");
 }
 if(all.rejected==0)throw std::runtime_error("early rejection was not exercised");
 std::cout<<"BOUNDED MATCH 60/60; early="<<all.rejected<<" rollouts="<<all.rollouts<<" avoided_first_frame_emits="<<all.avoidedFirstFrameEmits<<"\n";
 return 0;
 }catch(const std::exception& e){std::cerr<<e.what()<<"\n";return 1;}
}
