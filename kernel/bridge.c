/*
 * OpenBIOS <-> VTForth C-ABI bridge and embedded .vtf image loader.
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * version 2.
 */

#ifdef BOOTSTRAP
#include <stdio.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include <sys/mman.h>
#ifdef __APPLE__
#include <libkern/OSCacheControl.h>
#endif
#endif

#include "config.h"
#include "sysinclude.h"
#include "kernel/kernel.h"
#include "kernel/stack.h"
#include "vtf_image.h"

#ifndef BOOTSTRAP
#include "libc/stdlib.h"
#include "libc/string.h"
#include "libopenbios/heap.h"
#ifdef CONFIG_OFMEM
#include "libopenbios/ofmem.h"
#endif
#endif

/* Public stack globals required by include/kernel/stack.h & lib/client.c */
ucell PC = 0;
int dstackcnt = 0;
cell dstack[dstacksize];
int rstackcnt = 0;
cell rstack[rstacksize];
int dbgrstackcnt = 0;

volatile int interruptforth = 0;

/* Runtime VTForth state */
typedef void (*vtf_trampoline_fn)(struct vtf_ctx *ctx, uintptr_t xt);

static unsigned char *vtf_arena = NULL;
static vtf_trampoline_fn vtf_trampoline = NULL;
static uintptr_t *vtf_latest_ptr = NULL;
static struct vtf_ctx vtf_ctx;
static int vtf_ready = 0;

/* Calls from a trap use dstack above this, and their own part of the stacks */
static int dstackbase = 0;
static int trap_level = 0;

#define TRAP_LEVELS	4
#define TRAP_STACK_SIZE	0x10000

/* Sync C dstack[1..dstackcnt] into VTForth's descending stack & TOS */
static void vtf_sync_in(void)
{
	ucell *sp0 = (ucell *)vtf_ctx.sp0;
	const cell *stack = dstack + dstackbase;
	int n = dstackcnt - dstackbase;

	if (n <= 0) {
		vtf_ctx.dsp = (uintptr_t)sp0;
		vtf_ctx.tos = 0;
		return;
	}
	if (n >= dstacksize - dstackbase)
		n = dstacksize - dstackbase - 1;

	/* VTForth pushes a dummy 0 into sp0[-1] on first push from empty */
	sp0[-1] = 0;
	for (int i = 1; i < n; i++)
		sp0[-(i + 1)] = (ucell)stack[i];
	vtf_ctx.dsp = (uintptr_t)(sp0 - n);
	vtf_ctx.tos = (uintptr_t)(ucell)stack[n];
}

/* Sync VTForth's descending stack & TOS back into C dstack[1..dstackcnt] */
static void vtf_sync_out(void)
{
	ucell *sp0 = (ucell *)vtf_ctx.sp0;
	ucell *dsp = (ucell *)vtf_ctx.dsp;
	cell *stack = dstack + dstackbase;
	intptr_t n = sp0 - dsp;

	if (n <= 0) {
		dstackcnt = dstackbase;
		return;
	}
	if (n >= dstacksize - dstackbase)
		n = dstacksize - dstackbase - 1;

	dstackcnt = dstackbase + (int)n;
	for (int i = 1; i < n; i++)
		stack[i] = (cell)sp0[-(i + 1)];
	stack[n] = (cell)vtf_ctx.tos;
}

/*
 * Invoked by the VTForth CALL-C primitive with a C function pointer (void (*)(void)).
 * Fully re-entrant: the C function may PUSH/POP and call enterforth() recursively.
 */
static void vtf_host_call_c(uintptr_t cfn_addr)
{
	void (*fn)(void) = (void (*)(void))cfn_addr;

	vtf_sync_out();
	if (fn)
		fn();
	vtf_sync_in();
}

