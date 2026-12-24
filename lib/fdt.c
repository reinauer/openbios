/*
 * Minimal flattened device tree (DTB) reader
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libc/string.h"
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

u32 fdt_size(const void *dtb)
{
	return be32_load((const u8 *)dtb + 4);
}

/* Read a number of 1 or 2 cells; wider ones keep the low 64 bits */
static u64 read_cells(const u8 *p, u32 cells)
{
	u64 v = 0;

	while (cells--) {
		v = (v << 32) | be32_load(p);
		p += 4;
	}
	return v;
}

static void add_reg(struct sys_info *info, const u8 *reg, u32 len,
		    u32 acells, u32 scells, enum memrange_type type)
{
	u32 entry = (acells + scells) * 4;

	if (acells < 1 || acells > 4 || scells < 1 || scells > 4)
		return;
	for (; len >= entry; len -= entry, reg += entry)
		memmap_add(info, read_cells(reg, acells),
			   read_cells(reg + acells * 4, scells), type);
}

/* Return the string at an offset, or NULL if it does not end inside the DTB */
static const char *get_string(const u8 *base, u32 totalsize, u32 offs)
{
	u32 i;

	for (i = offs; i < totalsize; i++)
		if (!base[i])
			return (const char *)(base + offs);
	return NULL;
}

static int is_node(const char *name, const char *want)
{
	size_t len = strlen(want);

	return !strncmp(name, want, len) &&
	       (name[len] == '\0' || name[len] == '@');
}

/*
 * Add all /memory ranges as RAM, and the memory reservation block and the
 * fixed ranges below /reserved-memory as reserved.
 */
void fdt_collect_memmap(const void *dtb, struct sys_info *info)
{
	const u8 *base = (const u8 *)dtb;
	u32 totalsize, off_struct, off_strings, pos;
	/* #address-cells and #size-cells of the root and /reserved-memory */
	u32 acells[2] = { 2, 2 }, scells[2] = { 1, 1 };
	enum { OTHER, MEMORY, RESERVED } node = OTHER;
	int depth = 0;

	if (!fdt_valid(dtb))
		return;

	totalsize   = fdt_size(dtb);
	off_struct  = be32_load(base + 8);
	off_strings = be32_load(base + 12);
	if (totalsize < 40 || off_struct >= totalsize || off_strings >= totalsize)
		return;

	for (pos = be32_load(base + 16); pos <= totalsize - 16; pos += 16) {
		u64 size = read_cells(base + pos + 8, 2);

		if (!size)
			break;
		memmap_add(info, read_cells(base + pos, 2), size,
			   MEMRANGE_RESERVED);
	}

	pos = off_struct;
	while (pos + 4 <= totalsize) {
		u32 tok = be32_load(base + pos);

		pos += 4;
		if (tok == FDT_BEGIN_NODE) {
			const char *name = get_string(base, totalsize, pos);

			if (!name)
				break;
			depth++;
			if (depth == 2)
				node = is_node(name, "memory") ? MEMORY :
				       is_node(name, "reserved-memory") ?
				       RESERVED : OTHER;
			pos = (pos + (u32)strlen(name) + 1 + 3) & ~3U;
		} else if (tok == FDT_END_NODE) {
			depth--;
		} else if (tok == FDT_PROP) {
			const char *name;
			const u8 *val;
			u32 len, offs;

			if (pos + 8 > totalsize)
				break;
			len  = be32_load(base + pos);
			offs = be32_load(base + pos + 4);
			if (offs >= totalsize - off_strings)
				break;
			name = get_string(base, totalsize, off_strings + offs);
			pos += 8;
			val = base + pos;
			if (!name || len > totalsize - pos)
				break;
			pos = (pos + len + 3) & ~3U;

			if (depth == 1 || (depth == 2 && node == RESERVED)) {
				if (len == 4 && !strcmp(name, "#address-cells"))
					acells[depth - 1] = be32_load(val);
				if (len == 4 && !strcmp(name, "#size-cells"))
					scells[depth - 1] = be32_load(val);
			} else if (!strcmp(name, "reg")) {
				if (depth == 2 && node == MEMORY)
					add_reg(info, val, len, acells[0],
						scells[0], MEMRANGE_RAM);
				if (depth == 3 && node == RESERVED)
					add_reg(info, val, len, acells[1],
						scells[1], MEMRANGE_RESERVED);
			}
		} else if (tok != FDT_NOP) {
			break;
		}
	}
}
