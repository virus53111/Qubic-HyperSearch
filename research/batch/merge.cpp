#include "batch_fixture.h"
#include <iostream>
int main(int argc,char** argv){
 try{
  if(argc!=10)throw std::runtime_error("usage: batch-merge output shard0 ... shard7");
  std::vector<walk_fixture::Case> all;
  all.reserve(batch_fixture::Count);
  for(unsigned i=0;i<batch_fixture::ShardCount;++i){
   auto cases=batch_fixture::load(argv[i+2],batch_fixture::PerShard);
   all.insert(all.end(),cases.begin(),cases.end());
  }
  if(all.size()!=batch_fixture::Count)throw std::runtime_error("batch size mismatch");
  for(const auto& c:all){
   const auto& base=all.front();
   if(c.control!=base.control||c.output!=base.output||c.limit!=base.limit||
      std::memcmp(c.targets,base.targets,sizeof(c.targets)))throw std::runtime_error("mixed task contexts");
  }
  batch_fixture::save(argv[1],all);
  auto checked=batch_fixture::load(argv[1],batch_fixture::Count);
  std::cout<<"BATCH FIXTURE VALID "<<checked.size()<<"/"<<batch_fixture::Count<<std::endl;
  return 0;
 }catch(const std::exception& e){std::cerr<<e.what()<<std::endl;return 1;}
}
