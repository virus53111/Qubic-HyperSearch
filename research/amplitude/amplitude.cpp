// Held-out canonical mutation-amplitude study. No submissions or keys.
// Full walks only: no prefix-based stopping. Synthetic distinct roots/anchors.
#include "score_bpp9000.h"
#include "fixed_point.h"
#include <algorithm>
#include <chrono>
#include <cstring>
#include <fstream>
#include <iomanip>
#include <iostream>
#include <memory>
#include <random>
#include <stdexcept>
#include <string>
#include <vector>
using M=score_bpp9000::Miner<18,1,8928,8760,100000,3,1024,1000,4350,168>;
using R=decltype(std::declval<M>().advanceShift());
using Clock=std::chrono::steady_clock;
constexpr unsigned Steps=1000,Prefix=128,Groups=4,Choices=6,Keep=2;
static std::vector<unsigned char> read(const std::string& path){
 std::ifstream in(path,std::ios::binary);if(!in)throw std::runtime_error("missing snapshot file");
 return {std::istreambuf_iterator<char>(in),std::istreambuf_iterator<char>()};
}
struct Path{
 unsigned L,K,group;R prefix{},final{};
 double prefixSeconds=0,fullSeconds=0;
};
static bool same(R a,R b){return a.error==b.error&&a.shift==b.shift;}
static bool hit(R r,unsigned threshold){return r.isValid()&&r.clearsFloor(threshold);}
static bool better(R a,R b){
 if(a.isValid()!=b.isValid())return a.isValid();
 return a.isBetterThan(b);
}
static Path walk(M& m,unsigned group,unsigned L,unsigned K){
 Path p{};p.group=group;p.L=L;p.K=K;
 auto t=Clock::now();
 auto cur=fixedPointAdvance<1024,8760,100000>(m),best=cur;m.parentRating=cur;m.snapshotBest();
 for(unsigned step=0;step<Steps;++step){
  m.snapshotPrev();auto shift=m.shift;
  for(unsigned j=0;j<L;++j)m.mutate(2,m.mutationSeed[step*score_bpp9000::MAX_CHANGES_PER_STEP+j]);
  auto trial=fixedPointAdvance<1024,8760,100000>(m);
  bool keep=trial.isValid()&&(step<K?trial.errorWorseOrEqual(cur):trial.isNotWorseThan(cur));
  if(keep)cur=trial;else{m.rollbackPrev();m.shift=shift;}
  if(step>=K&&cur.isValid()&&cur.isNotWorseThan(best)){best=cur;m.snapshotBest();}
  if(step+1==Prefix){p.prefix=best;p.prefixSeconds=std::chrono::duration<double>(Clock::now()-t).count();}
 }
 m.shift=best.shift;p.final=best;p.fullSeconds=std::chrono::duration<double>(Clock::now()-t).count();return p;
}
int main(int argc,char** argv){
 try{
  if(argc!=3)throw std::runtime_error("usage: amplitude snapshot-dir epoch-threshold");
  std::string dir=argv[1];auto seed=read(dir+"/spectrum.bin"),targets=read(dir+"/targets.bin");
  unsigned limit=999,threshold=std::stoul(argv[2]);std::ifstream(dir+"/limit.txt")>>limit;
  if(seed.size()!=32||limit>168||targets.size()!=8760+limit||!threshold||threshold>8760)
   throw std::runtime_error("invalid snapshot");
  for(auto t:targets)if(t>1)throw std::runtime_error("invalid target");
  std::vector<unsigned char> pool(POOL_VEC_PADDING_SIZE);generateRandom2Pool(seed.data(),pool.data());
  auto m=std::make_unique<M>(),reference=std::make_unique<M>();m->setPool(pool.data());m->deriveControlOutput(seed.data());
  if(!m->loadTaskTargets(targets.data(),targets.size()))throw std::runtime_error("invalid targets");
  // Deterministic new artificial identities and anchors, not actual keys.
  // Four matched blocks, each with a distinct root; every arm runs to completion.
  std::mt19937 rng(28112026u);
  unsigned char pub[32]{},anchor[32]{},nonce[32]{};
  struct Arm {unsigned hits=0,invalid=0;double seconds=0;std::vector<R> final;};
  Arm arms[6];
  unsigned checks=0,highWins=0,ties=0,lowWins=0;
  std::cout<<std::fixed<<std::setprecision(6)<<"AMPLITUDE threshold="<<threshold
    <<" roots=4 L=4,10 K=0,64,255 paths=24"<<std::endl;
  for(unsigned root=0;root<4;++root){
   for(auto& x:pub)x=rng()&255;
   for(auto& x:anchor)x=rng()&255;
   for(auto& x:nonce)x=rng()&255;
   nonce[0]=1;
   m->deriveRootMaterial(pub);
   R results[6]{};
   for(unsigned order=0;order<6;++order){
    unsigned arm=(order+root)%6,L=arm<3?4:10,K=arm%3==0?0:arm%3==1?64:255;
    nonce[1]=0x20|L;nonce[2]=K;
    if(!M::isCanonicalAntNonce(nonce))throw std::runtime_error("noncanonical nonce");
    m->applyRootMaterial();m->deriveMutationSeeds(pub,nonce,anchor);m->shift=0;m->shiftLimit=limit;
    if(order==0)*reference=*m;
    auto p=walk(*m,root,L,K);
    if(order==0){
      auto r=reference->computeScoreFromCurrent(L,K,2);
      if(!same(r,p.final)||!same(reference->parentRating,m->parentRating)||
       std::memcmp(reference->neighborIndices,m->neighborIndices,sizeof(m->neighborIndices))||
       std::memcmp(reference->bestNeighborIndices,m->bestNeighborIndices,sizeof(m->bestNeighborIndices)))
       throw std::runtime_error("amplitude reference mismatch");
      ++checks;
    }
    auto& a=arms[arm];a.seconds+=p.fullSeconds;a.hits+=hit(p.final,threshold);
    a.invalid+=!p.final.isValid();a.final.push_back(p.final);results[arm]=p.final;
    std::cout<<"AMPLITUDE PATH root="<<root<<" L="<<L<<" K="<<K<<" final="
      <<p.final.error<<"/"<<p.final.shift<<" hit="<<hit(p.final,threshold)
      <<" seconds="<<p.fullSeconds<<std::endl;
   }
   for(unsigned k=0;k<3;++k){
     if(same(results[k],results[k+3]))++ties;
     else if(better(results[k+3],results[k]))++highWins;
     else ++lowWins;
   }
  }
  unsigned hits=0;
  for(unsigned arm=0;arm<6;++arm){
    auto& a=arms[arm];hits+=a.hits;
    std::sort(a.final.begin(),a.final.end(),[](auto x,auto y){return better(x,y);});
    unsigned L=arm<3?4:10,K=arm%3==0?0:arm%3==1?64:255;
    std::cout<<"AMPLITUDE ARM L="<<L<<" K="<<K<<" hits="<<a.hits
      <<" invalid="<<a.invalid<<" seconds="<<a.seconds<<" hits_per_s="<<a.hits/a.seconds
      <<" middle_scores="<<a.final[1].error<<"/"<<a.final[1].shift<<","
      <<a.final[2].error<<"/"<<a.final[2].shift<<std::endl;
  }
  std::cout<<"AMPLITUDE REFERENCE MATCH "<<checks<<"/4 high_wins="<<highWins
    <<" low_wins="<<lowWins<<" ties="<<ties<<" hits="<<hits<<"/24"<<std::endl;
  if(!hits)std::cout<<"NO QUALIFYING ROOT HITS: ranking is exploratory, no yield multiplier."<<std::endl;
  return 0;
 }catch(const std::exception& e){std::cerr<<e.what()<<std::endl;return 1;}
}
