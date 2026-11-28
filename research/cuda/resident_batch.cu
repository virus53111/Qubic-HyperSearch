// Developer-only offline throughput experiment. NOT included in the installer.
// Execute only under a thermal/power supervisor. No network or wallet.
#define HS_RESIDENT_LIBRARY
#include "resident_walk.cu"
#include "../batch/batch_fixture.h"
struct BatchTiming{double seconds=0;uint64_t launches=0;};
template<unsigned Block,unsigned SliceTicks=MAX_SLICE,bool Bounded=false>
static uint64_t runChunk(const walk_fixture::Case* input,unsigned count,
                         std::chrono::steady_clock::time_point deadline){
 std::vector<ResidentWalk> v;v.reserve(count);
 for(unsigned i=0;i<count;++i)v.push_back(init(input[i]));
 DeviceBuffer<ResidentWalk> d(count);
 DeviceBuffer<walk_fixture::Case> c(count);
 DeviceBuffer<unsigned> flags(count);
 check(cudaMemcpy(d.get(),v.data(),count*sizeof(ResidentWalk),cudaMemcpyHostToDevice));
 check(cudaMemcpy(c.get(),input,count*sizeof(walk_fixture::Case),cudaMemcpyHostToDevice));
 check(cudaMemset(flags.get(),0,count*sizeof(unsigned)));
 std::vector<unsigned> finished(count);
 constexpr unsigned bound=(walk_fixture::Steps+1)*((T-1+SliceTicks-1)/SliceTicks);
 bool all=false;unsigned launches=0;
 for(unsigned i=0;i<bound;++i){
  residentSlice<true,Block,SliceTicks,Bounded><<<count,Block>>>(d.get(),c.get(),flags.get());
  check(cudaGetLastError());++launches;
  if(launches%16==0||launches==bound){
   check(cudaMemcpy(finished.data(),flags.get(),count*sizeof(unsigned),cudaMemcpyDeviceToHost));
   all=std::all_of(finished.begin(),finished.end(),[](unsigned x){return x!=0;});
   if(std::chrono::steady_clock::now()>deadline)throw std::runtime_error("batch deadline");
   if(all)break;
  }
 }
 if(!all)throw std::runtime_error("batch launch bound");
 check(cudaMemcpy(v.data(),d.get(),count*sizeof(ResidentWalk),cudaMemcpyDeviceToHost));
 for(unsigned i=0;i<count;++i)resident::verify(v[i].control,v[i].f.links,input[i]);
 return launches;
}
template<unsigned Block,unsigned SliceTicks=MAX_SLICE,bool Bounded=false>
static BatchTiming runCorpus(const std::vector<walk_fixture::Case>& c,unsigned width){
 auto start=std::chrono::steady_clock::now();
 auto deadline=start+std::chrono::seconds(100);
 BatchTiming out;
 for(unsigned i=0;i<c.size();i+=width)
  out.launches+=runChunk<Block,SliceTicks,Bounded>(c.data()+i,std::min(width,unsigned(c.size()-i)),deadline);
 out.seconds=std::chrono::duration<double>(std::chrono::steady_clock::now()-start).count();
 std::cout<<"BATCH GPU MATCH "<<c.size()<<"/"<<c.size()<<" blocks="<<width
  <<" threads="<<Block<<" slice_ticks="<<SliceTicks<<" bounded="<<Bounded<<" seconds="<<out.seconds<<" unique_paths_per_s="
  <<c.size()/out.seconds<<" launches="<<out.launches<<std::endl;
 return out;
}
int main(int argc,char** argv){
 try{
  if(argc!=3)throw std::runtime_error("usage: resident-batch --validate|--suite|--gpu32|--gpu64|--gpu128|--gpu128t128|--gpu128s512|--gpu128bound|--gpu128s512bound fixture.bin");
  auto c=batch_fixture::load(argv[2],batch_fixture::Count);
  std::string mode=argv[1];
  if(mode=="--validate"){
   std::cout<<"BATCH FIXTURE VALID "<<c.size()<<"/"<<batch_fixture::Count<<" GPU NOT TESTED"<<std::endl;
   return 0;
  }
  if(mode!="--suite"&&mode!="--gpu32"&&mode!="--gpu64"&&mode!="--gpu128"&&mode!="--gpu128t128"&&mode!="--gpu128s512"&&mode!="--gpu128bound"&&mode!="--gpu128s512bound")
   throw std::runtime_error("unknown mode");
  int count=0;check(cudaGetDeviceCount(&count));
  if(count!=1)throw std::runtime_error("exactly one GPU required");
  cudaDeviceProp prop{};check(cudaGetDeviceProperties(&prop,0));
  std::cout<<"BATCH DEVICE "<<prop.name<<" SMs="<<prop.multiProcessorCount<<std::endl;
  // Initialize context outside measured intervals equally for each mode.
  check(cudaFree(nullptr));
  if(mode=="--suite"){
   // Fixed order; diagnostic only, not a statistically independent energy test.
   auto base=runCorpus<256>(c,32);
   auto wide=runCorpus<256>(c,128);
   auto opt=runCorpus<256,512,true>(c,128);
   std::cout<<"BATCH SUITE MATCH 384/384 base32_s="<<base.seconds<<" wide128_s="<<wide.seconds
    <<" opt128_s="<<opt.seconds<<" wide_over_base="<<base.seconds/wide.seconds
    <<" opt_over_wide="<<wide.seconds/opt.seconds<<" opt_over_base="<<base.seconds/opt.seconds<<std::endl;
  }
  else if(mode=="--gpu32")runCorpus<256>(c,32);
  else if(mode=="--gpu64")runCorpus<256>(c,64);
  else if(mode=="--gpu128")runCorpus<256>(c,128);
  else if(mode=="--gpu128t128")runCorpus<128>(c,128);
  else if(mode=="--gpu128s512")runCorpus<256,512,false>(c,128);
  else if(mode=="--gpu128bound")runCorpus<256,MAX_SLICE,true>(c,128);
  else runCorpus<256,512,true>(c,128);
  return 0;
 }catch(const std::exception& e){std::cerr<<e.what()<<std::endl;return 1;}
}
