#pragma once
// Transport-independent preparation and admission for current BPP9000.
// No transport, credentials, signing, deposits or submissions in this module.
#include "score_bpp9000.h"
#include "../live/walk_fixture.h"
#include <array>
#include <limits>
#include <string>
namespace live_job {
using Miner=score_bpp9000::Miner<18,1,8928,8760,100000,3,1024,1000,4350,168>;
using Rating=score_bpp9000::Rating;
using Bytes32=std::array<unsigned char,32>;
struct Job{
 std::string id;
 unsigned epoch=0,anchor=0,freshness=0,limit=0,threshold=0,parentShift=0;
 bool root=true;
 Bytes32 spectrum{},firstFrameHash{},publicKey{},anchorDigest{};
 std::vector<unsigned char> targets;
 Miner::ANN parent{};
};
static_assert(sizeof(Miner::ANN)==34816,"current canonical ANN ABI");
inline bool nonzero(const Bytes32& a){for(auto x:a)if(x)return true;return false;}
inline bool fresh(const Job& j,unsigned epoch,unsigned tick){
 return epoch==j.epoch&&tick>=j.anchor&&tick-j.anchor<j.freshness;
}
inline void validate(const Job& j,unsigned epoch,unsigned tick){
 if(j.id.empty()||j.id.size()>256||!j.epoch||!j.anchor||!j.freshness||
    !fresh(j,epoch,tick)||j.limit>168||j.parentShift>j.limit||
    (j.root&&j.parentShift)||!j.threshold||j.threshold>8760||
    j.targets.size()!=8760+j.limit||
    !nonzero(j.spectrum)||!nonzero(j.publicKey)||!nonzero(j.anchorDigest))
  throw std::runtime_error("invalid or stale job context");
 for(auto v:j.targets)if(v>1)throw std::runtime_error("invalid target");
 Bytes32 actual{};
 KangarooTwelve(j.targets.data(),8760,actual.data(),32);
 if(actual!=j.firstFrameHash)throw std::runtime_error("task hash mismatch");
 if(!j.root){
  for(auto v:j.parent.neighbor)if(v>=1024)throw std::runtime_error("invalid parent link");
  for(auto v:j.parent.initialNeuronValues)if(v>2)throw std::runtime_error("invalid parent state");
  for(auto v:j.parent.lut)if(v>2)throw std::runtime_error("invalid parent LUT");
 }
}
inline walk_fixture::Case prepare(Miner& m,const Job& j,const Bytes32& nonce,
 unsigned epoch,unsigned tick,const Bytes32& poolSpectrum){
 validate(j,epoch,tick);
 // Caller must build the read-only random2 pool from this exact spectrum.
 if(poolSpectrum!=j.spectrum||!Miner::isCanonicalAntNonce(nonce.data()))
  throw std::runtime_error("pool context or nonce mismatch");
 m.deriveControlOutput(j.spectrum.data());
 if(!m.loadTaskTargets(j.targets.data(),j.targets.size()))throw std::runtime_error("target load failed");
 if(j.root){m.deriveRootMaterial(j.publicKey.data());m.applyRootMaterial();}
 else m.expand(j.parent);
 m.deriveMutationSeeds(j.publicKey.data(),nonce.data(),j.anchorDigest.data());
 m.shift=j.parentShift;m.shiftLimit=j.limit;
 walk_fixture::Case c{};
 c.control=m.controlIndex;c.output=m.outputIndex;c.start=j.parentShift;c.limit=j.limit;
 c.L=Miner::changesPerStep(nonce.data());c.K=nonce[2];
 std::memcpy(c.links,m.neighborIndices,sizeof(c.links));
 std::memcpy(c.lut,m.curLut,sizeof(c.lut));std::memcpy(c.initial,m.curInitial,sizeof(c.initial));
 std::memcpy(c.targets,j.targets.data(),j.targets.size());
 std::memcpy(c.seeds,m.mutationSeed,sizeof(c.seeds));
 return c;
}
// Deliberately conservative network-floor gate, not a pool share rule.
// Recomputed independently on the identical job, NOT the recorded parent score.
// Both scores and context must be provided by a validated independent scorer.
inline bool candidate(const Job& j,Rating child,Rating parent,unsigned epoch,unsigned tick){
 if(!fresh(j,epoch,tick)||!child.isValid()||child.error>8760||
    child.shift<j.parentShift||child.shift>j.limit||
    !child.clearsFloor(j.threshold))return false;
 if(j.root)return true;
 return parent.isValid()&&parent.error<=8760&&parent.shift>=j.parentShift&&
        parent.shift<=j.limit&&child.isBetterThan(parent);
}
}
