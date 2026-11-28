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

// One block per candidate. Shared memory ping-pong state, shared rolling error
// ring. Uniform exit after synchronization; no approximate scores or atomics.
// This is a correctness-first baseline, not a tuned GPU miner.
__global__ void scoreKernel(const Fixture* fixtures,Rating* ratings){
 const auto& f=fixtures[blockIdx.x];
 __shared__ unsigned char state[2][N],ring[W];
 __shared__ unsigned shift,emitted,errors,done;
 const unsigned lane=threadIdx.x;
 for(unsigned i=lane;i<N;i+=blockDim.x)state[0][i]=f.initial[i];
 if(lane==0){shift=f.start;emitted=0;errors=0;done=0;}
 __syncthreads();
 for(unsigned tick=1;tick<T;++tick){
  auto* p=state[(tick-1)&1];auto* q=state[tick&1];
  for(unsigned n=lane;n<N;n+=blockDim.x){const auto* l=f.links+3*n;q[n]=f.lut[27*n+p[l[0]]+3u*p[l[1]]+9u*p[l[2]]];}
  __syncthreads();
  if(lane==0&&q[f.control]!=2){
   if(emitted>=f.start){
    unsigned offset=emitted-f.start,slot=offset%W;
    unsigned char miss=q[f.output]!=f.targets[emitted];
    if(offset>=W)errors-=ring[slot];
    ring[slot]=miss;errors+=miss;
   }
   ++emitted;
   if(emitted==shift+W){
    if(errors>GATE||shift>=f.limit){ratings[blockIdx.x]={errors,shift};done=1;}
    else ++shift;
   }
  }
  __syncthreads();
  if(done)return;
 }
 if(lane==0)ratings[blockIdx.x]={INVALID,shift};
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
int main(int argc,char** argv){
 try{
  auto f=makeFixtures();std::vector<Rating> expected;for(const auto& x:f)expected.push_back(reference(x));
  // Known fixtures independently verify exact timeout, window advancement and gate.
  if(!same(expected[1],{0,f[1].limit})||!same(expected[2],{INVALID,f[2].start})||!same(expected[4],{W,f[4].start})||!same(expected[6],{GATE,1}))throw std::runtime_error("CPU reference fixture failed");
  std::printf("CPU reference: %zu cases; known outcomes passed\n",expected.size());
  if(argc>1&&std::string(argv[1])=="--cpu-only"){std::puts("GPU NOT TESTED");return 0;}
  int count=0;check(cudaGetDeviceCount(&count));if(count<1)throw std::runtime_error("No CUDA device");
  cudaDeviceProp prop{};check(cudaGetDeviceProperties(&prop,0));std::printf("Device: %s\n",prop.name);
  Fixture* d=nullptr;Rating* r=nullptr;check(cudaMalloc(reinterpret_cast<void**>(&d),f.size()*sizeof(Fixture)));check(cudaMalloc(reinterpret_cast<void**>(&r),f.size()*sizeof(Rating)));
  check(cudaMemcpy(d,f.data(),f.size()*sizeof(Fixture),cudaMemcpyHostToDevice));
  std::vector<Rating> actual(f.size());
  for(unsigned block: {128u,256u}){
   auto t=std::chrono::steady_clock::now();
   scoreKernel<<<unsigned(f.size()),block>>>(d,r);check(cudaGetLastError());check(cudaDeviceSynchronize());
   auto elapsed=std::chrono::duration<double>(std::chrono::steady_clock::now()-t).count();
   check(cudaMemcpy(actual.data(),r,actual.size()*sizeof(Rating),cudaMemcpyDeviceToHost));
   for(unsigned i=0;i<actual.size();++i)if(!same(expected[i],actual[i])){std::printf("Mismatch case %u: CPU %u/%u GPU %u/%u\n",i,expected[i].error,expected[i].shift,actual[i].error,actual[i].shift);throw std::runtime_error("GPU rating mismatch");}
   std::printf("GPU MATCH %zu/%zu block=%u elapsed_s=%.6f\n",actual.size(),actual.size(),block,elapsed);
  }
  check(cudaFree(r));check(cudaFree(d));return 0;
 }catch(const std::exception& e){std::fprintf(stderr,"%s\n",e.what());return 1;}
}
