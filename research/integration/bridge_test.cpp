#include "job_bridge.h"
#include "../live/resident_control.h"
#include "../fixed_point.h"
#include <iostream>
#include <memory>
#include <iterator>
#include <algorithm>
using namespace live_job;
static std::vector<unsigned char> read(const std::string& p){
 std::ifstream in(p,std::ios::binary);
 if(!in)throw std::runtime_error("missing snapshot");
 return {std::istreambuf_iterator<char>(in),std::istreambuf_iterator<char>()};
}
static void require(bool b){if(!b)throw std::runtime_error("bridge assertion");}
static void rejects(auto f){bool rejected=false;try{f();}catch(const std::exception&){rejected=true;}require(rejected);}
int main(int argc,char** argv){
 try{
  Job j;j.id="offline-fixture";j.epoch=241;j.anchor=100;j.freshness=10;j.limit=5;j.threshold=4350;
  require(candidate(j,{4350,0},{5000,0},241,101));
  require(!candidate(j,{4351,0},{5000,0},241,101));
  require(!candidate(j,{0,0},{5000,0},241,110));
  require(!candidate(j,{0,0},{5000,0},242,101));
  j.root=false;j.parentShift=1;
  require(candidate(j,{4000,2},{3000,1},241,101));
  require(!candidate(j,{4000,1},{4000,1},241,101));
  require(!candidate(j,{4000,1},{3999,1},241,101));
  require(!candidate(j,{0,0},{4000,1},241,101));
  require(!candidate(j,{0,6},{4000,1},241,101));
  require(!candidate(j,{0,1},Rating::worst(),241,101));
  require(!candidate(j,Rating::worst(),{4000,1},241,101));
  std::cout<<"ADMISSION GATES 11/11"<<std::endl;
  if(argc!=2)throw std::runtime_error("usage: bridge-test snapshot");
  std::string dir=argv[1];auto seed=read(dir+"/spectrum.bin");j.targets=read(dir+"/targets.bin");
  unsigned limit=999;std::ifstream(dir+"/limit.txt")>>limit;require(seed.size()==32&&limit<=168);
  j.limit=limit;std::memcpy(j.spectrum.data(),seed.data(),32);
  KangarooTwelve(j.targets.data(),8760,j.firstFrameHash.data(),32);
  for(unsigned i=0;i<32;++i){j.publicKey[i]=i+17;j.anchorDigest[i]=i+79;}
  std::vector<unsigned char> pool(POOL_VEC_PADDING_SIZE);generateRandom2Pool(j.spectrum.data(),pool.data());
  auto a=std::make_unique<Miner>(),b=std::make_unique<Miner>();
  a->setPool(pool.data());b->setPool(pool.data());
  Bytes32 nonce{};nonce[0]=1;nonce[1]=0x2a;nonce[2]=0;
  j.root=true;j.parentShift=0;
  validate(j,241,101);
  auto bad=j;bad.firstFrameHash[0]^=1;rejects([&]{validate(bad,241,101);});
  bad=j;bad.root=false;bad.parent.neighbor[0]=1024;rejects([&]{validate(bad,241,101);});
  bad=j;bad.targets[0]=2;rejects([&]{validate(bad,241,101);});
  auto wrong=j.spectrum;wrong[0]^=1;rejects([&]{prepare(*a,j,nonce,241,101,wrong);});
  auto invalid=nonce;invalid[1]=10;rejects([&]{prepare(*a,j,invalid,241,101,j.spectrum);});
  std::cout<<"CONTEXT REJECTIONS 5/5"<<std::endl;
  for(unsigned mode=0;mode<3;++mode){
   if(mode){j.root=false;j.parentShift=mode==2?std::min(1u,j.limit):0u;}
   nonce[3]=mode+1;
   auto c=prepare(*a,j,nonce,241,101,j.spectrum);
   b->deriveControlOutput(j.spectrum.data());require(b->loadTaskTargets(j.targets.data(),j.targets.size()));
   Miner::ANN parent;
   if(j.root)b->deriveRootANN(j.publicKey.data(),parent);else parent=j.parent;
   auto result=b->computeScoreFromParent(parent,j.parentShift,j.publicKey.data(),nonce.data(),j.anchorDigest.data(),j.limit);
   c.expected={result.error,result.shift};c.parent={b->parentRating.error,b->parentRating.shift};
   std::memcpy(c.bestLinks,b->bestNeighborIndices,sizeof(c.bestLinks));
   std::memcpy(c.finalLinks,b->neighborIndices,sizeof(c.finalLinks));
   walk_fixture::validate(c);
   auto ctl=std::make_unique<resident::Control>();
   while(!ctl->finished){
    auto r=fixedPointAdvance<1024,8760,100000>(*a);
    resident::complete(*ctl,a->neighborIndices,c,{r.error,r.shift});a->shift=ctl->start;
   }
   resident::verify(*ctl,a->neighborIndices,c);
   b->getBestANN(j.parent); // artificial local parent, not an accepted on-chain node
   std::cout<<"BRIDGE MATCH root="<<j.root<<" start="<<j.parentShift<<" parent="
    <<c.parent.error<<"/"<<c.parent.shift<<" child="<<result.error<<"/"<<result.shift
    <<" eligible_offline="<<candidate(j,result,b->parentRating,241,101)<<std::endl;
  }
  std::cout<<"BRIDGE FULL MATCH 3/3; OFFLINE ONLY; NO SUBMISSION"<<std::endl;
  return 0;
 }catch(const std::exception& e){std::cerr<<e.what()<<std::endl;return 1;}
}
