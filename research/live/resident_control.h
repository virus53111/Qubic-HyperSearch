#pragma once
#include "walk_fixture.h"

#ifdef __CUDACC__
#define HS_HD __host__ __device__
#else
#define HS_HD
#endif

namespace resident {
using namespace walk_fixture;
// Each candidate changes at most ten wiring slots. Record the previous values
// in order; reverse rollback is necessary when a slot is mutated twice.
struct Control{
 Score current{},best{},parent{};
 std::uint32_t bestLinks[walk_fixture::N*3]{},slots[Stride]{},old[Stride]{};
 unsigned step=0,start=0,initialized=0,finished=0;
};
HS_HD inline bool wins(Score a,Score b){
 return a.shift!=b.shift?a.shift>b.shift:a.error<b.error;
}
HS_HD inline void prepare(Control& v,std::uint32_t* links,const Case& c){
 for(unsigned j=0;j<c.L;++j){
  auto seed=c.seeds[v.step*Stride+j];
  unsigned slot=seed%(3*walk_fixture::N),target=(seed/(3*walk_fixture::N))%walk_fixture::N;
  v.slots[j]=slot;v.old[j]=links[slot];
  if(target==links[slot])target=(target+1)%walk_fixture::N;
  links[slot]=target;
 }
}
HS_HD inline void snapshot(Control& v,const std::uint32_t* links){
 for(unsigned i=0;i<3*walk_fixture::N;++i)v.bestLinks[i]=links[i];
}
// One score completion, followed by preparation of the next candidate.
HS_HD inline void complete(Control& v,std::uint32_t* links,const Case& c,Score trial){
 if(!v.initialized){
  v.current=v.best=v.parent=trial;v.initialized=1;snapshot(v,links);
 }else{
  bool keep=trial.error!=Invalid&&(v.step<c.K?trial.error>=v.current.error:!wins(v.current,trial));
  if(keep)v.current=trial;
  else for(unsigned j=c.L;j>0;--j)links[v.slots[j-1]]=v.old[j-1];
  if(v.step>=c.K&&v.current.error!=Invalid&&!wins(v.best,v.current)){
   v.best=v.current;snapshot(v,links);
  }
  ++v.step;
 }
 v.start=v.current.shift;
 if(v.step==Steps){v.finished=1;return;}
 prepare(v,links,c);
}
inline void verify(const Control& v,const std::uint32_t* links,const Case& c){
 if(!v.finished||v.step!=Steps||!equal(v.best,c.expected)||!equal(v.parent,c.parent)||
    std::memcmp(v.bestLinks,c.bestLinks,sizeof(v.bestLinks))||
    std::memcmp(links,c.finalLinks,sizeof(c.finalLinks)))
   throw std::runtime_error("resident full walk differential mismatch");
}
}
#undef HS_HD
