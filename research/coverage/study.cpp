// Analyze coverage rather than merely reducing aggregate training error.
// Predeclared offline comparison; no candidate discards or network submissions.
#include "score_bpp9000.h"
#include "../batch/batch_fixture.h"
#include "../live/resident_control.h"
#include "../fixed_point.h"
#include <algorithm>
#include <chrono>
#include <iostream>
#include <memory>
#include <numeric>
using M=score_bpp9000::Miner<18,1,8928,8760,100000,3,1024,1000,4350,168>;
namespace w=walk_fixture;
struct Profile{unsigned unknown=0,wrong=0,correct=0;};
static Profile profile(M& m,const w::Case& c,const uint32_t* links,w::Score s){
 if(s.error==w::Invalid)throw std::runtime_error("invalid reference profile");
 M::ANN a{};
 for(unsigned i=0;i<3*w::N;++i)a.neighbor[i]=static_cast<unsigned short>(links[i]);
 std::memcpy(a.initialNeuronValues,c.initial,sizeof(a.initialNeuronValues));
 std::memcpy(a.lut,c.lut,sizeof(a.lut));
 std::vector<unsigned char> outputs(w::W);
 m.collectOutputs(a,s.shift,w::W,outputs.data());
 Profile p;
 for(unsigned i=0;i<w::W;++i){
  if(outputs[i]==2)++p.unknown;
  else if(outputs[i]>2)throw std::runtime_error("invalid output trit");
  else if(outputs[i]!=c.targets[s.shift+i])++p.wrong;
  else ++p.correct;
 }
 if(p.unknown+p.wrong!=s.error)throw std::runtime_error("output/error mismatch");
 return p;
}
struct Record{unsigned id;w::Score prefix,final;Profile p,f;double seconds;};
static Record evaluate(M& m,const w::Case& c,unsigned id){
 m.controlIndex=c.control;m.outputIndex=c.output;
 if(!m.loadTaskTargets(c.targets,w::W+c.limit))throw std::runtime_error("targets");
 std::memcpy(m.neighborIndices,c.links,sizeof(c.links));
 std::memcpy(m.curInitial,c.initial,sizeof(c.initial));
 std::memcpy(m.curLut,c.lut,sizeof(c.lut));
 m.shift=c.start;m.shiftLimit=c.limit;
 auto ctl=std::make_unique<resident::Control>();
 auto start=std::chrono::steady_clock::now();
 while(ctl->step<128){
  auto score=fixedPointAdvance<w::N,w::W,100000>(m);
  resident::complete(*ctl,m.neighborIndices,c,{score.error,score.shift});
  m.shift=ctl->start;
 }
 auto p=profile(m,c,ctl->bestLinks,ctl->best);
 double seconds=std::chrono::duration<double>(std::chrono::steady_clock::now()-start).count();
 auto f=profile(m,c,c.bestLinks,c.expected);
 return {id,ctl->best,c.expected,p,f,seconds};
}
static bool rankBetter(w::Score a,w::Score b){
 if((a.error==w::Invalid)!=(b.error==w::Invalid))return a.error!=w::Invalid;
 return w::better(a,b);
}
int main(int argc,char** argv){
 try{
  if(argc!=3)throw std::runtime_error("usage: coverage batch128.bin shard");
  unsigned shard=std::stoul(argv[2]);if(shard>=4)throw std::runtime_error("shard");
  auto c=batch_fixture::load(argv[1],128);
  auto m=std::make_unique<M>();
  unsigned bestRetained[3]{},retainedFloor[3]{},allFloor=0;
  unsigned long long unknownSum=0,wrongSum=0,correctSum=0,regret[3]{};
  double prefixSeconds=0;
  for(unsigned root=shard*4;root<shard*4+4;++root){
   std::vector<Record> rows;
   for(unsigned id=root*8;id<root*8+8;++id){
    auto r=evaluate(*m,c[id],id);rows.push_back(r);prefixSeconds+=r.seconds;
    unknownSum+=r.f.unknown;wrongSum+=r.f.wrong;correctSum+=r.f.correct;
    allFloor+=r.final.shift>0||r.final.error<=4350;
    std::cout<<"COVERAGE PATH id="<<id<<" prefix="<<r.prefix.error<<"/"<<r.prefix.shift
      <<" prefix_unknown="<<r.p.unknown<<" prefix_wrong="<<r.p.wrong<<" prefix_correct="<<r.p.correct
      <<" final="<<r.final.error<<"/"<<r.final.shift<<" final_unknown="<<r.f.unknown
      <<" final_wrong="<<r.f.wrong<<" final_correct="<<r.f.correct<<" prefix_s="<<r.seconds<<std::endl;
   }
   auto best=std::min_element(rows.begin(),rows.end(),[](auto a,auto b){return rankBetter(a.final,b.final);})->final;
   for(unsigned mode=0;mode<3;++mode){
    auto ordered=rows;
    std::sort(ordered.begin(),ordered.end(),[&](const Record& a,const Record& b){
     // Shift first. Three independent predeclared rankings: total error,
     // unknown count, and accuracy conditional on binary output.
     if(a.prefix.shift!=b.prefix.shift)return a.prefix.shift>b.prefix.shift;
     if(mode==1&&a.p.unknown!=b.p.unknown)return a.p.unknown<b.p.unknown;
     if(mode==2){
      auto ac=a.p.correct+a.p.wrong,bc=b.p.correct+b.p.wrong;
      if((ac==0)!=(bc==0))return ac!=0;
      auto x=uint64_t(a.p.wrong)*bc,y=uint64_t(b.p.wrong)*ac;
      if(x!=y)return x<y;
     }
     if(a.prefix.error!=b.prefix.error)return a.prefix.error<b.prefix.error;
     return a.id<b.id;
    });
    auto chosen=rankBetter(ordered[0].final,ordered[1].final)?ordered[0].final:ordered[1].final;
    bool retains=w::equal(chosen,best);bestRetained[mode]+=retains;
    for(unsigned i=0;i<2;++i)retainedFloor[mode]+=ordered[i].final.shift>0||ordered[i].final.error<=4350;
    if(chosen.shift==best.shift)regret[mode]+=chosen.error-best.error;
    std::cout<<"COVERAGE GROUP root="<<root<<" mode="<<mode<<" best="<<best.error<<"/"<<best.shift
      <<" retained="<<chosen.error<<"/"<<chosen.shift<<" retained_best="<<retains<<std::endl;
   }
  }
  std::cout<<"COVERAGE EXACT 32/32 shard="<<shard<<" final_unknown_sum="<<unknownSum
   <<" final_wrong_sum="<<wrongSum<<" final_correct_sum="<<correctSum<<" offline_floor_hits="<<allFloor
   <<" prefix_seconds="<<prefixSeconds<<std::endl;
  for(unsigned mode=0;mode<3;++mode)std::cout<<"COVERAGE SELECTOR mode="<<mode<<" retained_best="<<bestRetained[mode]
   <<"/4 retained_floor="<<retainedFloor[mode]<<" same_shift_regret="<<regret[mode]<<std::endl;
  return 0;
 }catch(const std::exception& e){std::cerr<<e.what()<<std::endl;return 1;}
}
