// Generate fresh offline candidate requests, run CPU control, verify independently.
// The same requests can be run by resident_search.cu without reference answers.
// Synthetic identity/anchor, pinned public targets. Never submits.
#include "job_bridge.h"
#include "search_packet.h"
#include "../fixed_point.h"
#include <iostream>
#include <memory>
#include <random>
#include <iterator>
#include <chrono>
using namespace live_job;
namespace p=search_packet;
static std::vector<unsigned char> read(const std::string& s){
 std::ifstream f(s,std::ios::binary);if(!f)throw std::runtime_error("snapshot missing");
 return {std::istreambuf_iterator<char>(f),std::istreambuf_iterator<char>()};
}
static Job snapshot(const std::string& dir){
 Job j;j.id="offline-search";j.epoch=241;j.anchor=100;j.freshness=10;j.root=true;j.threshold=4350;
 auto seed=read(dir+"/spectrum.bin");j.targets=read(dir+"/targets.bin");
 j.limit=999;std::ifstream(dir+"/limit.txt")>>j.limit;
 if(seed.size()!=32||j.limit>168||j.targets.size()!=8760+j.limit)throw std::runtime_error("snapshot shape");
 std::memcpy(j.spectrum.data(),seed.data(),32);
 KangarooTwelve(j.targets.data(),8760,j.firstFrameHash.data(),32);
 for(unsigned i=0;i<32;++i){j.publicKey[i]=i+91;j.anchorDigest[i]=i+43;}
 validate(j,241,101);return j;
}
static p::Request request(Miner& m,const Job& j,const Bytes32& nonce){
 p::Request r{};r.nonce=nonce;r.input=prepare(m,j,nonce,241,101,j.spectrum);
 p::validate(r);return r;
}
int main(int argc,char** argv){
 try{
  if(argc!=5)throw std::runtime_error("usage: search-tool generate snapshot requests count | cpu snapshot requests results | verify snapshot requests results");
  std::string mode=argv[1],path=argv[3];auto j=snapshot(argv[2]);
  std::vector<unsigned char> pool(POOL_VEC_PADDING_SIZE);generateRandom2Pool(j.spectrum.data(),pool.data());
  auto m=std::make_unique<Miner>();m->setPool(pool.data());
  if(mode=="generate"){
   unsigned n=std::stoul(argv[4]);if(!n||n>p::Max)throw std::runtime_error("count");
   std::vector<p::Request> a;std::mt19937 rng(0x48534e31u);
   for(unsigned i=0;i<n;++i){
    Bytes32 nonce;for(auto& x:nonce)x=rng()&255;
    nonce[0]=1;nonce[1]=0x20|(i%2?10:4);nonce[2]=i%3?0:64;
    nonce[3]=static_cast<unsigned char>(i);a.push_back(request(*m,j,nonce));
   }
   p::save(path,p::Requests,a);std::cout<<"NEW REQUESTS "<<n<<" no reference answers"<<std::endl;return 0;
  }
  auto a=p::load<p::Request>(path,p::Requests);
  // Rebuild every request from nonce + snapshot before allowing it to be used.
  for(const auto& r:a){
   auto regenerated=request(*m,j,r.nonce);
   if(std::memcmp(&r.input,&regenerated.input,sizeof(r.input)))throw std::runtime_error("request context mismatch");
  }
  if(mode=="cpu"){
   std::vector<p::Result> out;
   for(const auto& r:a){
    request(*m,j,r.nonce);
    auto ctl=std::make_unique<resident::Control>();
    while(!ctl->finished){
     auto score=fixedPointAdvance<1024,8760,100000>(*m);
     resident::complete(*ctl,m->neighborIndices,r.input,{score.error,score.shift});
     m->shift=ctl->start;
    }
    out.push_back(p::collect(r,*ctl,m->neighborIndices));
   }
   p::save(argv[4],p::Results,out);
   std::cout<<"CPU SEARCH "<<out.size()<<" new candidates; GPU not executed"<<std::endl;return 0;
  }
  if(mode!="verify")throw std::runtime_error("unknown mode");
  auto out=p::load<p::Result>(argv[4],p::Results);
  if(out.size()!=a.size())throw std::runtime_error("result count");
  unsigned hits=0,invalid=0;
  for(unsigned i=0;i<a.size();++i){
   const auto& r=a[i];const auto& o=out[i];
   if(r.nonce!=o.nonce)throw std::runtime_error("result nonce mismatch");
   request(*m,j,r.nonce);
   auto score=m->computeScoreFromCurrent(r.input.L,r.input.K,2);
   if(!walk_fixture::equal(o.best,{score.error,score.shift})||
      !walk_fixture::equal(o.parent,{m->parentRating.error,m->parentRating.shift})||
      std::memcmp(o.bestLinks,m->bestNeighborIndices,sizeof(o.bestLinks))||
      std::memcmp(o.finalLinks,m->neighborIndices,sizeof(o.finalLinks)))
    throw std::runtime_error("independent Qiner verification mismatch");
   bool hit=candidate(j,score,m->parentRating,241,101);hits+=hit;invalid+=!score.isValid();
   std::cout<<"VERIFIED CANDIDATE "<<i<<" score="<<score.error<<"/"<<score.shift<<" offline_hit="<<hit<<std::endl;
  }
  std::cout<<"NEW SEARCH VERIFIED "<<a.size()<<"/"<<a.size()<<" offline_hits="<<hits<<" invalid="<<invalid<<" submitted=0"<<std::endl;
  return 0;
 }catch(const std::exception& e){std::cerr<<e.what()<<std::endl;return 1;}
}
