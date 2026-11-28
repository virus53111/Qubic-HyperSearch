// Compare canonical nonce search policies using captured mainnet task targets.
// No submissions. Complete all paths to evaluate a predeclared prefix screen
// counterfactually, including missed hits, rather than claiming an estimated win.
#include "score_bpp9000.h"
#include "fixed_point.h"
#include <algorithm>
#include <chrono>
#include <cstring>
#include <fstream>
#include <iomanip>
#include <iostream>
#include <memory>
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
  if(argc!=3)throw std::runtime_error("usage: strategy snapshot-dir epoch-threshold");
  std::string dir=argv[1];auto seed=read(dir+"/spectrum.bin"),targets=read(dir+"/targets.bin");
  unsigned limit=999,threshold=std::stoul(argv[2]);std::ifstream(dir+"/limit.txt")>>limit;
  if(seed.size()!=32||limit>168||targets.size()!=8760+limit||!threshold||threshold>8760)throw std::runtime_error("invalid snapshot");
  for(auto t:targets)if(t>1)throw std::runtime_error("invalid target");
  std::vector<unsigned char> pool(POOL_VEC_PADDING_SIZE);generateRandom2Pool(seed.data(),pool.data());
  auto m=std::make_unique<M>(),reference=std::make_unique<M>();m->setPool(pool.data());m->deriveControlOutput(seed.data());
  if(!m->loadTaskTargets(targets.data(),targets.size()))throw std::runtime_error("invalid targets");
  unsigned char pub[32]{},anchor[32]{},nonce[32]{};
  for(unsigned i=0;i<32;++i){pub[i]=i+1;anchor[i]=i+37;}
  m->deriveRootMaterial(pub);
  double full=0,screen=0;unsigned allHits=0,screenHits=0,missed=0,bestRetained=0,checks=0;
  unsigned baselineHits=0;double baselineTime=0;
  std::cout<<std::fixed<<std::setprecision(6)<<"STRATEGY threshold="<<threshold<<" groups="<<Groups<<" choices="<<Choices<<" prefix="<<Prefix<<" keep="<<Keep<<"\n";
  for(unsigned group=0;group<Groups;++group){
   std::vector<Path> paths;
   for(unsigned choice=0;choice<Choices;++choice){
    unsigned L=choice/2==0?1:choice/2==1?4:10,K=choice%2?64:0;
    nonce[0]=1;nonce[1]=0x20|L;nonce[2]=K;nonce[3]=0x91+group;
    if(!M::isCanonicalAntNonce(nonce))throw std::runtime_error("noncanonical nonce");
    m->applyRootMaterial();m->deriveMutationSeeds(pub,nonce,anchor);m->shift=0;m->shiftLimit=limit;
    if(choice==group%Choices)*reference=*m;
    auto p=walk(*m,group,L,K);
    if(choice==group%Choices){
     auto r=reference->computeScoreFromCurrent(L,K,2);
     if(!same(r,p.final)||!same(reference->parentRating,m->parentRating)||std::memcmp(reference->neighborIndices,m->neighborIndices,sizeof(m->neighborIndices))||std::memcmp(reference->bestNeighborIndices,m->bestNeighborIndices,sizeof(m->bestNeighborIndices)))throw std::runtime_error("strategy scorer mismatch");
     ++checks;
    }
    paths.push_back(p);full+=p.fullSeconds;screen+=p.prefixSeconds;allHits+=hit(p.final,threshold);
    if(L==4&&K==64){baselineHits+=hit(p.final,threshold);baselineTime+=p.fullSeconds;}
    std::cout<<"PATH group="<<group<<" L="<<L<<" K="<<K<<" prefix="<<p.prefix.error<<"/"<<p.prefix.shift<<" final="<<p.final.error<<"/"<<p.final.shift<<" hit="<<hit(p.final,threshold)<<" seconds="<<p.fullSeconds<<std::endl;
   }
   auto best=std::max_element(paths.begin(),paths.end(),[](auto a,auto b){return better(b.final,a.final);})->final;
   std::stable_sort(paths.begin(),paths.end(),[](auto a,auto b){return better(a.prefix,b.prefix);});
   bool retained=false;
   for(unsigned i=0;i<paths.size();++i){
    const auto& p=paths[i];
    if(i<Keep){screen+=p.fullSeconds-p.prefixSeconds;screenHits+=hit(p.final,threshold);retained|=same(p.final,best);}
    else missed+=hit(p.final,threshold);
   }
   bestRetained+=retained;
   std::cout<<"GROUP "<<group<<" best="<<best.error<<"/"<<best.shift<<" retained="<<retained<<std::endl;
  }
  std::cout<<"STRATEGY REFERENCE MATCH "<<checks<<"/"<<Groups<<std::endl;
  std::cout<<"STRATEGY SUMMARY full_walks="<<Groups*Choices<<" selected_walks="<<Groups*Keep<<" full_seconds="<<full<<" simulated_screen_seconds="<<screen<<" compute_ratio="<<full/screen<<" all_hits="<<allHits<<" retained_hits="<<screenHits<<" missed_hits="<<missed<<" best_retained="<<bestRetained<<"/"<<Groups<<" fixed_L4_K64_hits="<<baselineHits<<" fixed_seconds="<<baselineTime<<std::endl;
  if(!allHits)std::cout<<"NO QUALIFYING ROOT HITS: no yield multiplier can be estimated."<<std::endl;
  else std::cout<<"OFFLINE QUALIFYING HITS PER SECOND ratio="<<(screenHits/screen)/(allHits/full)<<" (not paid shares)"<<std::endl;
  return 0;
 }catch(const std::exception& e){std::cerr<<e.what()<<std::endl;return 1;}
}