static void vtf_icache_flush(void *addr, uintptr_t len)
{
	if (!len)
		return;
#if defined(__APPLE__)
	sys_icache_invalidate(addr, (size_t)len);
#elif defined(__riscv)
	(void)addr;
	__asm__ __volatile__("fence.i" ::: "memory");
#elif defined(__aarch64__)
	{
		uintptr_t p = (uintptr_t)addr & ~(uintptr_t)63;
		uintptr_t end = (uintptr_t)addr + len;
		for (; p < end; p += 64)
			__asm__ __volatile__("dc cvau, %0" :: "r"(p) : "memory");
		__asm__ __volatile__("dsb ish" ::: "memory");
		p = (uintptr_t)addr & ~(uintptr_t)63;
		for (; p < end; p += 64)
			__asm__ __volatile__("ic ivau, %0" :: "r"(p) : "memory");
		__asm__ __volatile__("dsb ish\n\tisb" ::: "memory");
	}
#elif defined(__arm__)
	{
		uintptr_t p = (uintptr_t)addr & ~(uintptr_t)31;
		uintptr_t end = (uintptr_t)addr + len;
		for (; p < end; p += 32)
			__asm__ __volatile__("mcr p15, 0, %0, c7, c11, 1" :: "r"(p) : "memory");
		__asm__ __volatile__("dsb" ::: "memory");
		p = (uintptr_t)addr & ~(uintptr_t)31;
		for (; p < end; p += 32)
			__asm__ __volatile__("mcr p15, 0, %0, c7, c5, 1" :: "r"(p) : "memory");
		__asm__ __volatile__("dsb\n\tisb" ::: "memory");
	}
#elif defined(__powerpc__) || defined(__powerpc64__)
	{
		uintptr_t p = (uintptr_t)addr & ~(uintptr_t)31;
		uintptr_t end = (uintptr_t)addr + len;
		for (; p < end; p += 32)
			__asm__ __volatile__("dcbst 0, %0" :: "r"(p) : "memory");
		__asm__ __volatile__("sync" ::: "memory");
		p = (uintptr_t)addr & ~(uintptr_t)31;
		for (; p < end; p += 32)
			__asm__ __volatile__("icbi 0, %0" :: "r"(p) : "memory");
		__asm__ __volatile__("sync\n\tisync" ::: "memory");
	}
#elif defined(CONFIG_SUN4C)
	/* One cache for both, and the processor may trap on a flush */
	(void)addr;
#elif defined(__sparc__)
	{
		uintptr_t p = (uintptr_t)addr & ~(uintptr_t)7;
		uintptr_t end = (uintptr_t)addr + len;
		for (; p < end; p += 8)
			__asm__ __volatile__("flush %0" :: "r"(p) : "memory");
	}
#else
	(void)addr;
	__asm__ __volatile__("" ::: "memory");
#endif
}

/*
 * Host callbacks exposed to os_openbios.fs via struct vtf_host_ops.
 */
static void ob_host_emit(void)
{
	int c = (int)POP();
	putchar(c);
}

static void ob_host_type(void)
{
	ucell len = POP();
	const char *s = (const char *)cell2pointer(POP());
	if (!s)
		return;
	for (ucell i = 0; i < len; i++)
		putchar((unsigned char)s[i]);
}

static void ob_host_key(void)
{
	PUSH((ucell)(unsigned char)getchar());
}

static void ob_host_keyq(void)
{
	PUSH(availchar() ? (ucell)-1 : 0);
}

static void ob_host_alloc(void)
{
	ucell sz = POP();
	void *p = sz ? malloc((size_t)sz) : NULL;
	if (!p) {
		PUSH(0);
		PUSH((ucell)-1);
		return;
	}
	memset(p, 0, (size_t)sz);
	PUSH(pointer2cell(p));
	PUSH(0);
}

static void ob_host_free(void)
{
	ucell sz = POP();
	void *p = cell2pointer(POP());
	(void)sz;
	if (p)
		free(p);
	PUSH(0);
}

static void ob_host_jit_protect(void)
{
	ucell exec_mode = POP();
#ifdef CONFIG_HOST_UNIX
	if (vtf_ctx.jit_start && vtf_ctx.jit_size) {
		int prot = exec_mode ? (PROT_READ | PROT_EXEC) : (PROT_READ | PROT_WRITE);
		mprotect((void *)vtf_ctx.jit_start, (size_t)vtf_ctx.jit_size, prot);
	}
#else
	(void)exec_mode;
#endif
}

static void ob_host_jit_flush(void)
{
	ucell len = POP();
	void *addr = cell2pointer(POP());
	vtf_icache_flush(addr, (uintptr_t)len);
}

static void ob_host_bye(void)
{
	interruptforth = FORTH_INTSTAT_STOP;
}

static void ob_ioc_fetch(void)
{
	ucell port = POP();
	PUSH((ucell)inb(port));
}

static void ob_ioc_store(void)
{
	ucell port = POP();
	ucell val = POP();
	outb((uint8_t)val, port);
}

static void ob_iow_fetch(void)
{
	ucell port = POP();
	PUSH((ucell)inw(port));
}

