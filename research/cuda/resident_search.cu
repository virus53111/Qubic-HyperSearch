// New-candidate offline GPU search; no known answers and no network.
// Developer-only: run solely within a thermal/power supervisor, not bare.
#define HS_RESIDENT_LIBRARY
#include "resident_walk.cu"
#include "../integration/search_packet.h"
namespace p=search_packet;
int main(int argc,char** argv){
 try{
  if(argc!=4)throw std::runtime_error("usage: resident-search --validate|--gpu requests results");
  auto a=p::load<p::Request>(argv[2],p::Requests);
  if(std::string(argv[1])=="--validate"){
   std::cout<<"REQUESTS VALID "<<a.size()<<" GPU NOT EXECUTED"<<std::endl;return 0;
  }
  if(std::string(argv[1])!="--gpu")throw std::runtime_error("unknown mode");
  int devices=0;check(cudaGetDeviceCount(&devices));if(devices!=1)throw std::runtime_error("exactly one GPU required");
  check(cudaFree(nullptr));
  auto start=std::chrono::steady_clock::now();
  unsigned count=static_cast<unsigned>(a.size());
  std::vector<ResidentWalk> v;std::vector<walk_fixture::Case> c;
  v.reserve(count);c.reserve(count);
  for(auto& r:a){v.push_back(init(r.input));c.push_back(r.input);}
  DeviceBuffer<ResidentWalk> d(count);DeviceBuffer<walk_fixture::Case> cases(count);DeviceBuffer<unsigned> flags(count);
  check(cudaMemcpy(d.get(),v.data(),count*sizeof(ResidentWalk),cudaMemcpyHostToDevice));
  check(cudaMemcpy(cases.get(),c.data(),count*sizeof(walk_fixture::Case),cudaMemcpyHostToDevice));
  check(cudaMemset(flags.get(),0,count*sizeof(unsigned)));
  std::vector<unsigned> finished(count);unsigned launches=0;bool all=false;
  constexpr unsigned bound=(walk_fixture::Steps+1)*((T-1+MAX_SLICE-1)/MAX_SLICE);
  for(unsigned i=0;i<bound;++i){
   residentSlice<true,256><<<count,256>>>(d.get(),cases.get(),flags.get());
   check(cudaGetLastError());++launches;
   if(launches%16==0||launches==bound){
    check(cudaMemcpy(finished.data(),flags.get(),count*sizeof(unsigned),cudaMemcpyDeviceToHost));
    if(std::chrono::steady_clock::now()-start>std::chrono::seconds(100))throw std::runtime_error("search deadline");
    all=std::all_of(finished.begin(),finished.end(),[](unsigned x){return x!=0;});if(all)break;
   }
  }
  if(!all)throw std::runtime_error("search launch bound");
  check(cudaMemcpy(v.data(),d.get(),count*sizeof(ResidentWalk),cudaMemcpyDeviceToHost));
  std::vector<p::Result> out;out.reserve(count);
  for(unsigned i=0;i<count;++i)out.push_back(p::collect(a[i],v[i].control,v[i].f.links));
  p::save(argv[3],p::Results,out);
  double seconds=std::chrono::duration<double>(std::chrono::steady_clock::now()-start).count();
  std::cout<<"GPU CANDIDATES UNVERIFIED "<<count<<" seconds="<<seconds<<" launches="<<launches
   <<" candidates_per_s="<<count/seconds<<" submitted=0"<<std::endl;return 0;
 }catch(const std::exception& e){std::cerr<<e.what()<<std::endl;return 1;}
}
