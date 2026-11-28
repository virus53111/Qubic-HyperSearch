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
 unsigned long long packedLut[N]{};
};

// At most MAX_SLICE ticks per launch; transition to the next mutation only
// after a finished score. All recurrence state stays on the GPU between launches.
template<bool Packed,unsigned Block,unsigned SliceTicks=MAX_SLICE,bool Bounded=false>
__global__ void residentSlice(ResidentWalk* all,const walk_fixture::Case* cases,unsigned* done){
 auto& v=all[blockIdx.x];const auto& c=cases[blockIdx.x];
 if(v.control.finished)return;
 __shared__ unsigned char state[2][N];
 const unsigned lane=threadIdx.x;
 auto& p=v.p;auto& f=v.f;
 // Wiring changes only between completed rollouts. Cache each lane's
 // links and 54-bit LUT in registers across the bounded slice.
 unsigned a[N/Block],b[N/Block],cLink[N/Block];
 unsigned long long lut[N/Block];
 #pragma unroll
 for(unsigned j=0;j<N/Block;++j){
  unsigned n=lane+j*Block;state[0][n]=p.state[n];
  if constexpr(Packed){a[j]=f.links[3*n];b[j]=f.links[3*n+1];cLink[j]=f.links[3*n+2];lut[j]=v.packedLut[n];}
 }
 __syncthreads();
 unsigned parity=0;
 for(unsigned step=0;step<SliceTicks;++step){
  auto* prev=state[parity];auto* next=state[parity^1];
  #pragma unroll
  for(unsigned j=0;j<N/Block;++j){
   unsigned n=lane+j*Block;
   if constexpr(Packed){
    unsigned idx=prev[a[j]]+3u*prev[b[j]]+9u*prev[cLink[j]];
    next[n]=static_cast<unsigned char>((lut[j]>>(2*idx))&3u);
   }else{
    const auto* l=f.links+3*n;
    next[n]=f.lut[27*n+prev[l[0]]+3u*prev[l[1]]+9u*prev[l[2]]];
   }
  }
  __syncthreads();
  if(lane==0){
   ++p.tick;grade(p,f,next);
   if constexpr(Bounded){
    // During exploit only, partial first-window error is monotone. If
    // it exceeds the current rating AND the advance gate, the trial
    // can neither match current nor move to a later shift. At the final
    // allowed shift only the current rating is relevant. This sentinel
    // is internal to rollback, never exported as a consensus score.
    if(!p.done&&v.control.initialized&&v.control.step>=c.K&&
       v.control.current.error!=INVALID&&f.start==v.control.current.shift&&p.shift==f.start){
     unsigned bound=f.start==f.limit?v.control.current.error:
        (v.control.current.error>GATE?v.control.current.error:GATE);
     if(p.errors>bound){p.result={INVALID,p.shift};p.done=1;}
    }
   }
  }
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
 f.control=c.control;f.output=c.output;f.start=c.start;f.limit=c.limit;v.p=initialProgress(f);
 for(unsigned n=0;n<N;++n)for(unsigned j=0;j<27;++j)v.packedLut[n]|=static_cast<unsigned long long>(f.lut[27*n+j])<<(2*j);
 return v;
}
template<class X> class DeviceBuffer{
 X* ptr=nullptr;
public:
 explicit DeviceBuffer(size_t n){check(cudaMalloc(reinterpret_cast<void**>(&ptr),n*sizeof(X)));}
 ~DeviceBuffer(){if(ptr)cudaFree(ptr);}
 DeviceBuffer(const DeviceBuffer&)=delete;DeviceBuffer& operator=(const DeviceBuffer&)=delete;
 X* get()const{return ptr;}
};

static double cpuReplay(const std::vector<walk_fixture::Case>& c){
 auto start=std::chrono::steady_clock::now();
 for(const auto& item:c){
  auto v=init(item);
  while(!v.control.finished){
   auto r=reference(v.f);
   resident::complete(v.control,v.f.links,item,{r.error,r.shift});
   v.f.start=v.control.start;
   if(std::chrono::steady_clock::now()-start>std::chrono::seconds(100))throw std::runtime_error("CPU replay deadline");
  }
  resident::verify(v.control,v.f.links,item);
 }
 double seconds=std::chrono::duration<double>(std::chrono::steady_clock::now()-start).count();
 std::cout<<"FULL CPU MATCH 3/3 seconds="<<seconds<<std::endl;return seconds;
}
static double gpuReplay(const std::vector<walk_fixture::Case>& c,const std::string& mode){
  constexpr unsigned count=walk_fixture::Count;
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
   if(mode=="--packed128")residentSlice<true,128><<<count,128>>>(d.get(),cases.get(),flags.get());
   else if(mode=="--packed256")residentSlice<true,256><<<count,256>>>(d.get(),cases.get(),flags.get());
   else residentSlice<false,256><<<count,256>>>(d.get(),cases.get(),flags.get());
   check(cudaGetLastError());++launches;
   if(launches%16==0||launches==maxLaunches){
    check(cudaMemcpy(finished,flags.get(),sizeof(finished),cudaMemcpyDeviceToHost));
    all=std::all_of(finished,finished+count,[](unsigned x){return x!=0;});if(all)break;
    if(std::chrono::steady_clock::now()-start>std::chrono::seconds(100))throw std::runtime_error("resident walk host deadline");
   }
  }
  if(!all)throw std::runtime_error("resident walk launch bound exceeded");
  check(cudaMemcpy(v.data(),d.get(),count*sizeof(ResidentWalk),cudaMemcpyDeviceToHost));
  for(unsigned i=0;i<count;++i)resident::verify(v[i].control,v[i].f.links,c[i]);
  double seconds=std::chrono::duration<double>(std::chrono::steady_clock::now()-start).count();
  std::cout<<"RESIDENT GPU MATCH 3/3 mode="<<mode<<" seconds="<<seconds<<" launches="<<launches<<std::endl;return seconds;

}
#ifndef HS_RESIDENT_LIBRARY
int main(int argc,char** argv){
 try{
  if(argc!=3)throw std::runtime_error("Usage: resident-walk --cpu-replay|--gpu-suite|--gpu-replay|--packed128|--packed256 fixture.bin");
  std::string mode=argv[1];auto c=walk_fixture::load(argv[2]);
  if(mode=="--cpu-replay"){cpuReplay(c);return 0;}
  if(mode=="--gpu-suite"){
   auto cpu=cpuReplay(c);
   auto base=gpuReplay(c,"--gpu-replay");
   auto p=gpuReplay(c,"--packed256");
   std::cout<<"FULL SUITE MATCH 9/9 CPU_s="<<cpu<<" GPU_baseline_s="<<base<<" GPU_packed_s="<<p<<" GPU_over_CPU="<<cpu/std::min(base,p)<<" packed_over_baseline="<<base/p<<std::endl;
  }else if(mode=="--gpu-replay"||mode=="--packed128"||mode=="--packed256"){gpuReplay(c,mode);}
  else throw std::runtime_error("unknown mode");
  return 0;
 }catch(const std::exception& e){std::cerr<<e.what()<<std::endl;return 1;}
}

#endif // HS_RESIDENT_LIBRARY
