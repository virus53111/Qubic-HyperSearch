#pragma once
#include <cstdint>
#include <cstring>
#include <fstream>
#include <stdexcept>
#include <string>
#include <vector>

// Portable little-endian fixture format for x86-64 Windows/Linux.
// No private key, wallet or real anchor signature. Only public task targets
// and reference-derived synthetic root and mutation seeds.
namespace walk_fixture {
constexpr unsigned N=1024,W=8760,S=168,Steps=1000,Stride=10,Count=3;
constexpr unsigned Invalid=0xffffffffu;
struct Score{std::uint32_t error,shift;};
struct Case {
 std::uint32_t control,output,start,limit,L,K;
 std::uint32_t links[N*3];
 unsigned char lut[N*27],initial[N],targets[W+S];
 std::uint64_t seeds[Steps*Stride];
 Score expected,parent;
 std::uint32_t bestLinks[N*3],finalLinks[N*3];
};
static_assert(sizeof(Score)==8);
static_assert(sizeof(Case)==24+N*12+N*27+N+W+S+Steps*Stride*8+16+N*24,"fixture ABI");
inline bool equal(Score a,Score b){return a.error==b.error&&a.shift==b.shift;}
inline bool better(Score a,Score b){return a.shift!=b.shift?a.shift>b.shift:a.error<b.error;}
inline void validate(const Case& c){
 if(c.control>=N||c.output>=N||c.control==c.output||c.start>c.limit||c.limit>S||c.L<1||c.L>Stride||c.K>255)throw std::runtime_error("invalid fixture parameters");
 for(auto n:c.links)if(n>=N)throw std::runtime_error("invalid fixture link");
 for(auto n:c.bestLinks)if(n>=N)throw std::runtime_error("invalid best link");
 for(auto n:c.finalLinks)if(n>=N)throw std::runtime_error("invalid final link");
 for(auto n:c.lut)if(n>2)throw std::runtime_error("invalid fixture LUT");
 for(auto n:c.initial)if(n>2)throw std::runtime_error("invalid initial trit");
 for(auto n:c.targets)if(n>1)throw std::runtime_error("invalid target");
 for(auto s:{c.expected,c.parent})if(s.shift>c.limit||(s.error>W&&s.error!=Invalid))throw std::runtime_error("invalid score");
}
inline void save(const std::string& path,const std::vector<Case>& cases){
 if(cases.size()!=Count)throw std::runtime_error("fixture count");
 std::ofstream out(path,std::ios::binary|std::ios::trunc);
 out.write("HSWALK01",8);
 for(const auto& c:cases){validate(c);out.write(reinterpret_cast<const char*>(&c),sizeof(c));}
 if(!out)throw std::runtime_error("fixture write failed");
}
inline std::vector<Case> load(const std::string& path){
 std::ifstream in(path,std::ios::binary);char magic[8]{};
 if(!in.read(magic,8)||std::memcmp(magic,"HSWALK01",8))throw std::runtime_error("bad fixture magic");
 std::vector<Case> cases(Count);
 for(auto& c:cases){if(!in.read(reinterpret_cast<char*>(&c),sizeof(c)))throw std::runtime_error("truncated fixture");validate(c);}
 if(in.peek()!=std::char_traits<char>::eof())throw std::runtime_error("trailing fixture data");
 return cases;
}
// Equivalent to canonical upstream mutateWiring, including repeated slots.
inline void mutate(std::uint32_t* links,std::uint64_t seed){
 auto slot=seed%(3*N);auto target=std::uint32_t((seed/(3*N))%N);
 if(target==links[slot])target=(target+1)%N;
 links[slot]=target;
}
}
