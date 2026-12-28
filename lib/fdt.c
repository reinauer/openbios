/*
 * Minimal flattened device tree (DTB) support
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libc/stdlib.h"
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

/* Node properties precede child nodes. Leave the caller's cursor intact. */
static const void *node_prop(struct fdt_iter node, const char *name, u32 *len)
{
	while (fdt_next(&node) == FDT_PROP) {
		if (!strcmp(node.name, name)) {
			*len = node.len;
			return node.val;
		}
	}
	return NULL;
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
		return node_prop(node, prop, len);
	}
	return NULL;
}

/* Get a property of the node that has this phandle */
const void *fdt_get_phandle_prop(const void *dtb, u32 phandle, const char *prop,
				 u32 *len)
{
	struct fdt_iter it;
	const u8 *val;
	u32 tok, size;

	if (!fdt_start(&it, dtb))
		return NULL;
	while ((tok = fdt_next(&it)) != FDT_END) {
		if (tok != FDT_BEGIN_NODE)
			continue;
		val = node_prop(it, "phandle", &size);
		if (val && size == 4 && be32_load(val) == phandle)
			return node_prop(it, prop, len);
	}
	return NULL;
}

static int is_node(const char *name, const char *want)
{
	size_t len = strlen(want);

	return !strncmp(name, want, len) &&
	       (name[len] == '\0' || name[len] == '@');
}

/* Match a direct child of /cpus by reg, irrespective of node order. */
const void *fdt_get_cpu_prop(const void *dtb, u64 id, const char *prop, u32 *len)
{
	struct fdt_iter it;
	const u8 *reg;
	u32 tok, size;
	int in_cpus = 0;

	if (!fdt_start(&it, dtb))
		return NULL;
	while ((tok = fdt_next(&it)) != FDT_END) {
		if (tok != FDT_BEGIN_NODE)
			continue;
		if (it.depth == 2)
			in_cpus = !strcmp(it.name, "cpus");
		if (!in_cpus || it.depth != 3 || !is_node(it.name, "cpu"))
			continue;
		reg = node_prop(it, "reg", &size);
		if (reg && (size == 4 || size == 8) && read_cells(reg, size / 4) == id)
			return node_prop(it, prop, len);
	}
	return NULL;
}

static u8 *put32(u8 *p, u32 val)
{
	*p++ = val >> 24;
	*p++ = val >> 16;
	*p++ = val >> 8;
	*p++ = val;
	return p;
}

/* Put a string and fill it up to 4 bytes */
static u8 *put_string(u8 *p, const char *s)
{
	u32 len = strlen(s) + 1, size = (len + 3) & ~3U;

	memset(p, 0, size);
	memcpy(p, s, len);
	return p + size;
}

static u8 *put_prop(u8 *p, u32 name, const char *val)
{
	p = put32(p, FDT_PROP);
	p = put32(p, strlen(val) + 1);
	p = put32(p, name);
	return put_string(p, val);
}

/*
 * Copy a DTB and add a /psci node, which is also how to start the CPUs. The
 * copy is as short as possible. Returns NULL if there is no memory for it.
 */
void *fdt_add_psci(const void *dtb, const char *method)
{
	/* The new property names go to the end of the strings */
	static const char names[] = "compatible\0method\0enable-method";
	enum { COMPATIBLE = 0, METHOD = 11, ENABLE_METHOD = 18 };
	struct fdt_iter it;
	u32 rsv, rsv_size, start, prev, strings_size, tok, n_nodes = 0;
	int in_cpus = 0;
	u8 *out, *p, *structs;

	if (!fdt_start(&it, dtb))
		return NULL;
	start = it.pos;
	strings_size = be32_load(it.base + 32);
	if (strings_size > it.totalsize - it.off_strings)
		return NULL;
	rsv = be32_load(it.base + 16);
	for (rsv_size = 16; ; rsv_size += 16) {
		if (rsv > it.totalsize || rsv_size > it.totalsize - rsv)
			return NULL;
		if (!read_cells(it.base + rsv + rsv_size - 16, 2) &&
		    !read_cells(it.base + rsv + rsv_size - 8, 2))
			break;
	}
	while ((tok = fdt_next(&it)) != FDT_END)
		if (tok == FDT_BEGIN_NODE)
			n_nodes++;
	if (it.depth)
		return NULL;

	/* Each node may get one property, and there is one new node */
	out = malloc(40 + rsv_size + (it.pos - start) + n_nodes * 20 + 100 +
		     strings_size + sizeof(names));
	if (!out)
		return NULL;
	memcpy(out, it.base, 40);
	memcpy(out + 40, it.base + rsv, rsv_size);
	structs = p = out + 40 + rsv_size;

	fdt_start(&it, dtb);
	prev = start;
	while ((tok = fdt_next(&it)) != FDT_END) {
		if (tok == FDT_END_NODE && it.depth == 0) {
			p = put32(p, FDT_BEGIN_NODE);
			p = put_string(p, "psci");
			p = put_prop(p, strings_size + COMPATIBLE,
				     "arm,psci-1.0");
			p = put_prop(p, strings_size + METHOD, method);
			p = put32(p, FDT_END_NODE);
		}
		memcpy(p, it.base + prev, it.pos - prev);
		p += it.pos - prev;
		prev = it.pos;
		if (tok != FDT_BEGIN_NODE)
			continue;
		if (it.depth == 2)
			in_cpus = !strcmp(it.name, "cpus");
		if (in_cpus && it.depth == 3 && is_node(it.name, "cpu"))
			p = put_prop(p, strings_size + ENABLE_METHOD, "psci");
	}
	p = put32(p, FDT_END);

	put32(out + 8, structs - out);
	put32(out + 12, p - out);
	put32(out + 16, 40);
	put32(out + 32, strings_size + sizeof(names));
	put32(out + 36, p - structs);
	memcpy(p, it.base + it.off_strings, strings_size);
	p += strings_size;
	memcpy(p, names, sizeof(names));
	put32(out + 4, p + sizeof(names) - out);
	return out;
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
