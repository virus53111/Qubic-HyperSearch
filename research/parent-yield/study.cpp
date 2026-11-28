// Compare canonical root restart vs extension from locally selected parent.
// Parent fixtures are synthetic and not accepted on-chain. No submissions.
#include "../integration/job_bridge.h"
#include "../batch/batch_fixture.h"
#include <iostream>
#include <memory>
#include <random>
#include <chrono>
#include <iterator>
using namespace live_job;
using Clock=std::chrono::steady_clock;
static std::vector<unsigned char> read(const std::string& p){
 std::ifstream f(p,std::ios::binary);if(!f)throw std::runtime_error("missing snapshot");
 return {std::istreambuf_iterator<char>(f),std::istreambuf_iterator<char>()};
}
static Miner::ANN ann(const walk_fixture::Case& c){
 Miner::ANN p{};
 for(unsigned i=0;i<1024*3;++i)p.neighbor[i]=static_cast<unsigned short>(c.bestLinks[i]);
 std::memcpy(p.initialNeuronValues,c.initial,sizeof(p.initialNeuronValues));
 std::memcpy(p.lut,c.lut,sizeof(p.lut));return p;
}
int main(int argc,char** argv){
 try{
  if(argc!=4)throw std::runtime_error("usage: parent-study snapshot batch128.bin shard");
  unsigned shard=std::stoul(argv[3]);if(shard>=4)throw std::runtime_error("shard");
  auto cases=batch_fixture::load(argv[2],128);
  Job j;j.id="parent-yield-offline";j.epoch=241;j.anchor=100;j.freshness=10;j.threshold=4350;
  std::string dir=argv[1];auto seed=read(dir+"/spectrum.bin");j.targets=read(dir+"/targets.bin");
  j.limit=999;std::ifstream(dir+"/limit.txt")>>j.limit;
  if(seed.size()!=32||j.limit>168||j.targets.size()!=8760+j.limit)throw std::runtime_error("snapshot shape");
  std::memcpy(j.spectrum.data(),seed.data(),32);
  KangarooTwelve(j.targets.data(),8760,j.firstFrameHash.data(),32);
  std::vector<unsigned char> pool(POOL_VEC_PADDING_SIZE);generateRandom2Pool(j.spectrum.data(),pool.data());
  auto m=std::make_unique<Miner>();m->setPool(pool.data());m->deriveControlOutput(j.spectrum.data());
  if(!m->loadTaskTargets(j.targets.data(),j.targets.size()))throw std::runtime_error("targets");
  unsigned rootHits=0,childFloor=0,childImproves=0,childEligible=0,legalAncestors=0,win=0,tie=0,loss=0;
  double rootSeconds=0,childSeconds=0;
  for(unsigned root=4*shard;root<4*shard+4;++root){
   // Select parent using only previous 8 canonical paths for this synthetic identity.
   unsigned selected=root*8;
   for(unsigned k=1;k<8;++k){
    auto a=cases[root*8+k].expected,b=cases[selected].expected;
    Rating ar{a.error,a.shift},br{b.error,b.shift};
    if(ar.isValid()&&(!br.isValid()||ar.isBetterThan(br)))selected=root*8+k;
   }
   const auto& c=cases[selected];Rating prior{c.expected.error,c.expected.shift};
   if(!prior.isValid()||c.limit!=j.limit||c.control!=m->controlIndex||c.output!=m->outputIndex||
      std::memcmp(c.targets,j.targets.data(),j.targets.size()))throw std::runtime_error("fixture mismatch");
   std::mt19937 rootRng(0x48535200u+root),freshRng(0x48535000u+root);
   for(auto& x:j.publicKey)x=rootRng()&255;
   for(auto& x:j.anchorDigest)x=freshRng()&255;
   Bytes32 nonce;for(auto& x:nonce)x=freshRng()&255;
   nonce[0]=1;nonce[1]=0x2a;nonce[2]=0;nonce[3]=root;
   if(!Miner::isCanonicalAntNonce(nonce.data()))throw std::runtime_error("nonce");
   Miner::ANN original; m->deriveRootANN(j.publicKey.data(),original);
   // All previous paths used the same immutable LUT/initial state for this identity.
   auto parent=ann(c);
   if(std::memcmp(parent.lut,original.lut,sizeof(parent.lut))||
      std::memcmp(parent.initialNeuronValues,original.initialNeuronValues,sizeof(parent.initialNeuronValues)))
    throw std::runtime_error("parent root material mismatch");
   bool ancestorFloor=prior.clearsFloor(j.threshold);legalAncestors+=ancestorFloor;
   Rating result[2]{},parentScore[2]{};double seconds[2]{};
   for(unsigned order=0;order<2;++order){
    unsigned mode=(root+order)%2;
    j.root=mode==0;j.parentShift=mode?prior.shift:0;j.parent=parent;
    validate(j,241,101);
    auto begin=Clock::now();
    result[mode]=m->computeScoreFromParent(mode?parent:original,j.parentShift,j.publicKey.data(),
                                           nonce.data(),j.anchorDigest.data(),j.limit);
    seconds[mode]=std::chrono::duration<double>(Clock::now()-begin).count();
    parentScore[mode]=m->parentRating;
   }
   if(!parentScore[1].isValid()||parentScore[1].error!=prior.error||parentScore[1].shift!=prior.shift)
    throw std::runtime_error("selected parent re-score mismatch");
   bool rh=result[0].isValid()&&result[0].clearsFloor(j.threshold);
   bool cf=result[1].isValid()&&result[1].clearsFloor(j.threshold);
   bool improve=result[1].isValid()&&result[1].isBetterThan(parentScore[1]);
   rootHits+=rh;childFloor+=cf;childImproves+=improve;childEligible+=cf&&improve;
   rootSeconds+=seconds[0];childSeconds+=seconds[1];
   if(result[1].isValid()&&(!result[0].isValid()||result[1].isBetterThan(result[0])))++win;
   else if(result[0].isValid()&&(!result[1].isValid()||result[0].isBetterThan(result[1])))++loss;else ++tie;
   std::cout<<"PARENT PAIR root="<<root<<" selected="<<selected<<" prior="<<prior.error<<"/"<<prior.shift
    <<" restart="<<result[0].error<<"/"<<result[0].shift<<" child="<<result[1].error<<"/"<<result[1].shift
    <<" root_hit="<<rh<<" child_floor="<<cf<<" child_improved="<<improve
    <<" ancestor_floor="<<ancestorFloor<<" root_s="<<seconds[0]<<" child_s="<<seconds[1]<<std::endl;
  }
  std::cout<<"PARENT STUDY shard="<<shard<<" pairs=4 root_hits="<<rootHits<<" child_floor="<<childFloor
   <<" child_improves="<<childImproves<<" conditional_child_eligible="<<childEligible
   <<" prior_root_floor="<<legalAncestors<<" wins="<<win<<" ties="<<tie<<" losses="<<loss
   <<" root_seconds="<<rootSeconds<<" child_seconds="<<childSeconds
   <<" submitted=0 paid=0 synthetic_only=1"<<std::endl;
  return 0;
 }catch(const std::exception& e){std::cerr<<e.what()<<std::endl;return 1;}
}
