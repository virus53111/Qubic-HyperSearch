// Standalone offline differential CUDA prototype. No network, wallet or pool.
#include <cuda_runtime.h>
#include <algorithm>
#include <chrono>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <random>
#include <stdexcept>
#include <string>
#include <vector>

constexpr unsigned N=1024,W=8760,S=168,T=100000,GATE=3504,INVALID=0xffffffffu;
struct Fixture {
 unsigned links[N*3];
 unsigned char lut[N*27],initial[N],targets[W+S];
 unsigned control,output,start,limit;
};
struct Rating {unsigned error,shift;};
static void check(cudaError_t e){if(e!=cudaSuccess)throw std::runtime_error(cudaGetErrorString(e));}
static bool same(Rating a,Rating b){return a.error==b.error&&a.shift==b.shift;}

// Independent, deliberately simple replay evaluator. Each window starts at tick zero.
static Rating reference(const Fixture& f){
 for(unsigned shift=f.start;;++shift){
  unsigned char a[N],b[N];std::memcpy(a,f.initial,N);auto* p=a;auto* q=b;
  unsigned emitted=0,ticks=0,errors=0;
  while(emitted<shift+W){
   if(++ticks>=T)return {INVALID,shift};
   for(unsigned n=0;n<N;++n){const auto* l=f.links+3*n;q[n]=f.lut[27*n+p[l[0]]+3u*p[l[1]]+9u*p[l[2]]];}
   std::swap(p,q);
   if(p[f.control]!=2){if(emitted>=shift&&p[f.output]!=f.targets[emitted])++errors;++emitted;}
  }
  if(errors>GATE||shift==f.limit)return {errors,shift};
 }
}

// Persist exact trajectory and rolling score between short GPU launches.
// Host and device share the grade/timeout transitions, not the recurrence.
struct Progress {
 unsigned char state[N],ring[W];
 unsigned tick,shift,emitted,errors,done;
 Rating result;
};
static Progress initialProgress(const Fixture& f){
 Progress p{};std::memcpy(p.state,f.initial,N);p.shift=f.start;return p;
}
__host__ __device__ static void grade(Progress& p,const Fixture& f,const unsigned char* state){
 if(state[f.control]!=2){
  if(p.emitted>=f.start){
   unsigned offset=p.emitted-f.start,slot=offset%W;
   unsigned char miss=state[f.output]!=f.targets[p.emitted];
   if(offset>=W)p.errors-=p.ring[slot];
   p.ring[slot]=miss;p.errors+=miss;
  }
  ++p.emitted;
  if(p.emitted==p.shift+W){
   if(p.errors>GATE||p.shift>=f.limit){p.result={p.errors,p.shift};p.done=1;}
   else ++p.shift;
  }
 }
 if(!p.done&&p.tick==T-1){p.result={INVALID,p.shift};p.done=1;}
}
constexpr unsigned MAX_SLICE=128;
__global__ void scoreSlice(const Fixture* fixtures,Progress* progress,unsigned ticks){
 const auto& f=fixtures[blockIdx.x];auto& p=progress[blockIdx.x];
 if(p.done)return; // uniform before any synchronization
 __shared__ unsigned char state[2][N];
 const unsigned lane=threadIdx.x;
 for(unsigned i=lane;i<N;i+=blockDim.x)state[0][i]=p.state[i];
 __syncthreads();
 unsigned parity=0;
 for(unsigned step=0;step<ticks&&step<MAX_SLICE;++step){
  auto* prev=state[parity];auto* next=state[parity^1];
  for(unsigned n=lane;n<N;n+=blockDim.x){const auto* l=f.links+3*n;next[n]=f.lut[27*n+prev[l[0]]+3u*prev[l[1]]+9u*prev[l[2]]];}
  __syncthreads();
  if(lane==0){++p.tick;grade(p,f,next);}
  __syncthreads();
  parity^=1;
  if(p.done)break;
 }
 for(unsigned i=lane;i<N;i+=blockDim.x)p.state[i]=state[parity][i];
}

