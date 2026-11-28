// Target-directed seed prefilter: exact single-edge probes before expensive canonical walks.
// L=1,K=0 means an accepted first-step rating cannot be lost from best-ever.
// No modified scorer, forged result, network, or submission; synthetic roots on real target fixture.
#include "score_bpp9000.h"
#include "../batch/batch_fixture.h"
#include "../fixed_point.h"
#include <algorithm>
#include <array>
#include <chrono>
#include <iostream>
#include <memory>
#include <random>
#include <set>
using M=score_bpp9000::Miner<18,1,8928,8760,100000,3,1024,1000,4350,168>;
namespace w=walk_fixture;
using R=score_bpp9000::Rating;
using Clock=std::chrono::steady_clock;
static constexpr unsigned N=1024, Links=3072, W=8760;
static void check(bool b,const char* s){if(!b)throw std::runtime_error(s);}
static void reset(M& m,const w::Case& c){
 std::memcpy(m.neighborIndices,c.links,sizeof(c.links));
 std::memcpy(m.curInitial,c.initial,sizeof(c.initial));
 std::memcpy(m.curLut,c.lut,sizeof(c.lut));
 m.shift=0;m.shiftLimit=c.limit;
}
static R score(M& m,const w::Case& c,unsigned slot,unsigned target){
 reset(m,c);m.neighborIndices[slot]=target;
 return fixedPointAdvance<N,W,100000>(m);
}
static unsigned targetFor(unsigned slot,unsigned t,const w::Case& c){
 return t==c.links[slot]?(t+1)%N:t;
}
static void profile(const w::Case& c){
 // Exact optimum over all binary sequences of period P, no assertion that ANN can realize it.
 for(unsigned p:{1u,2u,3u,4u,6u,8u,12u,24u,48u,168u,256u}){
  unsigned zero[256]{},one[256]{};
  for(unsigned i=0;i<W;++i)(c.targets[i]?one:zero)[i%p]++;
  unsigned error=0;for(unsigned i=0;i<p;++i)error+=std::min(zero[i],one[i]);
  std::cout<<"PERIOD LOWER BOUND p="<<p<<" error="<<error<<" floor="<<(error<=4350)<<std::endl;
 }
}
int main(int argc,char** argv){
 try{
  check(argc==4,"usage: directed batch128.bin spectrum.bin root");
  unsigned root=std::stoul(argv[3]);check(root<16,"root");
  auto cases=batch_fixture::load(argv[1],128);const auto& c=cases[root*8];
  std::array<unsigned char,32> seed{},pub{},anchor{},nonce{},hash{};
  std::ifstream f(argv[2],std::ios::binary);check(bool(f.read(reinterpret_cast<char*>(seed.data()),32))&&f.peek()==std::char_traits<char>::eof(),"spectrum");
  auto m=std::make_unique<M>();std::vector<unsigned char> pool(POOL_VEC_PADDING_SIZE);
  auto setup=Clock::now();generateRandom2Pool(seed.data(),pool.data());m->setPool(pool.data());
  std::mt19937 rootRng(0x48535200u+root);
  for(auto& x:pub)x=rootRng()&255;
  std::mt19937 aRng(0x48534100u+root);for(auto& x:anchor)x=aRng()&255;
  m->deriveControlOutput(seed.data());m->deriveRootMaterial(pub.data());m->applyRootMaterial();
  check(m->controlIndex==c.control&&m->outputIndex==c.output&&!std::memcmp(m->neighborIndices,c.links,sizeof(c.links))&&!std::memcmp(m->curLut,c.lut,sizeof(c.lut))&&!std::memcmp(m->curInitial,c.initial,sizeof(c.initial)),"root provenance mismatch");
  check(m->loadTaskTargets(c.targets,W+c.limit),"targets");
  reset(*m,c);auto parent=fixedPointAdvance<N,W,100000>(*m);
  reset(*m,c);auto pRef=m->advanceShift();check(parent.error==pRef.error&&parent.shift==pRef.shift,"parent mismatch");
  std::cout<<"ROOT "<<root<<" parent="<<parent.error<<"/"<<parent.shift<<" setup_s="<<std::chrono::duration<double>(Clock::now()-setup).count()<<std::endl;
  if(root==0)profile(c);
  // Fixed equal-budget study: direct control/output inputs vs uniformly random other inputs.
  // Random targets sampled WITHOUT replacement per slot; both arms evaluate 768 distinct edits.
  constexpr unsigned Budget=768;
  std::mt19937 rng(0x48534400u+root);
  std::vector<std::pair<unsigned,unsigned>> directed,random;
  std::set<std::pair<unsigned,unsigned>> unique;
  for(unsigned n:{c.control,c.output})for(unsigned k=0;k<3;++k){
   unsigned slot=n*3+k;
   while(unique.count({slot,c.links[slot]})==0){unique.insert({slot,c.links[slot]});}
   unsigned count=0;while(count<Budget/6){unsigned t=rng()%N;if(unique.insert({slot,t}).second){directed.emplace_back(slot,t);++count;}}
  }
  unique.clear();
  while(random.size()<Budget){
   unsigned slot=rng()%Links,t=rng()%N;
   if(slot/3==c.control||slot/3==c.output||t==c.links[slot])continue;
   if(unique.insert({slot,t}).second)random.emplace_back(slot,t);
  }
  std::vector<unsigned char> eligible(Links*N,0);
  unsigned allHits=0;
  for(unsigned arm=0;arm<2;++arm){
   unsigned good=0,invalid=0,improve=0;R best=R::worst();auto start=Clock::now();
   for(auto [slot,t]:(arm==0?directed:random)){
    auto r=score(*m,c,slot,t);
    if(!r.isValid()){++invalid;continue;}
    if(r.isBetterThan(parent))++improve;
    if(r.isBetterThan(best))best=r;
    // At K=0, first mutation is retained only if it is not worse than root.
    if(r.isNotWorseThan(parent)&&r.clearsFloor(4350)){
     // Independent canonical rollout verifies every alleged floor hit.
     reset(*m,c);m->neighborIndices[slot]=t;auto ref=m->advanceShift();
     check(r.error==ref.error&&r.shift==ref.shift,"proposal reference mismatch");
     eligible[slot*N+t]=1;++good;++allHits;
    }
   }
   std::cout<<"EDGE ARM "<<arm<<" root="<<root<<" evaluated="<<Budget<<" improved="<<improve<<" invalid="<<invalid
    <<" first_step_hits="<<good<<" best="<<best.error<<"/"<<best.shift<<" seconds="<<std::chrono::duration<double>(Clock::now()-start).count()<<std::endl;
  }
  if(!allHits){std::cout<<"NO QUALIFYING FIRST STEP; no seed scan or speedup claim"<<std::endl;return 0;}
  // Use only canonical K12/random2 first-word prefix, not an inverse or forged nonce.
  // Derive mutation stream exactly once for a selected nonce, then verify FULL walk.
  nonce[0]=1;nonce[1]=0x21;nonce[2]=0;nonce[12]=static_cast<unsigned char>(root);
  constexpr uint64_t Max=16000000;uint64_t attempts=0;bool found=false;auto start=Clock::now();
  for(uint64_t counter=0;counter<Max;++counter){
   std::memcpy(nonce.data()+3,&counter,8);
   unsigned char combined[96];std::memcpy(combined,pub.data(),32);std::memcpy(combined+32,nonce.data(),32);combined[32]=combined[33]=combined[34]=0;std::memcpy(combined+64,anchor.data(),32);
   KangarooTwelve(combined,96,hash.data(),32);
   uint32_t x;std::memcpy(&x,hash.data(),4);
   uint64_t a,b;std::memcpy(&a,pool.data()+8ull*(x>>6),8);std::memcpy(&b,pool.data()+8ull*(x>>6)+8,8);
   unsigned shift=x&63;uint64_t first=shift?(a>>shift)|(b<<(64-shift)):a;
   unsigned slot=first%Links,t=targetFor(slot,(first/Links)%N,c);
   ++attempts;
   if(!eligible[slot*N+t])continue;
   m->deriveMutationSeeds(pub.data(),nonce.data(),anchor.data());
   check(m->mutationSeed[0]==first,"prefix seed mismatch");
   reset(*m,c);auto full=m->computeScoreFromCurrent(1,0,2);
   check(full.isValid()&&full.clearsFloor(4350),"canonical full walk failed qualification");
   std::cout<<"CANONICAL QUALIFICATION root="<<root<<" attempts="<<attempts<<" score="<<full.error<<"/"<<full.shift<<" submitted=0"<<std::endl;
   found=true;break;
  }
  std::cout<<"SEED SEARCH attempts="<<attempts<<" verified_hits="<<found<<" seconds="<<std::chrono::duration<double>(Clock::now()-start).count()<<" paid=0"<<std::endl;
  return 0;
 }catch(const std::exception& e){std::cerr<<e.what()<<std::endl;return 1;}
}
