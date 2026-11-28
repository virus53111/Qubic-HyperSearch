// Root job capsule -> fresh canonical GPU requests -> independent Qiner verification.
// Local only. Never opens a socket, signs or submits; no private key.
#include "job_bridge.h"
#include "search_packet.h"
#include "../fixed_point.h"
#include <algorithm>
#include <chrono>
#include <iostream>
#include <memory>
#include <random>
#include <iterator>
using namespace live_job;
namespace p=search_packet;
using Byte=unsigned char;
static_assert(sizeof(unsigned)==4);
static unsigned u32(const Byte* b){return unsigned(b[0])|(unsigned(b[1])<<8)|(unsigned(b[2])<<16)|(unsigned(b[3])<<24);}
static unsigned u16(const Byte* b){return unsigned(b[0])|(unsigned(b[1])<<8);}
static void require(bool b,const char* why){if(!b)throw std::runtime_error(why);}
static Bytes32 digest(const Byte* data,size_t n){Bytes32 h{};KangarooTwelve(data,n,h.data(),32);return h;}
static Bytes32 identity(const Byte* s){
 Bytes32 key{};
 for(unsigned i=0;i<60;++i)require(s[i]>='A'&&s[i]<='Z',"invalid computor identity");
 for(unsigned i=0;i<4;++i){
  uint64_t n=0;
  for(int j=13;j>=0;--j){unsigned d=s[i*14+j]-'A';
   require(n<=(UINT64_MAX-d)/26,"noncanonical identity");n=n*26+d;}
  for(unsigned j=0;j<8;++j)key[i*8+j]=static_cast<Byte>(n>>(8*j));
 }
 auto h=digest(key.data(),32);unsigned sum=u32(h.data())&0x3ffff;
 for(unsigned i=56;i<60;++i){require(s[i]=='A'+sum%26,"identity checksum mismatch");sum/=26;}
 require(nonzero(key),"empty identity");return key;
}
static std::vector<Byte> read(const std::string& path){
 std::ifstream f(path,std::ios::binary|std::ios::ate);require(bool(f),"capsule missing");
 auto n=f.tellg();require(n>=0&&n<=200000,"capsule size");
 std::vector<Byte> v(static_cast<size_t>(n));f.seekg(0);
 require(bool(f.read(reinterpret_cast<char*>(v.data()),v.size())),"capsule read");return v;
}
struct Context{Job j;unsigned tick=0;};
static Context capsule(const std::string& path){
 // HSROOT01 | 60 ASCII computor ID | anchor, pool threshold (u32 LE)
 // | pool seed, anchor digest, topology hash, data hash (32B each)
 // | raw epoch context (120) | raw TickData (139376)
 // | raw current tick info (16) | raw task response (20+8760+limit).
 auto v=read(path);
 constexpr unsigned fixed=8+60+8+128+120+139376+16;
 require(v.size()>=fixed+20+8760&&v.size()<=fixed+20+8928,"capsule length");
 require(!std::memcmp(v.data(),"HSROOT01",8),"capsule magic");
 auto* s=v.data()+8;Context c;auto& j=c.j;j.id="local-root-job";j.root=true;
 j.publicKey=identity(s);s+=60;j.anchor=u32(s);j.threshold=u32(s+4);s+=8;
 std::memcpy(j.spectrum.data(),s,32);std::memcpy(j.anchorDigest.data(),s+32,32);
 std::memcpy(j.firstFrameHash.data(),s+96,32);
 auto* ec=s+128;
 require(!std::memcmp(s,ec,32)&&!std::memcmp(s+64,ec+32,32)&&!std::memcmp(s+96,ec+64,32),"pool context hash mismatch");
 unsigned net=u32(ec+96);j.freshness=u32(ec+100);j.epoch=u16(ec+116);
 require(net>0&&net<=8760&&j.threshold>0&&j.threshold<=8760,"threshold");
 // Conservative use of both thresholds; no claim that network floor is pool share rule.
 j.threshold=std::min(j.threshold,net);
 auto* td=ec+120;require(u16(td)<676&&u16(td+2)==j.epoch&&u32(td+4)==j.anchor,"TickData mismatch");
 auto th=digest(td,139376);Byte pre[36];std::memcpy(pre,s-8,4);std::memcpy(pre+4,th.data(),32);
 require(digest(pre,36)==j.anchorDigest,"anchor digest mismatch");
 auto* ti=td+139376;c.tick=u32(ti+4);
 require(u16(ti+2)==j.epoch&&j.anchor>=u32(ti+12),"tick epoch or initial mismatch");
 auto* task=ti+16;
 require(u32(task)>=j.anchor&&u32(task+4)==j.anchor&&u16(task+8)==j.epoch&&task[10]==1,"task header mismatch");
 j.limit=u32(task+16);require(j.limit<=168&&v.size()==fixed+20+8760+j.limit,"task length");
 j.targets.assign(task+20,task+20+8760+j.limit);
 validate(j,j.epoch,c.tick);
 return c;
}
static p::Request request(Miner& m,const Context& c,const Bytes32& nonce){
 p::Request r{};r.nonce=nonce;r.input=prepare(m,c.j,nonce,c.j.epoch,c.tick,c.j.spectrum);p::validate(r);return r;
}
static bool potential(const Context& c,const p::Result& x){
 return candidate(c.j,{x.best.error,x.best.shift},{x.parent.error,x.parent.shift},c.j.epoch,c.tick);
}
int main(int argc,char** argv){
 try{
  if(argc!=5)throw std::runtime_error("usage: root-job generate capsule requests count | cpu capsule requests results | verify capsule requests results");
  std::string mode=argv[1],path=argv[3];auto c=capsule(argv[2]);
  std::vector<Byte> pool(POOL_VEC_PADDING_SIZE);generateRandom2Pool(c.j.spectrum.data(),pool.data());
  auto m=std::make_unique<Miner>();m->setPool(pool.data());
  if(mode=="generate"){
   unsigned n=std::stoul(argv[4]);require(n>0&&n<=p::Max,"count");
   std::random_device rng;std::vector<p::Request> a;
   for(unsigned i=0;i<n;++i){
    Bytes32 nonce;for(auto& x:nonce)x=static_cast<Byte>(rng());
    nonce[0]=1;nonce[1]=0x20|10;nonce[2]=i%4?0:64;
    a.push_back(request(*m,c,nonce));
   }
   p::save(path,p::Requests,a);
   std::cout<<"ROOT REQUESTS "<<n<<" epoch="<<c.j.epoch<<" anchor="<<c.j.anchor<<" shift_limit="<<c.j.limit<<" snapshot_only=1 submitted=0"<<std::endl;return 0;
  }
  auto a=p::load<p::Request>(path,p::Requests);
  for(auto& r:a){auto expected=request(*m,c,r.nonce);require(!std::memcmp(&r.input,&expected.input,sizeof(r.input)),"request context mismatch");}
  if(mode=="cpu"){
   // CI reference input only; GPU execution is a separately supervised operation.
   std::vector<p::Result> out;
   for(auto& r:a){
    request(*m,c,r.nonce);auto ctl=std::make_unique<resident::Control>();
    while(!ctl->finished){auto s=fixedPointAdvance<1024,8760,100000>(*m);
     resident::complete(*ctl,m->neighborIndices,r.input,{s.error,s.shift});m->shift=ctl->start;}
    out.push_back(p::collect(r,*ctl,m->neighborIndices));
   }
   p::save(argv[4],p::Results,out);std::cout<<"ROOT CPU CONTROL "<<out.size()<<std::endl;return 0;
  }
  require(mode=="verify"||mode=="admit","mode");auto out=p::load<p::Result>(argv[4],p::Results);
  require(out.size()==a.size(),"result count");
  std::vector<unsigned> selected;
  unsigned best=0,hits=0;
  for(unsigned i=0;i<out.size();++i){
   require(a[i].nonce==out[i].nonce,"nonce mismatch");
   if(out[i].best.error!=p::Invalid&&(out[best].best.error==p::Invalid||walk_fixture::better(out[i].best,out[best].best)))best=i;
   if(potential(c,out[i])&&(mode!="admit"||out[i].best.shift==0)){++hits;selected.push_back(i);}
  }
  // For large batches verify every potential hit plus best negative control.
  // Never emit any verified claim for an unverified shortlist or excessive load.
  if(mode=="verify"&&std::find(selected.begin(),selected.end(),best)==selected.end())selected.push_back(best);
  if(mode=="verify"&&out.size()<=4){selected.clear();for(unsigned i=0;i<out.size();++i)selected.push_back(i);}
  require(selected.size()<=4,"too many candidates for bounded verification");
  unsigned verifiedHits=0;std::vector<std::pair<Bytes32,unsigned>> admitted;
  for(auto i:selected){
   auto& r=a[i];auto& o=out[i];request(*m,c,r.nonce);
   auto s=m->computeScoreFromCurrent(r.input.L,r.input.K,2);
   require(walk_fixture::equal(o.best,{s.error,s.shift})&&walk_fixture::equal(o.parent,{m->parentRating.error,m->parentRating.shift})&&
     !std::memcmp(o.bestLinks,m->bestNeighborIndices,sizeof(o.bestLinks))&&!std::memcmp(o.finalLinks,m->neighborIndices,sizeof(o.finalLinks)),"Qiner result mismatch");
   bool valid=candidate(c.j,s,m->parentRating,c.j.epoch,c.tick);verifiedHits+=valid;
   if(mode=="admit"&&valid&&s.shift==0)admitted.emplace_back(r.nonce,s.error);
  }
  require(verifiedHits==hits,"candidate count mismatch");
  if(mode=="admit"){const char* hex="0123456789abcdef";for(auto& x:admitted){std::cout<<"ADMITTED ";for(auto b:x.first)std::cout<<hex[b>>4]<<hex[b&15];std::cout<<" "<<x.second<<"\n";}std::cout<<"ADMISSION COMPLETE "<<admitted.size()<<" tested="<<out.size()<<" submitted=0\n";return 0;}
  std::cout<<"ROOT VERIFIED "<<selected.size()<<"/"<<out.size()<<" best="<<out[best].best.error<<"/"<<out[best].best.shift
    <<" snapshot_floor_hits="<<verifiedHits<<" submitted=0 accepted=0 paid=0"<<std::endl;return 0;
 }catch(const std::exception& e){std::cerr<<e.what()<<std::endl;return 1;}
}