// A 27-entry ternary LUT occupies 54 bits. Load per-neuron wiring and packed
// LUT once per slice, then extract the next trit with a shift and mask.
struct PackedNeuron {unsigned a,b,c;unsigned long long lut;};
static std::vector<PackedNeuron> pack(const std::vector<Fixture>& f){
 std::vector<PackedNeuron> p(f.size()*N);
 for(unsigned i=0;i<f.size();++i)for(unsigned n=0;n<N;++n){
  auto& v=p[i*N+n];const auto* l=f[i].links+3*n;v.a=l[0];v.b=l[1];v.c=l[2];v.lut=0;
  for(unsigned j=0;j<27;++j)v.lut|=static_cast<unsigned long long>(f[i].lut[27*n+j])<<(2*j);
  for(unsigned j=0;j<27;++j)if(((v.lut>>(2*j))&3u)!=f[i].lut[27*n+j])throw std::runtime_error("LUT packing mismatch");
 }
 return p;
}
template<unsigned Block>
__global__ void packedSlice(const Fixture* fixtures,const PackedNeuron* packed,Progress* progress,unsigned ticks){
 const auto& f=fixtures[blockIdx.x];auto& p=progress[blockIdx.x];
 if(p.done)return;
 __shared__ unsigned char state[2][N];
 const unsigned lane=threadIdx.x;
 PackedNeuron v[N/Block];
 #pragma unroll
 for(unsigned j=0;j<N/Block;++j){unsigned n=lane+j*Block;v[j]=packed[blockIdx.x*N+n];state[0][n]=p.state[n];}
 __syncthreads();
 unsigned parity=0;
 for(unsigned step=0;step<ticks&&step<MAX_SLICE;++step){
  auto* prev=state[parity];auto* next=state[parity^1];
  #pragma unroll
  for(unsigned j=0;j<N/Block;++j){auto a=v[j];unsigned idx=prev[a.a]+3u*prev[a.b]+9u*prev[a.c];next[lane+j*Block]=static_cast<unsigned char>((a.lut>>(2*idx))&3u);}
  __syncthreads();
  if(lane==0){++p.tick;grade(p,f,next);}
  __syncthreads();
  parity^=1;
  if(p.done)break;
 }
 for(unsigned i=lane;i<N;i+=Block)p.state[i]=state[parity][i];
}

// CPU emulation of launch/resume, with the same persisted fields and transitions.
// This verifies the slice boundary logic without claiming to execute CUDA.
static Rating slicedCpu(const Fixture& f,unsigned slice){
 auto p=initialProgress(f);unsigned char next[N];
 while(!p.done){
  // Copy across the artificial launch boundary, as a persistence check.
  Progress resumed=p;
  for(unsigned step=0;step<slice&&!resumed.done;++step){
   for(unsigned n=0;n<N;++n){const auto* l=f.links+3*n;next[n]=f.lut[27*n+resumed.state[l[0]]+3u*resumed.state[l[1]]+9u*resumed.state[l[2]]];}
   ++resumed.tick;grade(resumed,f,next);std::memcpy(resumed.state,next,N);
  }
  p=resumed;
 }
 return p.result;
}

