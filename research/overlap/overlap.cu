// Isolated offline experiment: overlap grading of tick t with recurrence t+1.
// Never grade speculative states after termination. No network or mining.
#define main original_score_main
#include "../cuda/offline_score.cu"
#undef main
template<unsigned Block>
__global__ void overlap(const Fixture* fixtures,const PackedNeuron* packed,Progress* progress,unsigned ticks){
 const auto& f=fixtures[blockIdx.x];auto& p=progress[blockIdx.x];
 if(p.done)return;
 __shared__ unsigned char state[2][N];
 const unsigned lane=threadIdx.x;
 PackedNeuron v[N/Block];
 #pragma unroll
 for(unsigned j=0;j<N/Block;++j){unsigned n=lane+j*Block;v[j]=packed[blockIdx.x*N+n];state[0][n]=p.state[n];}
 __syncthreads();
 unsigned parity=0;
 for(unsigned step=0;step<ticks;++step){
  auto* prev=state[parity];auto* next=state[parity^1];
  // All threads read prev; writes are confined to next. The first state
  // was already graded by the previous launch (or is initial).
  if(lane==0&&step){++p.tick;grade(p,f,prev);}
  #pragma unroll
  for(unsigned j=0;j<N/Block;++j){auto a=v[j];unsigned idx=prev[a.a]+3u*prev[a.b]+9u*prev[a.c];next[lane+j*Block]=static_cast<unsigned char>((a.lut>>(2*idx))&3u);}
  if(__syncthreads_or(lane==0&&p.done)){
   // prev is the terminal state; next is speculative and discarded.
   for(unsigned j=0;j<N/Block;++j)p.state[lane+j*Block]=prev[lane+j*Block];
   return;
  }
  parity^=1;
 }
 // Last produced state has not been graded. No next iteration can race it.
 if(lane==0){++p.tick;grade(p,f,state[parity]);}
 for(unsigned j=0;j<N/Block;++j)p.state[lane+j*Block]=state[parity][lane+j*Block];
}
static Rating model(const Fixture& f,unsigned slice){
 auto p=initialProgress(f);unsigned char state[2][N];std::memcpy(state[0],p.state,N);unsigned parity=0;
 while(!p.done){
  for(unsigned step=0;step<slice;++step){
   auto* prev=state[parity];auto* next=state[parity^1];
   if(step){++p.tick;grade(p,f,prev);}
   for(unsigned n=0;n<N;++n){const auto* l=f.links+3*n;next[n]=f.lut[27*n+prev[l[0]]+3u*prev[l[1]]+9u*prev[l[2]]];}
   if(p.done)break;
   parity^=1;
  }
  if(!p.done){++p.tick;grade(p,f,state[parity]);}
 }
 return p.result;
}
int main(int argc,char** argv){
 try{
  auto f=makeFixtures();unsigned matches=0;
  for(const auto& x:f){auto expected=reference(x);for(unsigned slice:{1u,31u,128u}){if(!same(expected,model(x,slice)))throw std::runtime_error("pipeline model mismatch");++matches;}}
  std::printf("PIPELINE CPU MODEL MATCH %u/%u\n",matches,matches);
  if(argc==1)return 0;
  if(argc!=2||std::string(argv[1])!="--gpu")throw std::runtime_error("unknown mode");
  // Only run on an explicitly authorized supervised GPU. No production path.
  auto dense=denseFixtures();f.insert(f.end(),dense.begin(),dense.end());auto packed=pack(f);
  std::vector<Rating> expected;std::vector<Progress> initial,actual(f.size());
  for(const auto& x:f){expected.push_back(reference(x));initial.push_back(initialProgress(x));}
  Fixture* d=nullptr;PackedNeuron* q=nullptr;Progress* p=nullptr;
  check(cudaMalloc(reinterpret_cast<void**>(&d),f.size()*sizeof(Fixture)));
  check(cudaMalloc(reinterpret_cast<void**>(&q),packed.size()*sizeof(PackedNeuron)));
  check(cudaMalloc(reinterpret_cast<void**>(&p),f.size()*sizeof(Progress)));
  check(cudaMemcpy(d,f.data(),f.size()*sizeof(Fixture),cudaMemcpyHostToDevice));
  check(cudaMemcpy(q,packed.data(),packed.size()*sizeof(PackedNeuron),cudaMemcpyHostToDevice));
  std::vector<double> times[2];
  for(unsigned round=0;round<4;++round)for(unsigned order=0;order<2;++order){
   unsigned arm=(round+order)%2;
   check(cudaMemcpy(p,initial.data(),initial.size()*sizeof(Progress),cudaMemcpyHostToDevice));
   auto start=std::chrono::steady_clock::now();bool all=false;
   for(unsigned i=0;i<(T-1+127)/128;++i){
    if(arm)overlap<256><<<f.size(),256>>>(d,q,p,128);
    else packedSlice<256><<<f.size(),256>>>(d,q,p,128);
    check(cudaGetLastError());
    check(cudaMemcpy(actual.data(),p,actual.size()*sizeof(Progress),cudaMemcpyDeviceToHost));
    all=std::all_of(actual.begin(),actual.end(),[](const Progress& x){return x.done!=0;});if(all)break;
    if(std::chrono::steady_clock::now()-start>std::chrono::seconds(30))throw std::runtime_error("deadline");
   }
   if(!all)throw std::runtime_error("incomplete");
   for(unsigned i=0;i<f.size();++i)if(!same(expected[i],actual[i].result))throw std::runtime_error("GPU score mismatch");
   double s=std::chrono::duration<double>(std::chrono::steady_clock::now()-start).count();times[arm].push_back(s);
   std::printf("PIPELINE GPU MATCH %zu/%zu arm=%u seconds=%.6f\n",f.size(),f.size(),arm,s);
  }
  for(auto& t:times)std::sort(t.begin(),t.end());
  std::printf("PIPELINE GPU MEDIAN SPEEDUP %.6f\n",(times[0][1]+times[0][2])/(times[1][1]+times[1][2]));
  check(cudaFree(p));check(cudaFree(q));check(cudaFree(d));return 0;
 }catch(const std::exception& e){std::fprintf(stderr,"%s\n",e.what());return 1;}
}