static void ob_iow_store(void)
{
	ucell port = POP();
	ucell val = POP();
	outw((uint16_t)val, port);
}

static void ob_iol_fetch(void)
{
	ucell port = POP();
	PUSH((ucell)inl(port));
}

static void ob_iol_store(void)
{
	ucell port = POP();
	ucell val = POP();
	outl((uint32_t)val, port);
}

static void vtf_bind_builtin_cfunc(const char *name, void (*fn)(void))
{
	xt_t is_cfunc = findword("IS-CFUNC");
	if (!is_cfunc)
		return;
	PUSH(pointer2cell(fn));
	PUSH(pointer2cell(name));
	PUSH((ucell)strlen(name));
	enterforth(is_cfunc);
}

/* Executing a variable gives its address */
static void vtf_set_variable(const char *name, uintptr_t value)
{
	xt_t xt = findword(name);

	if (!xt)
		return;
	enterforth(xt);
	*(uintptr_t *)cell2pointer(POP()) = value;
}

static struct vtf_host_ops ob_host_ops = {
	.ob_emit        = ob_host_emit,
	.ob_type        = ob_host_type,
	.ob_key         = ob_host_key,
	.ob_keyq        = ob_host_keyq,
	.ob_alloc       = ob_host_alloc,
	.ob_free        = ob_host_free,
	.ob_jit_protect = ob_host_jit_protect,
	.ob_jit_flush   = ob_host_jit_flush,
	.ob_bye         = ob_host_bye,
};

static int ascii_tolower(int c)
{
	if (c >= 'A' && c <= 'Z')
		return c + ('a' - 'A');
	return c;
}

static int name_ieq(const char *a, uintptr_t alen, const char *b, uintptr_t blen)
{
	if (alen != blen)
		return 0;
	for (uintptr_t i = 0; i < alen; i++) {
		if (ascii_tolower((unsigned char)a[i]) != ascii_tolower((unsigned char)b[i]))
			return 0;
	}
	return 1;
}

