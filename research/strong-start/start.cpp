// Condition canonical nonce sampling on strong first mutation; charge selection cost.
// Real public target fixture; synthetic root/anchor only. Full upstream walk every trial.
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
#include <unordered_set>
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

struct Ranked{unsigned slot,target;R rating;};
static uint64_t word(uint32_t x,const std::vector<unsigned char>& pool){
 uint64_t a,b;std::memcpy(&a,pool.data()+8ull*(x>>6),8);std::memcpy(&b,pool.data()+8ull*(x>>6)+8,8);
 unsigned s=x&63;return s?(a>>s)|(b<<(64-s)):a;
}
static unsigned editId(uint64_t seed,const w::Case& c){
 unsigned slot=seed%Links;return slot*N+targetFor(slot,(seed/Links)%N,c);
}
int main(int argc,char** argv){
 try{
  check(argc==4,"usage: biased-start batch128.bin spectrum.bin root");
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

  constexpr unsigned Probe=768,Keep=32,Rep=4;
  auto prep=Clock::now();
  std::mt19937 rng(0x48535600u+root);
  std::vector<Ranked> ranked;std::set<unsigned> used;
  for(unsigned n:{c.control,c.output})for(unsigned k=0;k<3;++k){
   unsigned slot=n*3+k,count=0;
   while(count<Probe/6){
    unsigned t=rng()%N;if(t==c.links[slot]||!used.insert(slot*N+t).second)continue;
    ++count;reset(*m,c);m->shift=parent.shift;m->neighborIndices[slot]=t;
    auto rating=fixedPointAdvance<N,W,100000>(*m);
    if(rating.isValid()&&rating.isBetterThan(parent))ranked.push_back({slot,t,rating});
   }
  }
  std::sort(ranked.begin(),ranked.end(),[](auto a,auto b){
   if(a.rating.isBetterThan(b.rating))return true;if(b.rating.isBetterThan(a.rating))return false;
   return a.slot*N+a.target<b.slot*N+b.target;
  });
  std::unordered_set<unsigned> wanted;
  for(unsigned k=0;k<std::min<unsigned>(Keep,ranked.size());++k)wanted.insert(ranked[k].slot*N+ranked[k].target);
  double prepSeconds=std::chrono::duration<double>(Clock::now()-prep).count();
  std::cout<<"BIAS PREP root="<<root<<" evaluated="<<Probe<<" retained="<<wanted.size()<<" seconds="<<prepSeconds<<std::endl;
  if(wanted.empty()){std::cout<<"NO STRONG START"<<std::endl;return 0;}
  unsigned char combined[96]{};std::memcpy(combined,pub.data(),32);std::memcpy(combined+64,anchor.data(),32);
  struct Item{std::array<unsigned char,32> nonce;uint64_t first;};
  for(unsigned L:{1u,10u}){
   std::vector<Item> screened,uniform;
   uint64_t attempts=0;auto scan=Clock::now();
   for(uint64_t counter=0;counter<8000000&&screened.size()<Rep;++counter){
    nonce.fill(0);nonce[0]=1;nonce[1]=0x20|L;nonce[2]=0;
    std::memcpy(nonce.data()+3,&counter,8);nonce[12]=static_cast<unsigned char>(root);nonce[13]=static_cast<unsigned char>(L);
    std::memcpy(combined+32,nonce.data(),32);combined[32]=combined[33]=combined[34]=0;
    KangarooTwelve(combined,96,hash.data(),32);uint32_t x;std::memcpy(&x,hash.data(),4);
    uint64_t first=word(x,pool);++attempts;
    if(wanted.count(editId(first,c)))screened.push_back({nonce,first});
   }
   for(unsigned k=0;k<Rep;++k){
    nonce.fill(0);nonce[0]=1;nonce[1]=0x20|L;nonce[2]=0;
    nonce[12]=static_cast<unsigned char>(root);nonce[13]=static_cast<unsigned char>(L);nonce[14]=1;
    uint64_t counter=k;std::memcpy(nonce.data()+3,&counter,8);
    std::memcpy(combined+32,nonce.data(),32);combined[32]=combined[33]=combined[34]=0;
    KangarooTwelve(combined,96,hash.data(),32);uint32_t x;std::memcpy(&x,hash.data(),4);
    uniform.push_back({nonce,word(x,pool)});
   }
   double scanSeconds=std::chrono::duration<double>(Clock::now()-scan).count();
   std::cout<<"BIAS SCAN root="<<root<<" L="<<L<<" attempts="<<attempts<<" selected="<<screened.size()<<" seconds="<<scanSeconds<<std::endl;
   // Paired interleaving reduces timing/order confound. Baseline uses independent nonce suffix.
   unsigned hits[2]{},valid[2]{};uint64_t errorSum[2]{};double seconds[2]{0,scanSeconds+prepSeconds/2};
   R best[2]{R::worst(),R::worst()};
   unsigned pairs=std::min<unsigned>(Rep,screened.size());
   for(unsigned k=0;k<pairs;++k)for(unsigned order=0;order<2;++order){
    unsigned arm=(k+order)%2;
    const auto& item=(arm==0?uniform:screened)[k];
    auto started=Clock::now();
    m->deriveMutationSeeds(pub.data(),item.nonce.data(),anchor.data());
    check(m->mutationSeed[0]==item.first,"first seed differential");
    reset(*m,c);
    auto rating=m->computeScoreFromCurrent(L,0,2);
    double s=std::chrono::duration<double>(Clock::now()-started).count();seconds[arm]+=s;
    if(rating.isValid()){++valid[arm];errorSum[arm]+=rating.error;hits[arm]+=rating.clearsFloor(4350);if(rating.isBetterThan(best[arm]))best[arm]=rating;}
    std::cout<<"BIAS WALK root="<<root<<" L="<<L<<" arm="<<arm<<" k="<<k<<" score="<<rating.error<<"/"<<rating.shift<<" seconds="<<s<<std::endl;
   }
   for(unsigned arm=0;arm<2;++arm)std::cout<<"BIAS RESULT root="<<root<<" L="<<L<<" arm="<<arm<<" tested="<<pairs<<" valid="<<valid[arm]<<" floor_hits="<<hits[arm]<<" error_sum="<<errorSum[arm]<<" best="<<best[arm].error<<"/"<<best[arm].shift<<" charged_seconds="<<seconds[arm]<<std::endl;
  }
  return 0;
 }catch(const std::exception& e){std::cerr<<e.what()<<std::endl;return 1;}
}
