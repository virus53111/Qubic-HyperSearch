// Exact observational equivalence: reuse an accepted trajectory only if every
// changed neuron's LUT produces the same output at every recorded tick.
// If proof fails, evaluate normally. No probabilistic equality or modified scores.
#include "score_bpp9000.h"
#include "../batch/batch_fixture.h"
#include "../live/resident_control.h"
#include "../fixed_point.h"
#include <algorithm>
#include <array>
#include <chrono>
#include <iostream>
#include <memory>
#include <random>
using M=score_bpp9000::Miner<18,1,8928,8760,100000,3,1024,1000,4350,168>;
namespace w=walk_fixture;
using R=score_bpp9000::Rating;
using Clock=std::chrono::steady_clock;
constexpr unsigned N=w::N,W=w::W,T=100000;
struct Trace{
 std::vector<unsigned char> states;
 std::array<uint32_t,N*3> links{};
 R result{};
 unsigned start=0,ticks=0;
 void swap(Trace& x){states.swap(x.states);links.swap(x.links);std::swap(result,x.result);std::swap(start,x.start);std::swap(ticks,x.ticks);}
};
// Keep time-major states, initial included. Memory charged to measured run.
static R evaluate(M& m,Trace& t){
 t.states.clear();t.states.insert(t.states.end(),m.curInitial,m.curInitial+N);
 std::copy(m.neighborIndices,m.neighborIndices+N*3,t.links.begin());
 t.start=unsigned(m.shift);t.ticks=0;
 unsigned char a[N],b[N],ring[W]{};std::memcpy(a,m.curInitial,N);
 auto* prev=a;auto* next=b;unsigned emitted=0,errors=0;
 for(unsigned tick=1;tick<T;++tick){
  for(unsigned n=0;n<N;++n){const auto* l=m.neighborIndices+3*n;next[n]=m.curLut[27*n+prev[l[0]]+3u*prev[l[1]]+9u*prev[l[2]]];}
  t.states.insert(t.states.end(),next,next+N);t.ticks=tick;
  std::swap(prev,next);
  if(prev[m.controlIndex]==2)continue;
  if(emitted>=t.start){
   unsigned offset=emitted-t.start,slot=offset%W;
   unsigned char miss=prev[m.outputIndex]!=m.outputs[emitted][0];
   if(offset>=W)errors-=ring[slot];ring[slot]=miss;errors+=miss;
  }
  ++emitted;
  if(emitted==m.shift+W){
   if(errors>M::advanceThreshold||m.shift>=m.shiftLimit)return t.result={errors,static_cast<unsigned>(m.shift)};
   ++m.shift;
  }
 }
 return t.result={M::INFINITE_ERROR,static_cast<unsigned>(m.shift)};
}
static bool proof(M& m,const Trace& t,uint64_t& comparisons){
 // Valid cached final frame only. Same trajectory and same final shift imply
 // the same terminal frame error and gate, independent of earlier frames.
 if(!t.result.isValid()||m.shift!=t.result.shift||!t.ticks)return false;
 std::array<unsigned,N> changed{};unsigned count=0;
 for(unsigned n=0;n<N;++n)if(std::memcmp(t.links.data()+3*n,m.neighborIndices+3*n,3*sizeof(uint32_t)))changed[count++]=n;
 for(unsigned k=0;k<count;++k){
  unsigned n=changed[k];const auto* l=m.neighborIndices+3*n;const auto* lut=m.curLut+27*n;
  const auto* prev=t.states.data();const auto* next=prev+N;
  for(unsigned tick=0;tick<t.ticks;++tick,prev+=N,next+=N){
   ++comparisons;
   if(lut[prev[l[0]]+3u*prev[l[1]]+9u*prev[l[2]]]!=next[n])return false;
  }
 }
 return true;
}
static void reset(M& m,const w::Case& c){
 m.controlIndex=c.control;m.outputIndex=c.output;
 if(!m.loadTaskTargets(c.targets,W+c.limit))throw std::runtime_error("targets");
 std::memcpy(m.neighborIndices,c.links,sizeof(c.links));std::memcpy(m.curInitial,c.initial,sizeof(c.initial));std::memcpy(m.curLut,c.lut,sizeof(c.lut));m.shift=c.start;m.shiftLimit=c.limit;
}
struct Timing{double seconds=0;uint64_t skipped=0,checks=0,skippedTicks=0,replayedTicks=0;};
static Timing walk(M& m,const w::Case& c,bool cache){
 reset(m,c);auto ctl=std::make_unique<resident::Control>();
 Trace active,trial;Timing out;auto start=Clock::now();
 if(cache){active.states.reserve(size_t(T)*N);trial.states.reserve(size_t(T)*N);}
 while(!ctl->finished){
  R r{};
  bool same=cache&&ctl->initialized&&proof(m,active,out.checks);
  if(same){r=active.result;m.shift=r.shift;++out.skipped;out.skippedTicks+=active.ticks;}
  else if(cache){r=evaluate(m,trial);out.replayedTicks+=trial.ticks;}
  else r=fixedPointAdvance<N,W,T>(m);
  bool keep=!ctl->initialized||(r.isValid()&&(ctl->step<c.K?r.error>=ctl->current.error:!resident::wins(ctl->current,{r.error,r.shift})));
  if(cache&&keep){
   if(!same)active.swap(trial);
   else std::copy(m.neighborIndices,m.neighborIndices+N*3,active.links.begin());
  }
  resident::complete(*ctl,m.neighborIndices,c,{r.error,r.shift});m.shift=ctl->start;
 }
 resident::verify(*ctl,m.neighborIndices,c);
 out.seconds=std::chrono::duration<double>(Clock::now()-start).count();return out;
}
static void synthetic(M& m,const w::Case& c){
 auto d=c;std::fill(d.lut,d.lut+sizeof(d.lut),0);
 std::fill(d.targets,d.targets+sizeof(d.targets),1);d.limit=0;d.start=0;
 reset(m,d);Trace t;auto r=evaluate(m,t);
 if(r.error!=W||r.shift!=0)throw std::runtime_error("synthetic trace grade");
 m.neighborIndices[0]=(m.neighborIndices[0]+1)%N;uint64_t checked=0;
 if(!proof(m,t,checked)||checked==0)throw std::runtime_error("synthetic equality missed");
 // Different LUT is outside the permitted wiring-only proof contract; test
 // a genuinely changed output via a wiring change on a controlled fixture.
 reset(m,d);unsigned n=d.output,src=(n+1)%N;unsigned alt=(n+2)%N;
 m.curInitial[src]=0;m.curInitial[alt]=1;
 std::fill(m.curLut+27*alt,m.curLut+27*(alt+1),1);
 for(unsigned j=0;j<27;++j)m.curLut[27*n+j]=j%3;
 m.neighborIndices[3*n]=src;evaluate(m,t);
 m.neighborIndices[3*n]=alt;checked=0;
 if(proof(m,t,checked))throw std::runtime_error("synthetic difference not detected");
 std::cout<<"TRACE SYNTHETIC PASS"<<std::endl;
}
int main(int argc,char** argv){
 try{
  if(argc!=3)throw std::runtime_error("usage: trace-cache batch128.bin shard");
  unsigned shard=std::stoul(argv[2]);if(shard>=8)throw std::runtime_error("shard");
  auto c=batch_fixture::load(argv[1],128);auto m=std::make_unique<M>();
  synthetic(*m,c[0]);
  double base=0,fast=0;uint64_t skipped=0,checks=0,ticks=0,replay=0;
  // 16 disjoint roots x 2 paths, balanced L4/L10, K0; exact known full walks.
  for(unsigned root=2*shard;root<2*shard+2;++root)for(unsigned j=0;j<2;++j){
   unsigned index=root*8+j;Timing a,b;
   if((root+j)%2){b=walk(*m,c[index],true);a=walk(*m,c[index],false);}
   else{a=walk(*m,c[index],false);b=walk(*m,c[index],true);}
   base+=a.seconds;fast+=b.seconds;skipped+=b.skipped;checks+=b.checks;ticks+=b.skippedTicks;replay+=b.replayedTicks;
   std::cout<<"TRACE WALK id="<<index<<" L="<<c[index].L<<" exact=1 baseline_s="<<a.seconds<<" cache_s="<<b.seconds<<" reused_rollouts="<<b.skipped<<" skipped_ticks="<<b.skippedTicks<<" proof_comparisons="<<b.checks<<std::endl;
  }
  std::cout<<"TRACE EXACT 4/4 baseline_s="<<base<<" cache_s="<<fast<<" speedup="<<base/fast
   <<" reused_rollouts="<<skipped<<" proof_comparisons="<<checks<<" skipped_ticks="<<ticks<<" replayed_ticks="<<replay<<" submitted=0"<<std::endl;
  return 0;
 }catch(const std::exception& e){std::cerr<<e.what()<<std::endl;return 1;}
}
