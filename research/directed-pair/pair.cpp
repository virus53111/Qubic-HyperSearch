// Two-edge canonical first-step screening, no modified scoring or submission.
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

struct Edit{unsigned slot,target;};
struct Ranked{Edit e;R rating;};
static uint64_t id(Edit a){return uint64_t(a.slot)*N+a.target;}
static uint64_t pairId(Edit a,Edit b){return id(a)*uint64_t(Links*N)+id(b);}
static R pairScore(M& m,const w::Case& c,Edit a,Edit b,unsigned shift){
 reset(m,c);m.shift=shift;m.neighborIndices[a.slot]=a.target;m.neighborIndices[b.slot]=b.target;
 return fixedPointAdvance<N,W,100000>(m);
}
static uint64_t firstWord(const unsigned char* hash,unsigned lane,const std::vector<unsigned char>& pool){
 uint32_t x;std::memcpy(&x,hash+lane*4,4);
 uint64_t a,b;std::memcpy(&a,pool.data()+8ull*(x>>6),8);std::memcpy(&b,pool.data()+8ull*(x>>6)+8,8);
 unsigned s=x&63;return s?(a>>s)|(b<<(64-s)):a;
}
static Edit decode(uint64_t seed,const w::Case& c){
 unsigned slot=seed%Links;return {slot,targetFor(slot,(seed/Links)%N,c)};
}
int main(int argc,char** argv){
 try{
  check(argc==4,"usage: pair-directed batch128.bin spectrum.bin root");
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

  constexpr unsigned Singles=384,Keep=8,Per=192;
  std::mt19937 rng(0x48535000u+root);
  std::unordered_set<uint64_t> hits,firstHits;
  for(unsigned arm=0;arm<2;++arm){
   auto start=Clock::now();
   unsigned direct[6]={c.control*3,c.control*3+1,c.control*3+2,c.output*3,c.output*3+1,c.output*3+2};
   auto slotFor=[&](){return arm==0?direct[rng()%6]:static_cast<unsigned>(rng()%Links);};
   std::vector<Ranked> ranked;std::set<uint64_t> seen;
   while(ranked.size()<Singles){
    Edit a{slotFor(),static_cast<unsigned>(rng()%N)};
    if(a.target==c.links[a.slot]||!seen.insert(id(a)).second)continue;
    reset(*m,c);m->shift=parent.shift;m->neighborIndices[a.slot]=a.target;
    auto rating=fixedPointAdvance<N,W,100000>(*m);
    ranked.push_back({a,rating});
   }
   std::sort(ranked.begin(),ranked.end(),[](auto a,auto b){
    if(a.rating.isValid()!=b.rating.isValid())return a.rating.isValid();
    if(a.rating.isBetterThan(b.rating))return true;
    if(b.rating.isBetterThan(a.rating))return false;
    return id(a.e)<id(b.e);
   });
   R best=R::worst();unsigned hit=0,invalid=0;
   std::unordered_set<uint64_t> pairs;
   for(unsigned k=0;k<Keep;++k){
    auto a=ranked[k].e;
    unsigned generated=0;
    while(generated<Per){
     Edit b{slotFor(),static_cast<unsigned>(rng()%N)};
     // Directed proposals additionally test repeated sources/self-feedback,
     // valid ordinary wiring edits, not changes to LUT or scoring rules.
     if(arm==0&&generated%4==0){
      unsigned structured[]={a.target,b.slot/3,c.links[(b.slot/3)*3],c.links[(b.slot/3)*3+1],c.links[(b.slot/3)*3+2],c.control,c.output};
      b.target=structured[rng()%7];
     }
     if(a.slot==b.slot||b.target==c.links[b.slot])continue;
     auto ab=pairId(a,b),ba=pairId(b,a);
     if(pairs.count(ab)||pairs.count(ba))continue;
     pairs.insert(ab);++generated;
     auto rating=pairScore(*m,c,a,b,parent.shift);
     if(!rating.isValid()){++invalid;continue;}
     if(rating.isBetterThan(best))best=rating;
     if(!rating.isNotWorseThan(parent)||!rating.clearsFloor(4350))continue;
     reset(*m,c);m->shift=parent.shift;m->neighborIndices[a.slot]=a.target;m->neighborIndices[b.slot]=b.target;
     auto exact=m->advanceShift();
     check(rating.error==exact.error&&rating.shift==exact.shift,"pair verification mismatch");
     ++hit;hits.insert(ab);hits.insert(ba);firstHits.insert(id(a));firstHits.insert(id(b));
    }
   }
   std::cout<<"PAIR ARM "<<arm<<" root="<<root<<" singles="<<Singles<<" pairs="<<Keep*Per
    <<" first_step_hits="<<hit<<" invalid="<<invalid<<" best="<<best.error<<"/"<<best.shift
    <<" seconds="<<std::chrono::duration<double>(Clock::now()-start).count()<<std::endl;
  }
  if(hits.empty()){std::cout<<"NO QUALIFYING PAIR; no canonical solution"<<std::endl;return 0;}
  // Exact ordered pair matching in the true K12/random2 stream. Selection cost is charged.
  // Pairs are VERY sparse; no promise of finding a matching nonce.
  nonce[0]=1;nonce[1]=0x22;nonce[2]=0;nonce[12]=static_cast<unsigned char>(root);
  unsigned char combined[96]{};std::memcpy(combined,pub.data(),32);std::memcpy(combined+64,anchor.data(),32);
  constexpr uint64_t Max=8000000;uint64_t attempts=0;bool found=false;auto start=Clock::now();
  for(uint64_t counter=0;counter<Max;++counter){
   std::memcpy(nonce.data()+3,&counter,8);std::memcpy(combined+32,nonce.data(),32);
   combined[32]=combined[33]=combined[34]=0;
   KangarooTwelve(combined,96,hash.data(),32);
   uint64_t one=firstWord(hash.data(),0,pool);auto a=decode(one,c);++attempts;
   if(!firstHits.count(id(a)))continue;
   uint64_t two=firstWord(hash.data(),1,pool);auto b=decode(two,c);
   if(!hits.count(pairId(a,b)))continue;
   m->deriveMutationSeeds(pub.data(),nonce.data(),anchor.data());
   check(m->mutationSeed[0]==one&&m->mutationSeed[1]==two,"random2 prefix mismatch");
   reset(*m,c);auto full=m->computeScoreFromCurrent(2,0,2);
   check(full.isValid()&&full.clearsFloor(4350),"canonical pair full walk mismatch");
   std::cout<<"CANONICAL PAIR QUALIFICATION root="<<root<<" attempts="<<attempts<<" score="<<full.error<<"/"<<full.shift<<" submitted=0"<<std::endl;
   found=true;break;
  }
  std::cout<<"PAIR SEED SEARCH ordered_hits="<<hits.size()<<" attempts="<<attempts<<" verified_hits="<<found
    <<" seconds="<<std::chrono::duration<double>(Clock::now()-start).count()<<" paid=0"<<std::endl;
  return 0;
 }catch(const std::exception& e){std::cerr<<e.what()<<std::endl;return 1;}
}
