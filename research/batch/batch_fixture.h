#pragma once
#include "../live/walk_fixture.h"
#include <algorithm>
#include <array>
#include <set>
#include <string>
namespace batch_fixture {
using walk_fixture::Case;
constexpr unsigned Count=128,ShardCount=8,PerShard=16;
inline void validateSet(const std::vector<Case>& cases){
 if(cases.empty()||cases.size()>Count)throw std::runtime_error("batch count");
 // Reject repeated seed vectors (including accidental cloned fixtures).
 // Use full seed material for equality, not a truncated hash.
 for(size_t i=0;i<cases.size();++i){
  walk_fixture::validate(cases[i]);
  for(size_t j=0;j<i;++j)
   if(!std::memcmp(cases[i].seeds,cases[j].seeds,sizeof(cases[i].seeds)))
    throw std::runtime_error("duplicate mutation stream");
 }
}
inline void save(const std::string& path,const std::vector<Case>& cases){
 validateSet(cases);
 std::ofstream out(path,std::ios::binary|std::ios::trunc);
 const std::uint32_t count=static_cast<std::uint32_t>(cases.size());
 out.write("HSBATCH1",8);out.write(reinterpret_cast<const char*>(&count),4);
 for(const auto& c:cases)out.write(reinterpret_cast<const char*>(&c),sizeof(c));
 if(!out)throw std::runtime_error("batch write failed");
}
inline std::vector<Case> load(const std::string& path,unsigned expected){
 std::ifstream in(path,std::ios::binary);
 char magic[8];std::uint32_t count=0;
 if(!in.read(magic,8)||std::memcmp(magic,"HSBATCH1",8)||
    !in.read(reinterpret_cast<char*>(&count),4)||count!=expected||count>Count||!count)
    throw std::runtime_error("batch header mismatch");
 std::vector<Case> cases(count);
 for(auto& c:cases)if(!in.read(reinterpret_cast<char*>(&c),sizeof(c)))throw std::runtime_error("truncated batch");
 if(in.peek()!=std::char_traits<char>::eof())throw std::runtime_error("trailing batch data");
 validateSet(cases);
 return cases;
}
}
