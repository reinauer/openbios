/*
 * Minimal flattened device tree (DTB) reader
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "kernel/stack.h"
#include "libc/string.h"
#include "libopenbios/bindings.h"
#include "libopenbios/fdt.h"
#include "libopenbios/sys_info.h"

#define FDT_MAGIC            0xd00dfeedU
#define FDT_BEGIN_NODE       1U
#define FDT_END_NODE         2U
#define FDT_PROP             3U
#define FDT_NOP              4U
#define FDT_END              9U

static u32 be32_load(const u8 *p)
{
	return ((u32)p[0] << 24) | ((u32)p[1] << 16) |
	       ((u32)p[2] << 8)  | (u32)p[3];
}

int fdt_valid(const void *dtb)
{
	return dtb && be32_load(dtb) == FDT_MAGIC;
}

/* Size of the first /memory range, or 0 if there is none.
 * Expects two address and two size cells, as QEMU generates. */
u64 fdt_ram_size(const void *dtb)
{
	const u8 *base = (const u8 *)dtb;
	u32 totalsize, off_struct, off_strings, pos;
	int depth = 0, in_memory = 0;

	if (!fdt_valid(dtb))
		return 0;

	totalsize   = be32_load(base + 4);
	off_struct  = be32_load(base + 8);
	off_strings = be32_load(base + 12);
	if (totalsize < 40 || off_struct >= totalsize || off_strings >= totalsize)
		return 0;

	pos = off_struct;
	while (pos + 4 <= totalsize) {
		u32 tok = be32_load(base + pos);
		pos += 4;
		if (tok == FDT_BEGIN_NODE) {
			const char *name = (const char *)(base + pos);
			size_t nlen = strlen(name);
			depth++;
			if (depth == 2 && strncmp(name, "memory", 6) == 0 &&
			    (name[6] == '\0' || name[6] == '@'))
				in_memory = 1;
			pos = (pos + (u32)nlen + 1 + 3) & ~3U;
		} else if (tok == FDT_END_NODE) {
			if (depth == 2)
				in_memory = 0;
			depth--;
		} else if (tok == FDT_PROP) {
			u32 len, nameoff;
			const char *pname;
			if (pos + 8 > totalsize)
				break;
			len     = be32_load(base + pos);
			nameoff = be32_load(base + pos + 4);
			pos += 8;
			if (pos + len > totalsize)
				break;
			pname = (const char *)(base + off_strings + nameoff);
			if (in_memory && strcmp(pname, "reg") == 0 && len >= 16) {
				u64 sz_hi = be32_load(base + pos + 8);
				u64 sz_lo = be32_load(base + pos + 12);
				u64 sz = (sz_hi << 32) | sz_lo;
				if (sz)
					return sz;
			}
			pos = (pos + len + 3) & ~3U;
		} else if (tok == FDT_NOP) {
			continue;
		} else if (tok == FDT_END) {
			break;
		} else {
			break;
		}
	}
	return 0;
}

/* ( -- ram-lo ram-hi ) RAM size from the boot DTB, 0 0 if unknown */
static void forth_fdt_ram_size(void)
{
	u64 size = fdt_ram_size((const void *)(uintptr_t)sys_info.boot_arg);

	PUSH((ucell)(size & 0xffffffffULL));
	PUSH((ucell)(size >> 32));
}

void fdt_bind_forth(void)
{
	bind_func("(fdt-ram-size)", forth_fdt_ram_size);
}
