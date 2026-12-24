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

/* Position in the structure block. fdt_next() describes the token it read. */
struct fdt_iter {
	const u8 *base;
	u32 totalsize, off_strings;
	u32 pos;
	int depth;		/* 1 in the root node */
	const char *name;	/* of the node or property */
	const u8 *val;		/* of the property */
	u32 len;
};

/* Return the string at an offset, or NULL if it does not end inside the DTB */
static const char *get_string(const struct fdt_iter *it, u32 offs)
{
	u32 i;

	for (i = offs; i < it->totalsize; i++)
		if (!it->base[i])
			return (const char *)(it->base + offs);
	return NULL;
}

static int fdt_start(struct fdt_iter *it, const void *dtb)
{
	if (!fdt_valid(dtb))
		return 0;
	memset(it, 0, sizeof(*it));
	it->base = dtb;
	it->totalsize = fdt_size(dtb);
	it->pos = be32_load(it->base + 8);
	it->off_strings = be32_load(it->base + 12);
	return it->totalsize >= 40 && it->pos < it->totalsize &&
	       it->off_strings < it->totalsize;
}

/* Returns FDT_BEGIN_NODE, FDT_END_NODE or FDT_PROP, and FDT_END at the end or
 * if the DTB is damaged */
static u32 fdt_next(struct fdt_iter *it)
{
	u32 tok, offs;

	do {
		if (it->pos + 4 > it->totalsize)
			return FDT_END;
		tok = be32_load(it->base + it->pos);
		it->pos += 4;
	} while (tok == FDT_NOP);

	switch (tok) {
	case FDT_BEGIN_NODE:
		it->name = get_string(it, it->pos);
		if (!it->name)
			return FDT_END;
		it->depth++;
		it->pos = (it->pos + (u32)strlen(it->name) + 1 + 3) & ~3U;
		return tok;
	case FDT_END_NODE:
		it->depth--;
		return tok;
	case FDT_PROP:
		if (it->pos + 8 > it->totalsize)
			return FDT_END;
		it->len = be32_load(it->base + it->pos);
		offs = be32_load(it->base + it->pos + 4);
		if (offs >= it->totalsize - it->off_strings)
			return FDT_END;
		it->name = get_string(it, it->off_strings + offs);
		it->pos += 8;
		it->val = it->base + it->pos;
		if (!it->name || it->len > it->totalsize - it->pos)
			return FDT_END;
		it->pos = (it->pos + it->len + 3) & ~3U;
		return tok;
	default:
		return FDT_END;
	}
}

/* Look for a string in a list of strings */
static int has_string(const u8 *list, u32 len, const char *want)
{
	u32 i, size = strlen(want) + 1;

	for (i = 0; i + size <= len; i++)
		if ((!i || !list[i - 1]) && !memcmp(list + i, want, size))
			return 1;
	return 0;
}

/* Get a property of the first node that is compatible with compat */
const void *fdt_get_prop(const void *dtb, const char *compat, const char *prop,
			 u32 *len)
{
	struct fdt_iter it, node;
	u32 tok;

	if (!fdt_start(&it, dtb))
		return NULL;
	node = it;
	while ((tok = fdt_next(&it)) != FDT_END) {
		if (tok == FDT_BEGIN_NODE)
			node = it;
		if (tok != FDT_PROP || strcmp(it.name, "compatible") ||
		    !has_string(it.val, it.len, compat))
			continue;
		/* Properties come before the nodes below */
		while (fdt_next(&node) == FDT_PROP) {
			if (!strcmp(node.name, prop)) {
				*len = node.len;
				return node.val;
			}
		}
		return NULL;
	}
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
	struct fdt_iter it;
	/* #address-cells and #size-cells of the root and /reserved-memory */
	u32 acells[2] = { 2, 2 }, scells[2] = { 1, 1 };
	enum { OTHER, MEMORY, RESERVED } node = OTHER;
	u32 pos, tok;

	if (!fdt_start(&it, dtb))
		return;

	for (pos = be32_load(it.base + 16); pos <= it.totalsize - 16; pos += 16) {
		u64 size = read_cells(it.base + pos + 8, 2);

		if (!size)
			break;
		memmap_add(info, read_cells(it.base + pos, 2), size,
			   MEMRANGE_RESERVED);
	}

	while ((tok = fdt_next(&it)) != FDT_END) {
		if (tok == FDT_BEGIN_NODE && it.depth == 2)
			node = is_node(it.name, "memory") ? MEMORY :
			       is_node(it.name, "reserved-memory") ?
			       RESERVED : OTHER;
		if (tok != FDT_PROP)
			continue;

		if (it.depth == 1 || (it.depth == 2 && node == RESERVED)) {
			if (it.len == 4 && !strcmp(it.name, "#address-cells"))
				acells[it.depth - 1] = be32_load(it.val);
			if (it.len == 4 && !strcmp(it.name, "#size-cells"))
				scells[it.depth - 1] = be32_load(it.val);
		} else if (!strcmp(it.name, "reg")) {
			if (it.depth == 2 && node == MEMORY)
				add_reg(info, it.val, it.len, acells[0],
					scells[0], MEMRANGE_RAM);
			if (it.depth == 3 && node == RESERVED)
				add_reg(info, it.val, it.len, acells[1],
					scells[1], MEMRANGE_RESERVED);
		}
	}
}
