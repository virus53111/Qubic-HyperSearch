#pragma once
#include <array>
#include <cstdint>
#include <cstddef>
#include <immintrin.h>
#include <utility>

// Offline exact AVX2 recurrence, eight independent neurons per vector.
// The state and LUT use 32-bit entries to allow safe indexed gathers.
template<std::size_t N,std::size_t W,std::uint64_t T,class M>
auto vectorAdvance(M& m)->decltype(m.advanceShift()){
 using Rating=decltype(m.advanceShift());
 static_assert(N%8==0);
 alignas(32) std::array<int,N> a,b,l0,l1,l2,base;
 alignas(32) std::array<int,N*27> lut;
 std::array<unsigned char,W> errors{};
 for(std::size_t i=0;i<N;++i){
  a[i]=m.curInitial[i];l0[i]=m.neighborIndices[3*i];l1[i]=m.neighborIndices[3*i+1];l2[i]=m.neighborIndices[3*i+2];base[i]=27*i;
 }
 for(std::size_t i=0;i<27*N;++i)lut[i]=m.curLut[i];
 int* p=a.data();int* q=b.data();
 const auto first=m.shift;std::uint64_t emitted=0,ticks=0;unsigned failure=0;
 while(true){
  if(++ticks>=T)return Rating{M::INFINITE_ERROR,static_cast<unsigned>(m.shift)};
  for(std::size_t i=0;i<N;i+=8){
   auto load=[](const int* ptr){return _mm256_load_si256(reinterpret_cast<const __m256i*>(ptr));};
   auto x=_mm256_i32gather_epi32(p,load(l0.data()+i),4);
   auto y=_mm256_i32gather_epi32(p,load(l1.data()+i),4);
   auto z=_mm256_i32gather_epi32(p,load(l2.data()+i),4);
   auto index=_mm256_add_epi32(load(base.data()+i),_mm256_add_epi32(x,_mm256_add_epi32(_mm256_add_epi32(y,_mm256_slli_epi32(y,1)),_mm256_add_epi32(z,_mm256_slli_epi32(z,3)))));
   auto result=_mm256_i32gather_epi32(lut.data(),index,4);
   _mm256_store_si256(reinterpret_cast<__m256i*>(q+i),result);
  }
  std::swap(p,q);
  if(p[m.controlIndex]==M::TRIT_UNKNOWN)continue;
  if(emitted>=first){auto offset=emitted-first;auto slot=offset%W;auto mismatch=static_cast<unsigned char>(p[m.outputIndex]!=m.outputs[emitted][0]);if(offset>=W)failure-=errors[slot];errors[slot]=mismatch;failure+=mismatch;}
  ++emitted;
  if(emitted==m.shift+W){if(failure>M::advanceThreshold||m.shift>=m.shiftLimit)return Rating{failure,static_cast<unsigned>(m.shift)};++m.shift;}
 }
}

// Reproduce the upstream walk's accept, rollback, and best-state semantics,
// replacing only the scoring callback. No pool connection or nonce submission.
template<std::size_t Steps,class M,class Score>
auto candidateWalk(M& m,unsigned L,unsigned K,unsigned char mode,Score score)->decltype(m.advanceShift()){
 auto current=score(m),best=current;m.parentRating=current;m.snapshotBest();
 for(std::size_t step=0;step<Steps;++step){
  m.snapshotPrev();auto old=m.shift;
  for(unsigned j=0;j<L;++j)m.mutate(mode,m.mutationSeed[step*score_bpp9000::MAX_CHANGES_PER_STEP+j]);
  auto trial=score(m);
  bool keep=trial.isValid()&&(step<K?trial.errorWorseOrEqual(current):trial.isNotWorseThan(current));
  if(keep)current=trial;else{m.rollbackPrev();m.shift=old;}
  if(step>=K&&current.isValid()&&current.isNotWorseThan(best)){best=current;m.snapshotBest();}
 }
 m.shift=best.shift;return best;
}
