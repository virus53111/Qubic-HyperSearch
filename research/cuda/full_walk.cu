// Separate developer-only tool, not in the Windows installer.
#define main score_diagnostic_main
#include "offline_score.cu"
#undef main
#include "../live/walk_fixture.h"
#include <iostream>
using namespace walk_fixture;
struct WalkState{
 Fixture f{};
 std::uint32_t bestLinks[walk_fixture::N*3]{},oldLinks[walk_fixture::N*3]{};
 Score current{},best{},parent{};
};
static Fixture fixture(const Case& c){
 Fixture f{};std::memcpy(f.links,c.links,sizeof(f.links));std::memcpy(f.lut,c.lut,sizeof(f.lut));std::memcpy(f.initial,c.initial,sizeof(f.initial));std::memcpy(f.targets,c.targets,sizeof(f.targets));
 f.control=c.control;f.output=c.output;f.start=c.start;f.limit=c.limit;return f;
}
class BatchGpu{
 Fixture* d=nullptr;Progress* r=nullptr;
public:
 BatchGpu(){try{check(cudaMalloc(reinterpret_cast<void**>(&d),Count*sizeof(Fixture)));check(cudaMalloc(reinterpret_cast<void**>(&r),Count*sizeof(Progress)));}catch(...){if(d)cudaFree(d);throw;}}
 ~BatchGpu(){if(r)cudaFree(r);if(d)cudaFree(d);}
 std::vector<Score> operator()(const std::vector<Fixture>& f){
  std::vector<Progress> p;for(auto& x:f)p.push_back(initialProgress(x));
  check(cudaMemcpy(d,f.data(),f.size()*sizeof(Fixture),cudaMemcpyHostToDevice));check(cudaMemcpy(r,p.data(),p.size()*sizeof(Progress),cudaMemcpyHostToDevice));
  bool done=false;auto start=std::chrono::steady_clock::now();
  for(unsigned i=0;i<(T-1+MAX_SLICE-1)/MAX_SLICE;++i){
   scoreSlice<<<Count,256>>>(d,r,MAX_SLICE);check(cudaGetLastError());check(cudaDeviceSynchronize());
   check(cudaMemcpy(p.data(),r,p.size()*sizeof(Progress),cudaMemcpyDeviceToHost));
   done=std::all_of(p.begin(),p.end(),[](auto& x){return x.done!=0;});if(done)break;
   if(std::chrono::steady_clock::now()-start>std::chrono::seconds(10))throw std::runtime_error("rollout host deadline");
  }
  if(!done)throw std::runtime_error("rollout incomplete");
  std::vector<Score> out;for(auto& x:p)out.push_back({x.result.error,x.result.shift});return out;
 }
};
template<class Batch> static void replay(const std::vector<Case>& c,Batch& batch){
 std::vector<WalkState> s(Count);std::vector<Fixture> f;
 for(unsigned i=0;i<Count;++i){s[i].f=fixture(c[i]);f.push_back(s[i].f);}
 auto begin=std::chrono::steady_clock::now();
 auto scores=batch(f);
 for(unsigned i=0;i<Count;++i){
  auto& v=s[i];v.current=v.best=v.parent=scores[i];v.f.start=scores[i].shift;std::memcpy(v.bestLinks,v.f.links,sizeof(v.bestLinks));
 }
 for(unsigned step=0;step<Steps;++step){
  for(unsigned i=0;i<Count;++i){
   auto& v=s[i];std::memcpy(v.oldLinks,v.f.links,sizeof(v.oldLinks));
   for(unsigned j=0;j<c[i].L;++j)mutate(v.f.links,c[i].seeds[step*Stride+j]);f[i]=v.f;
  }
  scores=batch(f);
  for(unsigned i=0;i<Count;++i){
   auto& v=s[i];auto q=scores[i];bool keep=q.error!=Invalid&&(step<c[i].K?q.error>=v.current.error:!better(v.current,q));
   if(keep){v.current=q;v.f.start=q.shift;}else std::memcpy(v.f.links,v.oldLinks,sizeof(v.oldLinks));
   if(step>=c[i].K&&v.current.error!=Invalid&&!better(v.best,v.current)){v.best=v.current;std::memcpy(v.bestLinks,v.f.links,sizeof(v.bestLinks));}
  }
  if((step+1)%100==0){std::cout<<"WALK PROGRESS "<<step+1<<"/"<<Steps<<std::endl;}
  if(std::chrono::steady_clock::now()-begin>std::chrono::seconds(240))throw std::runtime_error("full walk host deadline");
 }
 for(unsigned i=0;i<Count;++i){
  auto& v=s[i];auto& x=c[i];
  if(!equal(v.best,x.expected)||!equal(v.parent,x.parent)||std::memcmp(v.bestLinks,x.bestLinks,sizeof(v.bestLinks))||std::memcmp(v.f.links,x.finalLinks,sizeof(v.f.links)))throw std::runtime_error("full walk differential mismatch");
  std::cout<<"MATCH "<<i+1<<" rating="<<v.best.error<<"/"<<v.best.shift<<std::endl;
 }
 std::cout<<"FULL WALK MATCH 3/3 seconds="<<std::chrono::duration<double>(std::chrono::steady_clock::now()-begin).count()<<std::endl;
}
int main(int argc,char** argv){
 try{
  if(argc!=3)throw std::runtime_error("Usage: full-walk --cpu-replay|--gpu-replay fixture.bin");
  auto c=load(argv[2]);std::string mode=argv[1];
  if(mode=="--cpu-replay"){
   auto batch=[](const std::vector<Fixture>& f){std::vector<Score> out;for(auto& x:f){auto a=reference(x);out.push_back({a.error,a.shift});}return out;};replay(c,batch);
  }else if(mode=="--gpu-replay"){
   int count=0;check(cudaGetDeviceCount(&count));if(count!=1)throw std::runtime_error("exactly one GPU required");BatchGpu batch;replay(c,batch);
  }else throw std::runtime_error("unknown mode");
  return 0;
 }catch(const std::exception& e){std::cerr<<e.what()<<std::endl;return 1;}
}
