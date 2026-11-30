// stdafx.h : includefile for standard system include files,
// or project specific include files that are used frequently, but
// are changed infrequently
//

#pragma once



#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <assert.h>
#include <stdint.h>
#include <limits.h>

#include <simde/x86/sse2.h>

#if defined(__x86_64__) || defined(_M_X64)
#include <xmmintrin.h>
#endif

#if defined(_MSC_VER)
#include <Windows.h>
#undef max
#undef min
#else
#include <stddef.h>
#define __forceinline inline
#define _byteswap_ushort(x) __builtin_bswap16((uint16)(x))
#define _byteswap_ulong(x) __builtin_bswap32((uint32)(x))
#define _byteswap_uint64(x) __builtin_bswap64((uint64)(x))
#define _BitScanForward(dst, x) (*(dst) = __builtin_ctz(x))
#define _BitScanReverse(dst, x) (*(dst) = (__builtin_clz(x) ^ 31))

#if defined(__x86_64__) && !defined(__APPLE__) && __has_include(<x86gprintrin.h>)
#include <x86gprintrin.h>
#else
static inline uint32_t _rotl(uint32_t x, int n) {
  return (((x) << (n)) | ((x) >> (32-(n))));
}
#endif
#endif


// TODO: reference additional headers your program requires here
typedef uint8_t byte;
typedef uint8_t uint8;
typedef uint32_t uint32;
typedef uint64_t uint64;
typedef int64_t int64;
typedef int32_t int32;
typedef uint16_t uint16;
typedef int16_t int16;
typedef unsigned int uint;

// Narrows a count the encoder derives from an int-sized block. A larger value means the
// encoder state is corrupt, so stop instead of silently truncating it.
static inline int CheckedInt(size_t v) {
  if (v > (size_t)INT_MAX) abort();
  return (int)v;
}

// Narrowing for 64-bit pointer differences and sizes. The codecs work on int-sized buffers, so
// these values always fit; a value outside the range means corrupt state, so stop rather than
// truncate it.
static inline int CheckedI32(int64_t v) {
  if (v < INT_MIN || v > INT_MAX) abort();
  return (int)v;
}
static inline int CheckedI32(uint64_t v) {
  if (v > (uint64_t)INT_MAX) abort();
  return (int)v;
}
// Unsigned 32-bit targets: accepts the uint32 range and, as the code did before, small negative
// values that are meant to wrap (two's complement), but nothing wider.
static inline uint32_t CheckedU32(int64_t v) {
  if (v < INT_MIN || v > (int64_t)UINT32_MAX) abort();
  return (uint32_t)v;
}
static inline uint32_t CheckedU32(uint64_t v) {
  if (v > UINT32_MAX) abort();
  return (uint32_t)v;
}