int vtf_load_image(const void *image, uintptr_t image_size)
{
	const unsigned char *img = (const unsigned char *)image;
	const struct vtf_image_header *hdr;
	uintptr_t jit_off;
	const uint32_t *relocs;

	if (!img || image_size < sizeof(*hdr))
		return -1;

	hdr = (const struct vtf_image_header *)img;
	if (hdr->magic != VTF_IMAGE_MAGIC)
		return -1;

	if (hdr->code_off + hdr->code_size > image_size ||
	    hdr->data_off + hdr->data_size > image_size ||
	    hdr->meta_off + hdr->meta_size > image_size ||
	    hdr->reloc_off + (uintptr_t)hdr->reloc_count * sizeof(uint32_t) > image_size)
		return -1;

#ifdef CONFIG_HOST_UNIX
	vtf_arena = (unsigned char *)mmap(NULL, VTF_ARENA_TOTAL_SIZE,
					  PROT_READ | PROT_WRITE,
					  MAP_PRIVATE | MAP_ANON, -1, 0);
	if (vtf_arena == MAP_FAILED) {
		vtf_arena = NULL;
		return -1;
	}
#elif defined(CONFIG_OFMEM)
	{
		void *p = NULL;
		if (ofmem_posix_memalign(&p, 4096, VTF_ARENA_TOTAL_SIZE) != 0 || !p)
			return -1;
		vtf_arena = (unsigned char *)p;
		memset(vtf_arena, 0, VTF_ARENA_TOTAL_SIZE);
	}
#else
	{
		void *p = NULL;
		if (heap_memalign(&p, 4096, VTF_ARENA_TOTAL_SIZE) != 0 || !p)
			return -1;
		vtf_arena = (unsigned char *)p;
		memset(vtf_arena, 0, VTF_ARENA_TOTAL_SIZE);
	}
#endif

	memcpy(vtf_arena + VTF_ARENA_CODE_OFF, img + hdr->code_off, hdr->code_size);
	memcpy(vtf_arena + VTF_ARENA_DATA_OFF, img + hdr->data_off, hdr->data_size);
	memcpy(vtf_arena + VTF_ARENA_META_OFF, img + hdr->meta_off, hdr->meta_size);

	relocs = (const uint32_t *)(img + hdr->reloc_off);
	for (uint32_t i = 0; i < hdr->reloc_count; i++) {
		uintptr_t *slot = (uintptr_t *)(vtf_arena + relocs[i]);
		*slot += (uintptr_t)vtf_arena;
	}

	/* Place runtime JIT region on the next 16 KiB page after AOT code, or
	 * right behind it if there is little memory */
#ifdef CONFIG_SMALL_FORTH
	jit_off = (hdr->code_size + 0x3fUL) & ~0x3fUL;
#else
	jit_off = (hdr->code_size + 0x3fffUL) & ~0x3fffUL;
#endif
	if (jit_off >= VTF_ARENA_DATA_OFF)
		return -1;

	vtf_icache_flush(vtf_arena + VTF_ARENA_CODE_OFF, hdr->code_size);
#ifdef CONFIG_HOST_UNIX
	if (mprotect(vtf_arena + VTF_ARENA_CODE_OFF, jit_off, PROT_READ | PROT_EXEC) != 0)
		return -1;
	if (mprotect(vtf_arena + jit_off, VTF_ARENA_DATA_OFF - jit_off, PROT_READ | PROT_EXEC) != 0)
		return -1;
#endif

	memset(&vtf_ctx, 0, sizeof(vtf_ctx));
	vtf_ctx.pie_base    = (uintptr_t)vtf_arena;
	vtf_ctx.sp0         = (uintptr_t)(vtf_arena + VTF_ARENA_STACK_OFF + VTF_SP0_OFFSET);
	vtf_ctx.rp0         = (uintptr_t)(vtf_arena + VTF_ARENA_STACK_OFF + VTF_RP0_OFFSET);
	vtf_ctx.dsp         = vtf_ctx.sp0;
	vtf_ctx.rsp         = vtf_ctx.rp0;
	vtf_ctx.tos         = 0;
#if defined(__powerpc64__) && (!defined(_CALL_ELF) || _CALL_ELF < 2)
	vtf_ctx.host_call_c = ((const uintptr_t *)(uintptr_t)vtf_host_call_c)[0];
#else
	vtf_ctx.host_call_c = (uintptr_t)vtf_host_call_c;
#endif
	vtf_ctx.host_ops    = (uintptr_t)&ob_host_ops;
	vtf_ctx.jit_start   = (uintptr_t)(vtf_arena + jit_off);
	vtf_ctx.jit_size    = VTF_ARENA_DATA_OFF - jit_off;

	*(uintptr_t *)(vtf_arena + hdr->ctx_slot_off) = (uintptr_t)&vtf_ctx;

#if defined(__powerpc64__) && (!defined(_CALL_ELF) || _CALL_ELF < 2)
	{
		static uintptr_t vtf_tramp_opd[3];
		register uintptr_t cur_r2 __asm__("r2");
		vtf_tramp_opd[0] = (uintptr_t)(vtf_arena + hdr->trampoline_off);
		vtf_tramp_opd[1] = cur_r2;
		vtf_tramp_opd[2] = 0;
		vtf_trampoline = (vtf_trampoline_fn)(void *)vtf_tramp_opd;
	}
#else
	vtf_trampoline = (vtf_trampoline_fn)(vtf_arena + hdr->trampoline_off);
#endif
	vtf_latest_ptr = (uintptr_t *)(vtf_arena + hdr->latest_off);
	vtf_ready = 1;

	/* Run OB-BOOT-INIT inside VTForth to wire system & JIT hooks */
	if (hdr->init_off)
		enterforth((xt_t)(uintptr_t)(vtf_arena + hdr->init_off));

	/* Tell the kernel where the regions of the arena end */
	vtf_set_variable("D-END", (uintptr_t)(vtf_arena + VTF_ARENA_META_OFF));
	vtf_set_variable("M-END", (uintptr_t)(vtf_arena + VTF_ARENA_STACK_OFF));
	vtf_set_variable("C-END", (uintptr_t)(vtf_arena + VTF_ARENA_DATA_OFF));
#ifdef CONFIG_SMALL_FORTH
	/* What --small does, for the words that this image compiles */
	PUSH(1);
	enterforth(findword("B-SET-SMALL"));
#endif

	/* Register architecture port I/O primitives used by pci.fs and table.fs */
	vtf_bind_builtin_cfunc("ioc@", ob_ioc_fetch);
	vtf_bind_builtin_cfunc("ioc!", ob_ioc_store);
	vtf_bind_builtin_cfunc("iow@", ob_iow_fetch);
	vtf_bind_builtin_cfunc("iow!", ob_iow_store);
	vtf_bind_builtin_cfunc("iol@", ob_iol_fetch);
	vtf_bind_builtin_cfunc("iol!", ob_iol_store);

	return 0;
}

