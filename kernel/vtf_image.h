/*
 * VTForth embedded image header and C-ABI bridge definitions for OpenBIOS.
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * version 2.
 */

#ifndef _VTF_IMAGE_H
#define _VTF_IMAGE_H

#define VTF_IMAGE_MAGIC   0x56544631U  /* 'VTF1' */
#define VTF_FLAG_BE       (1U << 0)
#define VTF_FLAG_64BIT    (1U << 1)
#define VTF_FLAG_PIE      (1U << 2)

/* Fixed compact PIE arena layout shared by backend_openbios.fs: code and
 * JIT, data, meta, stacks. Data has twice the room with 64-bit cells.
 * CONFIG_SMALL_FORTH is the layout of images that are built with --small. */
#ifdef CONFIG_SMALL_FORTH
#define VTF_ARENA_CODE_MAX   0x000BE000UL
#define VTF_ARENA_DATA_MAX   0x00054000UL
#define VTF_ARENA_META_MAX   0x00050000UL
#define VTF_ARENA_STACK_MAX  0x00008000UL
#define VTF_SP0_OFFSET       0x00004000UL
#define VTF_RP0_OFFSET       0x00007FF0UL
#else
#define VTF_ARENA_CODE_MAX   0x00200000UL
#if __SIZEOF_POINTER__ == 8
#define VTF_ARENA_DATA_MAX   0x00200000UL
#else
#define VTF_ARENA_DATA_MAX   0x00100000UL
#endif
#define VTF_ARENA_META_MAX   0x00100000UL
#define VTF_ARENA_STACK_MAX  0x00100000UL
#define VTF_SP0_OFFSET       0x00080000UL
#define VTF_RP0_OFFSET       0x000FF000UL
#endif
#define VTF_ARENA_CODE_OFF   0x00000000UL
#define VTF_ARENA_DATA_OFF   (VTF_ARENA_CODE_OFF + VTF_ARENA_CODE_MAX)
#define VTF_ARENA_META_OFF   (VTF_ARENA_DATA_OFF + VTF_ARENA_DATA_MAX)
#define VTF_ARENA_STACK_OFF  (VTF_ARENA_META_OFF + VTF_ARENA_META_MAX)
#define VTF_ARENA_TOTAL_SIZE (VTF_ARENA_STACK_OFF + VTF_ARENA_STACK_MAX)

/*
 * 80-byte header at offset 0 of every .vtf image (target byte order).
 */
struct vtf_image_header {
	uint32_t magic;
	uint32_t flags;
	uint32_t code_off;
	uint32_t code_size;
	uint32_t data_off;
	uint32_t data_size;
	uint32_t meta_off;
	uint32_t meta_size;
	uint32_t reloc_off;
	uint32_t reloc_count;
	uint32_t trampoline_off;  /* offset in code to vtf_enter_asm(ctx, xt) */
	uint32_t init_off;        /* offset in code to OB-BOOT-INIT xt */
	uint32_t ctx_slot_off;    /* offset in arena to OB-CTX-SLOT */
	uint32_t latest_off;      /* offset in arena to LATEST-VAR */
	uint32_t dp_off;          /* offset in arena to DP */
	uint32_t meta_dp_off;     /* offset in arena to META-DP */
	uint32_t forth_off;       /* offset of appended OpenBIOS .fsb bundle */
	uint32_t forth_size;      /* byte length of appended .fsb bundle */
	uint32_t reserved0;
	uint32_t reserved1;
};

/*
 * Host C callback table exposed to os_openbios.fs via OB-HOST-OPS.
 * Every entry is a standard OpenBIOS C word (void (*)(void)) invoked via CALL-C
 * using the shared PUSH()/POP() data stack.
 */
struct vtf_host_ops {
	void (*ob_emit)(void);         /* +0*cell: ( c -- ) */
	void (*ob_type)(void);         /* +1*cell: ( a u -- ) */
	void (*ob_key)(void);          /* +2*cell: ( -- c ) */
	void (*ob_keyq)(void);         /* +3*cell: ( -- flag ) */
	void (*ob_alloc)(void);        /* +4*cell: ( sz -- addr ior ) */
	void (*ob_free)(void);         /* +5*cell: ( addr sz -- ior ) */
	void (*ob_jit_protect)(void);  /* +6*cell: ( exec? -- ) */
	void (*ob_jit_flush)(void);    /* +7*cell: ( addr len -- ) */
	void (*ob_bye)(void);          /* +8*cell: ( -- ) */
};

/*
 * Runtime VM context passed to vtf_enter_asm(ctx, xt).
 * Field offsets are fixed multiples of sizeof(uintptr_t) and must match
 * backend_openbios.fs.
 */
struct vtf_ctx {
	uintptr_t tos;          /* +0*cell */
	uintptr_t dsp;          /* +1*cell */
	uintptr_t rsp;          /* +2*cell */
	uintptr_t pie_base;     /* +3*cell */
	uintptr_t sp0;          /* +4*cell */
	uintptr_t rp0;          /* +5*cell */
	uintptr_t host_call_c;  /* +6*cell: void (*)(uintptr_t cfn) */
	uintptr_t host_ops;     /* +7*cell: struct vtf_host_ops * */
	uintptr_t jit_start;    /* +8*cell: start of JIT code region */
	uintptr_t jit_size;     /* +9*cell: size of JIT code region */
};

/* VTForth dictionary header layout (11 target cells, matching kernel_rt.fs) */
struct vtf_hdr {
	uintptr_t link;
	uintptr_t flags;
	uintptr_t xt;
	uintptr_t clen;
	uintptr_t ir;
	uintptr_t irlen;
	uintptr_t type;
	uintptr_t spec;
	uintptr_t nlen;
	uintptr_t nameptr;
	uintptr_t body;
};

#define VTF_FLG_IMMED   1
#define VTF_FLG_PRIM    2
#define VTF_FLG_SMUDGE  4

/* Load/relocate a .vtf image from memory and run OB-BOOT-INIT. Returns 0 on success. */
int vtf_load_image(const void *image, uintptr_t image_size);

/* Evaluate an embedded Forth source buffer inside the running VTForth VM. */
int vtf_eval_buffer(const char *src, uintptr_t len);

/* Print arena/word diagnostic for crash handlers. */
void vtf_dump_state(uintptr_t fault_addr, uintptr_t pc, uintptr_t lr);

#endif /* _VTF_IMAGE_H */