static std::vector<Fixture> makeFixtures(){
 std::mt19937 rng(704191);std::vector<Fixture> v(12);
 for(unsigned i=0;i<v.size();++i){
  auto& f=v[i];for(auto& x:f.links)x=rng()%N;for(auto& x:f.lut)x=rng()%3;for(auto& x:f.initial)x=rng()%3;for(auto& x:f.targets)x=rng()%2;
  f.control=rng()%N;f.output=(f.control+1+rng()%(N-1))%N;
  f.start=i%3==0?0:unsigned(rng()%(S+1));f.limit=std::min(S,f.start+3);
  if(i==1||i==2||i==3||i==4){
   for(unsigned j=0;j<27;++j){f.lut[27*f.control+j]=i==2?2:0;f.lut[27*f.output+j]=0;}
   for(unsigned j=0;j<W+S;++j)f.targets[j]=i==4?1:0;
   if(i==3)for(unsigned j=f.start+W;j<W+S;++j)f.targets[j]=1;
  }
  if(i==5)f.limit=f.start;
  if(i==6){f.start=0;f.limit=1;for(unsigned j=0;j<27;++j){f.lut[27*f.control+j]=0;f.lut[27*f.output+j]=0;}for(unsigned j=0;j<W+S;++j)f.targets[j]=j<GATE||j==W?1:0;}
 }
 return v;
}
// Separate dense random suite: distinct candidates, no engineered constant LUTs.
static std::vector<Fixture> denseFixtures(){
 std::mt19937 rng(392681);std::vector<Fixture> v(96);
 for(auto& f:v){
  for(auto& x:f.links)x=rng()%N;
  for(auto& x:f.lut)x=rng()%3;
  for(auto& x:f.initial)x=rng()%3;
  for(auto& x:f.targets)x=rng()%2;
  f.control=rng()%N;f.output=(f.control+1+rng()%(N-1))%N;
  f.start=rng()%(S+1);f.limit=std::min(S,f.start+3);
 }
 return v;
}
static void compareDense(){
 auto f=denseFixtures();auto packed=pack(f);
 std::vector<Rating> expected;auto cpuStart=std::chrono::steady_clock::now();
 for(const auto& item:f)expected.push_back(reference(item));
 double cpu=std::chrono::duration<double>(std::chrono::steady_clock::now()-cpuStart).count();
 std::printf("DENSE CPU %zu cases reference_s=%.6f\n",f.size(),cpu);
 Fixture* d=nullptr;Progress* r=nullptr;PackedNeuron* p=nullptr;
 check(cudaMalloc(reinterpret_cast<void**>(&d),f.size()*sizeof(Fixture)));
 check(cudaMalloc(reinterpret_cast<void**>(&r),f.size()*sizeof(Progress)));
 check(cudaMalloc(reinterpret_cast<void**>(&p),packed.size()*sizeof(PackedNeuron)));
 check(cudaMemcpy(d,f.data(),f.size()*sizeof(Fixture),cudaMemcpyHostToDevice));
 check(cudaMemcpy(p,packed.data(),packed.size()*sizeof(PackedNeuron),cudaMemcpyHostToDevice));
 std::vector<Progress> initial,actual(f.size());
 for(const auto& item:f)initial.push_back(initialProgress(item));
 std::vector<double> times[3];const char* names[]={"baseline256","packed128","packed256"};
 for(unsigned round=0;round<3;++round)for(unsigned order=0;order<3;++order){
  unsigned mode=(round+order)%3;
  check(cudaMemcpy(r,initial.data(),initial.size()*sizeof(Progress),cudaMemcpyHostToDevice));
  auto t=std::chrono::steady_clock::now();double maxLaunch=0;bool all=false;
  for(unsigned i=0;i<(T-1+MAX_SLICE-1)/MAX_SLICE;++i){
   auto before=std::chrono::steady_clock::now();
   unsigned blocks=static_cast<unsigned>(f.size());
   if(mode==0)scoreSlice<<<blocks,256>>>(d,r,MAX_SLICE);
   else if(mode==1)packedSlice<128><<<blocks,128>>>(d,p,r,MAX_SLICE);
   else packedSlice<256><<<blocks,256>>>(d,p,r,MAX_SLICE);
   check(cudaGetLastError());check(cudaDeviceSynchronize());
   maxLaunch=std::max(maxLaunch,std::chrono::duration<double>(std::chrono::steady_clock::now()-before).count());
   check(cudaMemcpy(actual.data(),r,actual.size()*sizeof(Progress),cudaMemcpyDeviceToHost));
   all=std::all_of(actual.begin(),actual.end(),[](const Progress& q){return q.done!=0;});
   if(all)break;
   if(std::chrono::steady_clock::now()-t>std::chrono::seconds(10))throw std::runtime_error("Dense run exceeded time budget");
  }
  if(!all)throw std::runtime_error("Dense tick bound exceeded");
  auto elapsed=std::chrono::duration<double>(std::chrono::steady_clock::now()-t).count();
  for(unsigned i=0;i<actual.size();++i)if(!same(expected[i],actual[i].result))throw std::runtime_error("Dense GPU score mismatch");
  times[mode].push_back(elapsed);
  std::printf("DENSE MATCH %zu/%zu %s round=%u elapsed_s=%.6f max_launch_wall_s=%.6f\n",actual.size(),actual.size(),names[mode],round+1,elapsed,maxLaunch);
 }
 for(auto& a:times)std::sort(a.begin(),a.end());
 std::printf("DENSE MEDIAN baseline256=%.6f packed128=%.6f packed256=%.6f speedup128=%.4f speedup256=%.4f\n",times[0][1],times[1][1],times[2][1],times[0][1]/times[1][1],times[0][1]/times[2][1]);
 std::puts("DENSE MATCH TOTAL 864/864");
 check(cudaFree(p));check(cudaFree(r));check(cudaFree(d));
}
int main(int argc,char** argv){
 try{
  auto f=makeFixtures();std::vector<Rating> expected;for(const auto& x:f)expected.push_back(reference(x));
  // Known fixtures independently verify exact timeout, window advancement and gate.
  if(!same(expected[1],{0,f[1].limit})||!same(expected[2],{INVALID,f[2].start})||!same(expected[4],{W,f[4].start})||!same(expected[6],{GATE,1}))throw std::runtime_error("CPU reference fixture failed");
  std::printf("CPU reference: %zu cases; known outcomes passed\n",expected.size());
  unsigned comparisons=0;
  for(unsigned slice:{1u,31u,127u,128u}){
   for(unsigned i=0;i<f.size();++i){
    if(!same(expected[i],slicedCpu(f[i],slice)))throw std::runtime_error("CPU slice persistence mismatch");
    ++comparisons;
   }
  }
  std::printf("CPU SLICE MATCH %u/%u\n",comparisons,comparisons);
  pack(f);pack(denseFixtures());std::puts("CPU LUT PACK CHECK passed");
  if(argc==1||(argc==2&&std::string(argv[1])=="--cpu-only")){std::puts("GPU NOT TESTED");return 0;}
  if(argc!=2||std::string(argv[1])!="--gpu-test")throw std::runtime_error("Unknown argument");
  int count=0;check(cudaGetDeviceCount(&count));if(count!=1)throw std::runtime_error("Exactly one CUDA device required");
  cudaDeviceProp prop{};check(cudaGetDeviceProperties(&prop,0));std::printf("Device: %s\n",prop.name);
  Fixture* d=nullptr;Progress* r=nullptr;check(cudaMalloc(reinterpret_cast<void**>(&d),f.size()*sizeof(Fixture)));check(cudaMalloc(reinterpret_cast<void**>(&r),f.size()*sizeof(Progress)));
  check(cudaMemcpy(d,f.data(),f.size()*sizeof(Fixture),cudaMemcpyHostToDevice));
  std::vector<Progress> initial,actual(f.size());
  for(const auto& item:f)initial.push_back(initialProgress(item));
  for(unsigned block: {128u,256u}){
   check(cudaMemcpy(r,initial.data(),initial.size()*sizeof(Progress),cudaMemcpyHostToDevice));
   auto t=std::chrono::steady_clock::now();double maxLaunch=0;unsigned launches=0;
   bool all=false;
   for(unsigned i=0;i<(T-1+MAX_SLICE-1)/MAX_SLICE;++i){
    auto before=std::chrono::steady_clock::now();
    scoreSlice<<<unsigned(f.size()),block>>>(d,r,MAX_SLICE);check(cudaGetLastError());check(cudaDeviceSynchronize());
    maxLaunch=std::max(maxLaunch,std::chrono::duration<double>(std::chrono::steady_clock::now()-before).count());++launches;
    check(cudaMemcpy(actual.data(),r,actual.size()*sizeof(Progress),cudaMemcpyDeviceToHost));
    all=std::all_of(actual.begin(),actual.end(),[](const Progress& p){return p.done!=0;});
    if(all)break;
    if(std::chrono::steady_clock::now()-t>std::chrono::seconds(60))throw std::runtime_error("GPU test exceeded host time budget");
   }
   if(!all)throw std::runtime_error("GPU test failed to complete within tick bound");
   auto elapsed=std::chrono::duration<double>(std::chrono::steady_clock::now()-t).count();
   for(unsigned i=0;i<actual.size();++i)if(!same(expected[i],actual[i].result)){std::printf("Mismatch case %u: CPU %u/%u GPU %u/%u\n",i,expected[i].error,expected[i].shift,actual[i].result.error,actual[i].result.shift);throw std::runtime_error("GPU rating mismatch");}
   std::printf("GPU MATCH %zu/%zu block=%u launches=%u max_launch_wall_s=%.6f elapsed_s=%.6f\n",actual.size(),actual.size(),block,launches,maxLaunch,elapsed);
  }
  check(cudaFree(r));check(cudaFree(d));compareDense();return 0;
 }catch(const std::exception& e){std::fprintf(stderr,"%s\n",e.what());return 1;}
}