void forth_init(void)
{
	/* Initialization happens during vtf_load_image(); kept for API compatibility. */
}

xt_t findword(const char *s1)
{
	uintptr_t slen;
	uintptr_t h;

	if (!vtf_ready || !vtf_latest_ptr || !s1)
		return 0;

	slen = strlen(s1);
	h = *vtf_latest_ptr;
	while (h) {
		const struct vtf_hdr *hdr = (const struct vtf_hdr *)h;
		if (!(hdr->flags & VTF_FLG_SMUDGE) && hdr->nameptr &&
		    name_ieq((const char *)hdr->nameptr, hdr->nlen, s1, slen))
			return (xt_t)hdr->xt;
		h = hdr->link;
	}
	return 0;
}

int enterforth(xt_t xt)
{
	if (!vtf_ready || !vtf_trampoline || !xt)
		return -1;

	vtf_sync_in();
	vtf_trampoline(&vtf_ctx, (uintptr_t)xt);
	vtf_sync_out();
	return 0;
}

/*
 * Run a word from a trap handler. The trap can have interrupted Forth code, whose
 * stack pointers are in registers that nobody has saved in vtf_ctx: use other
 * parts of the stacks. The arguments have the top of the stack last, the results
 * have it first. Returns the number of results.
 */
int enterforth_trap(xt_t xt, const ucell *args, int nargs, ucell *results,
		    int max_results)
{
	struct vtf_ctx saved = vtf_ctx;
	int count = dstackcnt, base = dstackbase, n;

	if (trap_level >= TRAP_LEVELS || count + nargs >= dstacksize)
		return 0;

	trap_level++;
	dstackbase = count;
	vtf_ctx.sp0 -= TRAP_STACK_SIZE;
	vtf_ctx.rp0 -= TRAP_STACK_SIZE;
	vtf_ctx.rsp = vtf_ctx.rp0;

	for (n = 0; n < nargs; n++)
		PUSH(args[n]);
	enterforth(xt);
	for (n = 0; n < max_results && dstackcnt > dstackbase; n++)
		results[n] = POP();

	vtf_ctx = saved;
	dstackbase = base;
	dstackcnt = count;
	trap_level--;
	return n;
}

int vtf_eval_buffer(const char *src, uintptr_t len)
{
	xt_t eval_xt, unknown;

	if (!vtf_ready || !src || !len)
		return -1;

	eval_xt = findword("OB-EVAL-BUFFER");
	if (!eval_xt)
		return -1;

	PUSH(pointer2cell(src));
	PUSH((ucell)len);
	if (enterforth(eval_xt) != 0)
		return -1;
	unknown = findword("UNKNOWN-WORDS");
	if (!unknown || enterforth(unknown) != 0)
		return -1;
	return *(uintptr_t *)cell2pointer(POP()) ? -1 : 0;
}

static int vtf_lz4_decompress(const unsigned char *src, uintptr_t src_len,
			      unsigned char *dst, uintptr_t dst_cap)
{
	const unsigned char *ip = src;
	const unsigned char *iend = src + src_len;
	unsigned char *op = dst;
	unsigned char *oend = dst + dst_cap;

	while (ip < iend) {
		unsigned int token = *ip++;
		uintptr_t lit_len = token >> 4;
		if (lit_len == 15) {
			unsigned int s;
			do {
				if (ip >= iend)
					return -1;
				s = *ip++;
				lit_len += s;
			} while (s == 255);
		}
		if (ip + lit_len > iend || op + lit_len > oend)
			return -1;
		memcpy(op, ip, (size_t)lit_len);
		ip += lit_len;
		op += lit_len;
		if (ip >= iend)
			break;
		if (ip + 2 > iend)
			return -1;
		uintptr_t offset = (uintptr_t)ip[0] | ((uintptr_t)ip[1] << 8);
		ip += 2;
		if (offset == 0 || offset > (uintptr_t)(op - dst))
			return -1;
		uintptr_t match_len = (token & 0x0f) + 4;
		if ((token & 0x0f) == 15) {
			unsigned int s;
			do {
				if (ip >= iend)
					return -1;
				s = *ip++;
				match_len += s;
			} while (s == 255);
		}
		if (op + match_len > oend)
			return -1;
		const unsigned char *ref = op - offset;
		while (match_len--)
			*op++ = *ref++;
	}
	return (op == oend) ? 0 : -1;
}

