#include "score_bpp9000.h"
#include "walk_fixture.h"
#include "fixed_point.h"
#include "bounded_walk.h"
#include "vector_walk.h"
#include <fstream>
#include <iostream>
#include <chrono>
#include <memory>
#include <cstring>
#include <stdexcept>
#include <vector>
#include <string>
using Clock=std::chrono::steady_clock;
constexpr unsigned N=1024,W=8760,S=168,T=100000,Steps=1000;
using M=score_bpp9000::Miner<18,1,W+S,W,T,3,N,Steps,4350,S>;
static std::vector<unsigned char> read(const std::string& path){
 std::ifstream in(path,std::ios::binary);
 if(!in)throw std::runtime_error("snapshot file missing");
 return {std::istreambuf_iterator<char>(in),std::istreambuf_iterator<char>()};
}
static bool same(auto a,auto b){return a.error==b.error&&a.shift==b.shift;}
static bool states(M& a,M& b){
 return a.shift==b.shift&&same(a.parentRating,b.parentRating)&&
  std::memcmp(a.bestInitial,b.bestInitial,sizeof(a.bestInitial))==0&&
  std::memcmp(a.bestLut,b.bestLut,sizeof(a.bestLut))==0&&
  std::memcmp(a.bestNeighborIndices,b.bestNeighborIndices,sizeof(a.bestNeighborIndices))==0&&
  std::memcmp(a.curInitial,b.curInitial,sizeof(a.curInitial))==0&&
  std::memcmp(a.curLut,b.curLut,sizeof(a.curLut))==0&&
  std::memcmp(a.neighborIndices,b.neighborIndices,sizeof(a.neighborIndices))==0;
}
int main(int argc,char** argv){
 try{
  if(argc!=2)throw std::runtime_error("snapshot directory required");
  std::string dir=argv[1];
  auto targets=read(dir+"/targets.bin"),seed=read(dir+"/spectrum.bin");
  unsigned limit=999;std::ifstream(dir+"/limit.txt")>>limit;
  if(seed.size()!=32||limit>S||targets.size()!=W+limit)throw std::runtime_error("snapshot shape");
  for(auto x:targets)if(x>1)throw std::runtime_error("invalid target");
  // Actual epoch random2 pool and task data, artificial public key and anchor digest.
  // Never used to sign or submit a solution.
  std::vector<unsigned char> pool(POOL_VEC_PADDING_SIZE);
  generateRandom2Pool(seed.data(),pool.data());
  auto a=std::make_unique<M>(),b=std::make_unique<M>(),c=std::make_unique<M>();
  a->setPool(pool.data());a->deriveControlOutput(seed.data());
  if(!a->loadTaskTargets(targets.data(),targets.size()))throw std::runtime_error("target load");
  unsigned char pub[32]{},anchor[32]{},nonce[32]{};
  for(unsigned i=0;i<32;++i){pub[i]=i+1;anchor[i]=i+37;}
  std::vector<walk_fixture::Case> exported(3);
  for(unsigned trial=0;trial<3;++trial){
   unsigned L=trial==0?1:trial==1?4:10,K=trial*64;
   nonce[0]=1;nonce[1]=0x20|L;nonce[2]=K;nonce[3]=trial+1;
   if(!M::isCanonicalAntNonce(nonce))throw std::runtime_error("nonce is noncanonical");
   a->deriveRootMaterial(pub);a->applyRootMaterial();a->deriveMutationSeeds(pub,nonce,anchor);
   a->shift=0;a->shiftLimit=limit;
   auto& rec=exported[trial];rec.control=a->controlIndex;rec.output=a->outputIndex;rec.start=0;rec.limit=limit;rec.L=L;rec.K=K;
   std::memcpy(rec.links,a->neighborIndices,sizeof(rec.links));std::memcpy(rec.lut,a->curLut,sizeof(rec.lut));std::memcpy(rec.initial,a->curInitial,sizeof(rec.initial));std::memcpy(rec.targets,targets.data(),targets.size());std::memcpy(rec.seeds,a->mutationSeed,sizeof(rec.seeds));
   *b=*a;*c=*a; // pool is shared; no owned vector
   auto t=Clock::now();auto r=a->computeScoreFromCurrent(L,K,2);auto u=Clock::now();
   auto q=candidateWalk<Steps>(*b,L,K,2,[](M& m){return fixedPointAdvance<N,W,T>(m);});auto v=Clock::now();
   BoundCounters counts;auto z=boundedWalk<N,W,T,Steps>(*c,L,K,2,counts);auto end=Clock::now();
   if(!same(r,q)||!states(*a,*b)||!same(r,z)||!states(*a,*c))throw std::runtime_error("live-target complete walk mismatch");
   rec.expected={r.error,r.shift};rec.parent={a->parentRating.error,a->parentRating.shift};std::memcpy(rec.bestLinks,a->bestNeighborIndices,sizeof(rec.bestLinks));std::memcpy(rec.finalLinks,a->neighborIndices,sizeof(rec.finalLinks));
   double ref=std::chrono::duration<double>(u-t).count(),candidate=std::chrono::duration<double>(v-u).count();
   std::cout<<"LIVE TARGET WALK "<<trial+1<<" L="<<L<<" K="<<K<<" steps="<<Steps<<" rating="<<r.error<<"/"<<r.shift<<" reference_s="<<ref<<" candidate_s="<<candidate<<" speedup="<<ref/candidate<<" bounded_s="<<std::chrono::duration<double>(end-v).count()<<" bounded_speedup="<<ref/std::chrono::duration<double>(end-v).count()<<" rejected_early="<<counts.rejected<<" rollouts="<<counts.rollouts<<" avoided_first_frame_emits="<<counts.avoidedFirstFrameEmits<<std::endl;
  }
  walk_fixture::save(dir+"/full-walk.bin",exported);
  std::cout<<"LIVE TARGET WALK MATCH 3/3 (synthetic identity and anchor; no submission)"<<std::endl;
  return 0;
 }catch(const std::exception& e){std::cerr<<e.what()<<std::endl;return 1;}
}
