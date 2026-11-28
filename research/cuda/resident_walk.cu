// Device-resident canonical wiring walk; developer-only, no network or mining.
#define main score_diagnostic_main
#include "offline_score.cu"
#undef main
#include "../live/resident_control.h"
#include <iostream>

struct ResidentWalk{
 Fixture f{};
 Progress p{};
 resident::Control control{};
};

// At most MAX_SLICE ticks per launch; transition to the next mutation only
// after a finished score. All recurrence state stays on the GPU between launches.
__global__ void residentSlice(ResidentWalk* all,const walk_fixture::Case* cases,unsigned* done){
 auto& v=all[blockIdx.x];const auto& c=cases[blockIdx.x];
 if(v.control.finished)return;
 __shared__ unsigned char state[2][N];
 const unsigned lane=threadIdx.x;
 auto& p=v.p;auto& f=v.f;
 for(unsigned i=lane;i<N;i+=blockDim.x)state[0][i]=p.state[i];
 __syncthreads();
 unsigned parity=0;
 for(unsigned step=0;step<MAX_SLICE;++step){
  auto* prev=state[parity];auto* next=state[parity^1];
  for(unsigned n=lane;n<N;n+=blockDim.x){
   const auto* l=f.links+3*n;
   next[n]=f.lut[27*n+prev[l[0]]+3u*prev[l[1]]+9u*prev[l[2]]];
  }
  __syncthreads();
  if(lane==0){++p.tick;grade(p,f,next);}
  __syncthreads();
  parity^=1;
  if(p.done)break;
 }
 // Uniform branch. No thread may access old links after mutation starts.
 if(p.done){
  if(lane==0){
   resident::complete(v.control,f.links,c,{p.result.error,p.result.shift});
   if(v.control.finished)done[blockIdx.x]=1;
   else{
    f.start=v.control.start;p.tick=0;p.shift=f.start;p.emitted=0;p.errors=0;p.done=0;
   }
  }
  __syncthreads();
  if(!v.control.finished){
   for(unsigned i=lane;i<N;i+=blockDim.x)p.state[i]=f.initial[i];
   // Ring slots need no reset: each is written before it can be read.
  }
 }else{
  for(unsigned i=lane;i<N;i+=blockDim.x)p.state[i]=state[parity][i];
 }
}
static ResidentWalk init(const walk_fixture::Case& c){
 ResidentWalk v{};auto& f=v.f;
 std::memcpy(f.links,c.links,sizeof(f.links));std::memcpy(f.lut,c.lut,sizeof(f.lut));std::memcpy(f.initial,c.initial,sizeof(f.initial));std::memcpy(f.targets,c.targets,sizeof(f.targets));
 f.control=c.control;f.output=c.output;f.start=c.start;f.limit=c.limit;v.p=initialProgress(f);return v;
}
template<class X> class DeviceBuffer{
 X* ptr=nullptr;
public:
 explicit DeviceBuffer(size_t n){check(cudaMalloc(reinterpret_cast<void**>(&ptr),n*sizeof(X)));}
 ~DeviceBuffer(){if(ptr)cudaFree(ptr);}
 DeviceBuffer(const DeviceBuffer&)=delete;DeviceBuffer& operator=(const DeviceBuffer&)=delete;
 X* get()const{return ptr;}
};
int main(int argc,char** argv){
 try{
  if(argc!=3||std::string(argv[1])!="--gpu-replay")throw std::runtime_error("Usage: resident-walk --gpu-replay fixture.bin");
  auto c=walk_fixture::load(argv[2]);constexpr unsigned count=walk_fixture::Count;
  int devices=0;check(cudaGetDeviceCount(&devices));if(devices!=1)throw std::runtime_error("exactly one GPU required");
  std::vector<ResidentWalk> v;for(auto& x:c)v.push_back(init(x));
  DeviceBuffer<ResidentWalk> d(count);DeviceBuffer<walk_fixture::Case> cases(count);DeviceBuffer<unsigned> flags(count);
  check(cudaMemcpy(d.get(),v.data(),count*sizeof(ResidentWalk),cudaMemcpyHostToDevice));
  check(cudaMemcpy(cases.get(),c.data(),count*sizeof(walk_fixture::Case),cudaMemcpyHostToDevice));
  check(cudaMemset(flags.get(),0,count*sizeof(unsigned)));
  unsigned finished[count]{};auto start=std::chrono::steady_clock::now();unsigned launches=0;bool all=false;
  constexpr unsigned maxLaunches=(walk_fixture::Steps+1)*((T-1+MAX_SLICE-1)/MAX_SLICE);
  // Only compact completion flags cross PCIe after each bounded group.
  for(unsigned i=0;i<maxLaunches;++i){
   residentSlice<<<count,256>>>(d.get(),cases.get(),flags.get());check(cudaGetLastError());++launches;
   if(launches%16==0||launches==maxLaunches){
    check(cudaMemcpy(finished,flags.get(),sizeof(finished),cudaMemcpyDeviceToHost));
    all=std::all_of(finished,finished+count,[](unsigned x){return x!=0;});if(all)break;
    if(std::chrono::steady_clock::now()-start>std::chrono::seconds(240))throw std::runtime_error("resident walk host deadline");
   }
  }
  if(!all)throw std::runtime_error("resident walk launch bound exceeded");
  check(cudaMemcpy(v.data(),d.get(),count*sizeof(ResidentWalk),cudaMemcpyDeviceToHost));
  for(unsigned i=0;i<count;++i)resident::verify(v[i].control,v[i].f.links,c[i]);
  std::cout<<"RESIDENT GPU MATCH 3/3 seconds="<<std::chrono::duration<double>(std::chrono::steady_clock::now()-start).count()<<" launches="<<launches<<std::endl;
  return 0;
 }catch(const std::exception& e){std::cerr<<e.what()<<std::endl;return 1;}
}
