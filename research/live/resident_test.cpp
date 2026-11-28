#include "score_bpp9000.h"
#include "fixed_point.h"
#include "resident_control.h"
#include <iostream>
#include <memory>
#include <chrono>
#include <cstring>

using M=score_bpp9000::Miner<18,1,8928,8760,100000,3,1024,1000,4350,168>;
int main(int argc,char** argv){
 try{
  // Exercise duplicate mutation slots, reverse rollback and acceptance
  // independently of the fixture's random seed distribution.
  auto c=std::make_unique<walk_fixture::Case>();
  auto v=std::make_unique<resident::Control>();
  c->L=2;c->K=0;c->seeds[0]=0;c->seeds[1]=0;
  resident::complete(*v,c->links,*c,{1,0});
  if(c->links[0]!=0||v->slots[0]!=0||v->slots[1]!=0||v->old[0]!=0||v->old[1]!=1)
   throw std::runtime_error("duplicate mutation test failed");
  resident::complete(*v,c->links,*c,{2,0});
  if(v->current.error!=1||v->step!=1||v->old[0]!=0)
   throw std::runtime_error("rollback test failed");
  if(argc!=2)throw std::runtime_error("fixture path required");
  auto fixtures=walk_fixture::load(argv[1]);
  for(auto& x:fixtures){
   auto m=std::make_unique<M>();auto ctl=std::make_unique<resident::Control>();
   std::memcpy(m->neighborIndices,x.links,sizeof(x.links));
   std::memcpy(m->curLut,x.lut,sizeof(x.lut));
   std::memcpy(m->curInitial,x.initial,sizeof(x.initial));
   for(unsigned i=0;i<8928;++i)m->outputs[i][0]=x.targets[i];
   m->controlIndex=x.control;m->outputIndex=x.output;m->shift=x.start;m->shiftLimit=x.limit;
   auto start=std::chrono::steady_clock::now();
   while(!ctl->finished){
    auto r=fixedPointAdvance<1024,8760,100000>(*m);
    resident::complete(*ctl,m->neighborIndices,x,{r.error,r.shift});
    m->shift=ctl->start;
   }
   resident::verify(*ctl,m->neighborIndices,x);
   std::cout<<"RESIDENT CPU MATCH rating="<<ctl->best.error<<"/"<<ctl->best.shift<<" seconds="<<std::chrono::duration<double>(std::chrono::steady_clock::now()-start).count()<<std::endl;
  }
  std::cout<<"RESIDENT CPU MATCH 3/3 (GPU NOT TESTED)"<<std::endl;return 0;
 }catch(const std::exception& e){std::cerr<<e.what()<<std::endl;return 1;}
}
