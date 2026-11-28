#pragma once
// Offline job/result interchange. Native little-endian x86-64 ABI.
// No reference answers in requests, no network/submit actions.
#include "../live/resident_control.h"
#include <array>
namespace search_packet {
using walk_fixture::Case;
using walk_fixture::Score;
using walk_fixture::Invalid;
using walk_fixture::Steps;
constexpr unsigned Max=128;
using Nonce=std::array<unsigned char,32>;
struct Request{Nonce nonce{};Case input{};};
struct Result{
 Nonce nonce{};
 Score best{},parent{};
 std::uint32_t bestLinks[walk_fixture::N*3]{},finalLinks[walk_fixture::N*3]{};
};
static_assert(sizeof(Request)==sizeof(Case)+32);
static_assert(sizeof(Result)==32+16+walk_fixture::N*24);
inline void validate(const Request& r){
 const auto& c=r.input;
 walk_fixture::validate(c);
 if(r.nonce[0]!=1||r.nonce[1]!=(0x20|c.L)||r.nonce[2]!=c.K)
  throw std::runtime_error("nonce/control mismatch");
 if(c.expected.error||c.expected.shift||c.parent.error||c.parent.shift)
  throw std::runtime_error("request contains reference scores");
 for(auto n:c.bestLinks)if(n)throw std::runtime_error("request contains best wiring");
 for(auto n:c.finalLinks)if(n)throw std::runtime_error("request contains final wiring");
}
inline void validate(const Result& r){
 for(auto s:{r.best,r.parent})
  if(s.shift>walk_fixture::S||(s.error>walk_fixture::W&&s.error!=Invalid))throw std::runtime_error("invalid result score");
 for(auto n:r.bestLinks)if(n>=walk_fixture::N)throw std::runtime_error("invalid result best link");
 for(auto n:r.finalLinks)if(n>=walk_fixture::N)throw std::runtime_error("invalid result final link");
}
template<class X> inline void validateSet(const std::vector<X>& a){
 if(a.empty()||a.size()>Max)throw std::runtime_error("packet count");
 for(size_t i=0;i<a.size();++i){
  validate(a[i]);
  for(size_t j=0;j<i;++j)
   if(a[i].nonce==a[j].nonce)throw std::runtime_error("duplicate nonce");
 }
}
template<class X> inline void save(const std::string& path,const char* magic,const std::vector<X>& a){
 validateSet(a);std::ofstream f(path,std::ios::binary|std::ios::trunc);
 std::uint32_t n=static_cast<std::uint32_t>(a.size());
 f.write(magic,8);f.write(reinterpret_cast<const char*>(&n),4);
 for(const auto& x:a)f.write(reinterpret_cast<const char*>(&x),sizeof(x));
 if(!f)throw std::runtime_error("packet write failed");
}
template<class X> inline std::vector<X> load(const std::string& path,const char* magic){
 std::ifstream f(path,std::ios::binary);char h[8];std::uint32_t n=0;
 if(!f.read(h,8)||std::memcmp(h,magic,8)||!f.read(reinterpret_cast<char*>(&n),4)||!n||n>Max)
  throw std::runtime_error("packet header");
 std::vector<X> a(n);
 for(auto& x:a)if(!f.read(reinterpret_cast<char*>(&x),sizeof(x)))throw std::runtime_error("truncated packet");
 if(f.peek()!=std::char_traits<char>::eof())throw std::runtime_error("trailing packet data");
 validateSet(a);return a;
}
inline Result collect(const Request& r,const resident::Control& ctl,const std::uint32_t* links){
 if(!ctl.finished||ctl.step!=Steps)throw std::runtime_error("incomplete search");
 Result out{};out.nonce=r.nonce;out.best=ctl.best;out.parent=ctl.parent;
 std::memcpy(out.bestLinks,ctl.bestLinks,sizeof(out.bestLinks));
 std::memcpy(out.finalLinks,links,sizeof(out.finalLinks));validate(out);return out;
}
inline constexpr char Requests[]="HSREQ001",Results[]="HSRES001";
}
