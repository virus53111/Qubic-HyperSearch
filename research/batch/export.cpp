// Produce distinct canonical Qiner reference walks from one pinned public task.
// Synthetic root identities and anchor digests only; never signs/submits.
#include "score_bpp9000.h"
#include "batch_fixture.h"
#include <chrono>
#include <iostream>
#include <memory>
#include <random>
#include <iterator>
#include <string>
using M=score_bpp9000::Miner<18,1,8928,8760,100000,3,1024,1000,4350,168>;
using Clock=std::chrono::steady_clock;
static std::vector<unsigned char> read(const std::string& p){
 std::ifstream f(p,std::ios::binary);
 if(!f)throw std::runtime_error("missing snapshot file");
 return {std::istreambuf_iterator<char>(f),std::istreambuf_iterator<char>()};
}
int main(int argc,char** argv){
 try{
  if(argc!=4)throw std::runtime_error("usage: batch-export snapshot shard output");
  std::string dir=argv[1];
  unsigned shard=std::stoul(argv[2]);
  if(shard>=batch_fixture::ShardCount)throw std::runtime_error("invalid shard");
  auto targets=read(dir+"/targets.bin"),seed=read(dir+"/spectrum.bin");
  unsigned limit=999;std::ifstream(dir+"/limit.txt")>>limit;
  if(seed.size()!=32||limit>168||targets.size()!=8760+limit)throw std::runtime_error("snapshot shape");
  for(auto t:targets)if(t>1)throw std::runtime_error("invalid target");
  std::vector<unsigned char> pool(POOL_VEC_PADDING_SIZE);
  generateRandom2Pool(seed.data(),pool.data());
  auto m=std::make_unique<M>();
  m->setPool(pool.data());m->deriveControlOutput(seed.data());
  if(!m->loadTaskTargets(targets.data(),targets.size()))throw std::runtime_error("target load");
  std::vector<walk_fixture::Case> cases(batch_fixture::PerShard);
  for(unsigned i=0;i<cases.size();++i){
   const unsigned id=shard*batch_fixture::PerShard+i;
   // 16 independent synthetic roots; eight distinct mutation streams per root.
   // Fixed design before results, balanced L=4/10, K=0/64 across each shard.
   std::mt19937 rootRng(0x48535200u+id/8),walkRng(0x48534200u+id);
   unsigned char pub[32],anchor[32],nonce[32];
   for(auto& x:pub)x=rootRng()&255;
   for(auto& x:anchor)x=walkRng()&255;
   for(auto& x:nonce)x=walkRng()&255;
   unsigned L=id%2?10:4,K=(id/2)%2?64:0;
   nonce[0]=1;nonce[1]=0x20|L;nonce[2]=K;
   nonce[3]=static_cast<unsigned char>(id);
   if(!M::isCanonicalAntNonce(nonce))throw std::runtime_error("noncanonical nonce");
   m->deriveRootMaterial(pub);m->applyRootMaterial();m->deriveMutationSeeds(pub,nonce,anchor);
   m->shift=0;m->shiftLimit=limit;
   auto& c=cases[i];c.control=m->controlIndex;c.output=m->outputIndex;
   c.start=0;c.limit=limit;c.L=L;c.K=K;
   std::memcpy(c.links,m->neighborIndices,sizeof(c.links));
   std::memcpy(c.lut,m->curLut,sizeof(c.lut));
   std::memcpy(c.initial,m->curInitial,sizeof(c.initial));
   std::memcpy(c.targets,targets.data(),targets.size());
   std::memcpy(c.seeds,m->mutationSeed,sizeof(c.seeds));
   auto start=Clock::now();
   auto rating=m->computeScoreFromCurrent(L,K,2);
   c.expected={rating.error,rating.shift};
   c.parent={m->parentRating.error,m->parentRating.shift};
   std::memcpy(c.bestLinks,m->bestNeighborIndices,sizeof(c.bestLinks));
   std::memcpy(c.finalLinks,m->neighborIndices,sizeof(c.finalLinks));
   walk_fixture::validate(c);
   std::cout<<"BATCH REFERENCE id="<<id<<" L="<<L<<" K="<<K<<" rating="
    <<rating.error<<"/"<<rating.shift<<" seconds="
    <<std::chrono::duration<double>(Clock::now()-start).count()<<std::endl;
  }
  batch_fixture::save(argv[3],cases);
  std::cout<<"BATCH SHARD "<<shard<<" REFERENCE "<<cases.size()<<"/"<<cases.size()<<std::endl;
  return 0;
 }catch(const std::exception& e){std::cerr<<e.what()<<std::endl;return 1;}
}