/* Unpack what gen-forth-bundle --compress has made. The caller frees it. */
unsigned char *vtfz_unpack(const unsigned char *raw, uintptr_t raw_len,
			   uintptr_t *size)
{
	unsigned char *data;
	uint32_t orig_len;

	if (raw_len < 8 || memcmp(raw, "VTFZ", 4) != 0)
		return NULL;
	orig_len = (uint32_t)raw[4] | ((uint32_t)raw[5] << 8) |
		   ((uint32_t)raw[6] << 16) | ((uint32_t)raw[7] << 24);
	data = malloc((size_t)orig_len);
	if (!data)
		return NULL;
	if (vtf_lz4_decompress(raw + 8, raw_len - 8, data, orig_len) != 0) {
		free(data);
		return NULL;
	}
	*size = orig_len;
	return data;
}

ucell load_dictionary(const char *data, ucell len)
{
	const unsigned char *raw = (const unsigned char *)data;
	uintptr_t raw_len = (uintptr_t)len;
	unsigned char *decomp = NULL;
	const struct vtf_image_header *hdr;

	if (!data || len < 8)
		return 0;

	if (raw[0] == 'V' && raw[1] == 'T' && raw[2] == 'F' && raw[3] == 'Z') {
		decomp = vtfz_unpack(raw, raw_len, &raw_len);
		if (!decomp)
			return 0;
		raw = decomp;
	}

	if (raw_len < sizeof(*hdr)) {
		if (decomp)
			free(decomp);
		return 0;
	}

	if (vtf_load_image(raw, raw_len) != 0) {
		if (decomp)
			free(decomp);
		return 0;
	}

	hdr = (const struct vtf_image_header *)raw;
	if (hdr->forth_off && hdr->forth_size &&
	    hdr->forth_off + hdr->forth_size <= raw_len) {
		if (vtf_eval_buffer((const char *)(raw + hdr->forth_off),
				    (uintptr_t)hdr->forth_size) != 0) {
			printk("The dictionary can not be used.\n");
			if (decomp)
				free(decomp);
			return 0;
		}
	}

	if (decomp)
		free(decomp);

	return (ucell)findword("initialize-of");
}

void vtf_dump_state(uintptr_t fault_addr, uintptr_t pc, uintptr_t lr)
{
	printk("vtf: arena=%p fault=0x%lx pc=0x%lx (off=0x%lx) lr=0x%lx (off=0x%lx)\n",
	       (void *)vtf_arena, (unsigned long)fault_addr,
	       (unsigned long)pc,
	       vtf_arena ? (unsigned long)(pc - (uintptr_t)vtf_arena) : 0UL,
	       (unsigned long)lr,
	       vtf_arena ? (unsigned long)(lr - (uintptr_t)vtf_arena) : 0UL);
	if (vtf_ready && vtf_latest_ptr) {
		uintptr_t h = *vtf_latest_ptr;
		while (h) {
			const struct vtf_hdr *hdr = (const struct vtf_hdr *)h;
			if (hdr->xt && pc >= hdr->xt && pc < hdr->xt + (hdr->clen ? hdr->clen : 64)) {
				printk("vtf: pc in word '%.*s' (xt=0x%lx clen=%lu)\n",
				       (int)hdr->nlen, (const char *)hdr->nameptr,
				       (unsigned long)hdr->xt, (unsigned long)hdr->clen);
				break;
			}
			h = hdr->link;
		}
		h = *vtf_latest_ptr;
		while (h) {
			const struct vtf_hdr *hdr = (const struct vtf_hdr *)h;
			if (hdr->xt && lr >= hdr->xt && lr < hdr->xt + (hdr->clen ? hdr->clen : 64)) {
				printk("vtf: lr in word '%.*s' (xt=0x%lx clen=%lu)\n",
				       (int)hdr->nlen, (const char *)hdr->nameptr,
				       (unsigned long)hdr->xt, (unsigned long)hdr->clen);
				break;
			}
			h = hdr->link;
		}
	}
}

#if defined(DEBUG_DSTACK) || defined(FCOMPILER)
void printdstack(void)
{
	int i;
	for (i = 1; i <= dstackcnt; i++)
		printk(FMT_cellx " ", dstack[i]);
	printk("\n");
}
#endif

#if defined(DEBUG_RSTACK) || defined(FCOMPILER)
void printrstack(void)
{
	int i;
	for (i = 1; i <= rstackcnt; i++)
		printk(FMT_cellx " ", rstack[i]);
	printk("\n");
}
#endif
