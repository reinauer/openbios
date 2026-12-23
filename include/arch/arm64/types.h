/* tag: data types for forth engine (ARM 64-bit / AArch64)
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#ifndef __TYPES_H
#define __TYPES_H

#include "mconfig.h"

#ifdef BOOTSTRAP
#include <inttypes.h>
#else
typedef unsigned char      uint8_t;
typedef unsigned short     uint16_t;
typedef unsigned int       uint32_t;
typedef unsigned long      uint64_t;
typedef unsigned long      uintptr_t;

typedef signed char        int8_t;
typedef short              int16_t;
typedef int                int32_t;
typedef long               int64_t;
typedef long               intptr_t;

#define PRId32 "d"
#define PRIu32 "u"
#define PRIx32 "x"
#define PRIX32 "X"
#define PRId64 "ld"
#define PRIu64 "lu"
#define PRIx64 "lx"
#define PRIX64 "lX"
#endif

/* endianness */
#include "autoconf.h"

/* physical address */
typedef uint64_t phys_addr_t;

#define FMT_plx "%016" PRIx64

/* cell based types */
typedef int64_t     cell;
typedef uint64_t    ucell;
typedef __int128_t  dcell;
typedef __uint128_t ducell;

#define FMT_cell    "%" PRId64
#define FMT_ucell   "%" PRIu64
#define FMT_ucellx  "%016" PRIx64
#define FMT_ucellX  "%016" PRIX64

typedef int64_t     prom_arg_t;
typedef uint64_t    prom_uarg_t;

#define PRIdPROMARG     PRId64
#define PRIuPROMARG     PRIu64
#define PRIxPROMARG     PRIx64
#define FMT_prom_arg    "%" PRIdPROMARG
#define FMT_prom_uarg   "%" PRIuPROMARG
#define FMT_prom_uargx  "%016" PRIxPROMARG

#define FMT_elf     "%#x"

#define bitspercell     (sizeof(cell) << 3)
#define bitsperdcell    (sizeof(dcell) << 3)

#define BITS        64
#define PAGE_SHIFT  12

/* size named types */
typedef unsigned char   u8;
typedef unsigned short  u16;
typedef unsigned int    u32;
typedef unsigned long   u64;

typedef signed char     s8;
typedef short           s16;
typedef int             s32;
typedef long            s64;

#endif
