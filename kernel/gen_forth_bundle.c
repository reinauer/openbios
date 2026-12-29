/*
 * gen_forth_bundle.c - Bundle OpenBIOS Forth sources, pack VTF1 images,
 * and emit optional LZ4-compressed (VTFZ) C byte arrays.
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include <ctype.h>
#include <errno.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/stat.h>

#define VTF_MAGIC 0x56544631U

typedef struct {
	unsigned char *data;
	size_t len;
	size_t cap;
} buf_t;

typedef struct {
	char **items;
	size_t len;
	size_t cap;
} strlist_t;

static void die(const char *msg)
{
	fprintf(stderr, "gen-forth-bundle: %s\n", msg);
	exit(1);
}

static void buf_reserve(buf_t *b, size_t extra)
{
	if (b->len + extra <= b->cap)
		return;
	size_t ncap = b->cap ? b->cap * 2 : 65536;
	while (ncap < b->len + extra)
		ncap *= 2;
	unsigned char *p = (unsigned char *)realloc(b->data, ncap);
	if (!p)
		die("out of memory");
	b->data = p;
	b->cap = ncap;
}

static void buf_append(buf_t *b, const void *src, size_t n)
{
	if (!n)
		return;
	buf_reserve(b, n);
	memcpy(b->data + b->len, src, n);
	b->len += n;
}

static void buf_push(buf_t *b, unsigned char c)
{
	buf_reserve(b, 1);
	b->data[b->len++] = c;
}

static void strlist_add_unique(strlist_t *l, const char *s)
{
	for (size_t i = 0; i < l->len; i++) {
		if (strcmp(l->items[i], s) == 0)
			return;
	}
	if (l->len == l->cap) {
		size_t ncap = l->cap ? l->cap * 2 : 64;
		char **p = (char **)realloc(l->items, ncap * sizeof(char *));
		if (!p)
			die("out of memory");
		l->items = p;
		l->cap = ncap;
	}
	size_t n = strlen(s) + 1;
	char *dup = (char *)malloc(n);
	if (!dup)
		die("out of memory");
	memcpy(dup, s, n);
	l->items[l->len++] = dup;
}

static int file_exists(const char *path)
{
	struct stat st;
	return stat(path, &st) == 0 && S_ISREG(st.st_mode);
}

static void read_entire_file(const char *path, buf_t *out)
{
	FILE *f = fopen(path, "rb");
	if (!f) {
		fprintf(stderr, "gen-forth-bundle: cannot open %s: %s\n",
			path, strerror(errno));
		exit(1);
	}
	unsigned char tmp[16384];
	size_t n;
	while ((n = fread(tmp, 1, sizeof(tmp), f)) > 0)
		buf_append(out, tmp, n);
	if (ferror(f))
		die("read error");
	fclose(f);
}

static void find_file(const char *name, const strlist_t *incdirs,
		      const char *curdir, char *out, size_t outsz)
{
	if (name[0] == '/') {
		if (file_exists(name)) {
			snprintf(out, outsz, "%s", name);
			return;
		}
	} else {
		if (curdir && curdir[0]) {
			snprintf(out, outsz, "%s/%s", curdir, name);
			if (file_exists(out))
				return;
		}
		for (size_t i = 0; i < incdirs->len; i++) {
			snprintf(out, outsz, "%s/%s", incdirs->items[i], name);
			if (file_exists(out))
				return;
		}
	}
	fprintf(stderr, "gen-forth-bundle: include file not found: %s\n", name);
	exit(1);
}

static int parse_include_line(const char *line, size_t len,
			      char *fname, size_t fnsz)
{
	size_t i = 0;
	while (i < len && (line[i] == ' ' || line[i] == '\t'))
		i++;
	if (i + 7 > len)
		return 0;
	const char *kw = "include";
	for (size_t k = 0; k < 7; k++) {
		if (tolower((unsigned char)line[i + k]) != kw[k])
			return 0;
	}
	i += 7;
	if (i >= len || (line[i] != ' ' && line[i] != '\t'))
		return 0;
	while (i < len && (line[i] == ' ' || line[i] == '\t'))
		i++;
	size_t start = i;
	while (i < len && !isspace((unsigned char)line[i]))
		i++;
	size_t flen = i - start;
	if (flen == 0 || flen >= fnsz)
		return 0;
	while (i < len && (line[i] == ' ' || line[i] == '\t' ||
			   line[i] == '\r' || line[i] == '\n'))
		i++;
	if (i < len && line[i] != '\\')
		return 0;
	memcpy(fname, line + start, flen);
	fname[flen] = '\0';
	return 1;
}

static void expand_file(const char *path, const strlist_t *incdirs,
			strlist_t *deps, buf_t *out)
{
	strlist_add_unique(deps, path);

	char curdir[4096];
	const char *slash = strrchr(path, '/');
	if (slash) {
		size_t dlen = (size_t)(slash - path);
		if (dlen >= sizeof(curdir))
			dlen = sizeof(curdir) - 1;
		memcpy(curdir, path, dlen);
		curdir[dlen] = '\0';
	} else {
		curdir[0] = '\0';
	}

	buf_t raw = {0};
	read_entire_file(path, &raw);

	size_t pos = 0;
	while (pos < raw.len) {
		size_t eol = pos;
		while (eol < raw.len && raw.data[eol] != '\n')
			eol++;
		size_t line_len = (eol < raw.len) ? (eol - pos + 1) : (eol - pos);
		char incname[1024];
		if (parse_include_line((const char *)(raw.data + pos), line_len,
				       incname, sizeof(incname))) {
			char resolved[4096];
			find_file(incname, incdirs, curdir, resolved, sizeof(resolved));
			expand_file(resolved, incdirs, deps, out);
		} else {
			/* Strip leading indentation, blank lines, and pure backslash-comment lines */
			const unsigned char *lp = raw.data + pos;
			size_t s = 0;
			while (s < line_len && (lp[s] == ' ' || lp[s] == '\t'))
				s++;
			if (s < line_len && lp[s] != '\n' && lp[s] != '\r' &&
			    !(lp[s] == '\\' && (s + 1 >= line_len ||
						lp[s + 1] == ' ' || lp[s + 1] == '\t' ||
						lp[s + 1] == '\r' || lp[s + 1] == '\n'))) {
				buf_append(out, lp + s, line_len - s);
			}
		}
		pos += line_len;
	}
	if (out->len > 0 && out->data[out->len - 1] != '\n')
		buf_push(out, '\n');

	free(raw.data);
}

static uint32_t rd_le32(const unsigned char *p)
{
	return (uint32_t)p[0] | ((uint32_t)p[1] << 8) |
	       ((uint32_t)p[2] << 16) | ((uint32_t)p[3] << 24);
}

static uint32_t rd_be32(const unsigned char *p)
{
	return ((uint32_t)p[0] << 24) | ((uint32_t)p[1] << 16) |
	       ((uint32_t)p[2] << 8) | (uint32_t)p[3];
}

static void wr_le32(unsigned char *p, uint32_t v)
{
	p[0] = (unsigned char)(v & 0xff);
	p[1] = (unsigned char)((v >> 8) & 0xff);
	p[2] = (unsigned char)((v >> 16) & 0xff);
	p[3] = (unsigned char)((v >> 24) & 0xff);
}

static void wr_be32(unsigned char *p, uint32_t v)
{
	p[0] = (unsigned char)((v >> 24) & 0xff);
	p[1] = (unsigned char)((v >> 16) & 0xff);
	p[2] = (unsigned char)((v >> 8) & 0xff);
	p[3] = (unsigned char)(v & 0xff);
}

static void pack_vtf(const char *vtf_path, const buf_t *forth, buf_t *out)
{
	read_entire_file(vtf_path, out);
	if (out->len < 80)
		die("truncated VTF1 image");

	int be;
	if (rd_le32(out->data) == VTF_MAGIC)
		be = 0;
	else if (rd_be32(out->data) == VTF_MAGIC)
		be = 1;
	else
		die("invalid VTF1 magic");

	while (out->len & 3)
		buf_push(out, 0);

	uint32_t forth_off = (uint32_t)out->len;
	uint32_t forth_len = (uint32_t)forth->len;
	buf_append(out, forth->data, forth->len);
	buf_push(out, 0);

	if (be) {
		wr_be32(out->data + 64, forth_off);
		wr_be32(out->data + 68, forth_len);
	} else {
		wr_le32(out->data + 64, forth_off);
		wr_le32(out->data + 68, forth_len);
	}
}

static inline uint32_t lz4_hash4(const unsigned char *p)
{
	uint32_t v = rd_le32(p);
	return (v * 2654435761U) >> 17; /* 15-bit hash (32768 buckets) */
}

static void lz4_emit_len(buf_t *out, size_t rem)
{
	while (rem >= 255) {
		buf_push(out, 255);
		rem -= 255;
	}
	buf_push(out, (unsigned char)rem);
}

#define LZ4_HASH_SIZE 32768
#define LZ4_CHAIN_LEN 256

static void vtfz_compress(const buf_t *src, buf_t *out)
{
	const unsigned char *in = src->data;
	size_t n = src->len;
	unsigned char hdr[8];

	hdr[0] = 'V';
	hdr[1] = 'T';
	hdr[2] = 'F';
	hdr[3] = 'Z';
	wr_le32(hdr + 4, (uint32_t)n);
	buf_append(out, hdr, 8);

	if (n == 0)
		return;

	uint32_t *head = (uint32_t *)malloc(LZ4_HASH_SIZE * sizeof(uint32_t));
	uint32_t *prev = (uint32_t *)malloc(n * sizeof(uint32_t));
	uint32_t *match_len = (uint32_t *)calloc(n, sizeof(uint32_t));
	uint32_t *match_ref = (uint32_t *)malloc(n * sizeof(uint32_t));
	uint32_t *cost = (uint32_t *)malloc((n + 1) * sizeof(uint32_t));
	if (!head || !prev || !match_len || !match_ref || !cost)
		die("out of memory");
	memset(head, 0xff, LZ4_HASH_SIZE * sizeof(uint32_t));

	size_t mflimit = (n > 12) ? (n - 12) : 0;
	size_t limit = (n > 5) ? (n - 5) : 0;

	/* The longest match at each position */
	for (size_t pos = 0; pos < mflimit; pos++) {
		uint32_t h = lz4_hash4(in + pos);
		uint32_t ref = head[h];
		prev[pos] = ref;
		head[h] = (uint32_t)pos;

		size_t best_ml = 3;
		for (int steps = 0; ref != 0xffffffffU && steps < LZ4_CHAIN_LEN; steps++) {
			if (pos - ref > 65535)
				break;
			if (in[ref + best_ml] == in[pos + best_ml] &&
			    memcmp(in + ref, in + pos, 4) == 0) {
				size_t ml = 4;
				while (pos + ml < limit && in[ref + ml] == in[pos + ml])
					ml++;
				if (ml > best_ml) {
					best_ml = ml;
					match_len[pos] = (uint32_t)ml;
					match_ref[pos] = ref;
					if (pos + ml == limit)
						break;
				}
			}
			ref = prev[ref];
		}
	}

	/* From the end, the way to the end that takes the fewest bytes. It can
	 * be better to use only a part of a match. */
	cost[n] = 0;
	for (size_t pos = n; pos-- > 0; ) {
		uint32_t best = cost[pos + 1] + 1;
		uint32_t best_ml = 0;

		for (uint32_t ml = 4; ml <= match_len[pos]; ml++) {
			uint32_t c = cost[pos + ml] + 3 +
				(ml >= 19 ? 1 + (ml - 19) / 255 : 0);
			if (c <= best) {
				best = c;
				best_ml = ml;
			}
		}
		cost[pos] = best;
		match_len[pos] = best_ml;
	}

	size_t anchor = 0;
	size_t pos = 0;
	while (pos < n) {
		if (!match_len[pos]) {
			pos++;
			continue;
		}

		size_t lit_len = pos - anchor;
		size_t ml_code = match_len[pos] - 4;
		unsigned char token =
			(unsigned char)(((lit_len >= 15 ? 15 : lit_len) << 4) |
					(ml_code >= 15 ? 15 : ml_code));
		buf_push(out, token);
		if (lit_len >= 15)
			lz4_emit_len(out, lit_len - 15);
		buf_append(out, in + anchor, lit_len);

		uint32_t offset = (uint32_t)(pos - match_ref[pos]);
		buf_push(out, (unsigned char)(offset & 0xff));
		buf_push(out, (unsigned char)((offset >> 8) & 0xff));

		if (ml_code >= 15)
			lz4_emit_len(out, ml_code - 15);

		pos += match_len[pos];
		anchor = pos;
	}

	size_t lit_len = n - anchor;
	unsigned char token = (unsigned char)((lit_len >= 15 ? 15 : lit_len) << 4);
	buf_push(out, token);
	if (lit_len >= 15)
		lz4_emit_len(out, lit_len - 15);
	buf_append(out, in + anchor, lit_len);

	free(head);
	free(prev);
	free(match_len);
	free(match_ref);
	free(cost);
}

static void write_c_array(const char *path, const char *symbol, const buf_t *b)
{
	FILE *f = fopen(path, "w");
	if (!f) {
		fprintf(stderr, "gen-forth-bundle: cannot write %s: %s\n",
			path, strerror(errno));
		exit(1);
	}
	fprintf(f, "/* Auto-generated by gen-forth-bundle */\n");
	fprintf(f, "static const unsigned char %s[] = {\n", symbol);
	for (size_t i = 0; i < b->len; i += 16) {
		fprintf(f, "  ");
		size_t end = (i + 16 < b->len) ? (i + 16) : b->len;
		for (size_t j = i; j < end; j++) {
			fprintf(f, "0x%02x%s", b->data[j],
				(j + 1 < end) ? ", " : ",");
		}
		fprintf(f, "\n");
	}
	fprintf(f, "};\n");
	fprintf(f, "static const unsigned long %s_len = %luUL;\n",
		symbol, (unsigned long)b->len);
	fclose(f);
}

static void write_raw_file(const char *path, const buf_t *b)
{
	FILE *f = fopen(path, "wb");
	if (!f) {
		fprintf(stderr, "gen-forth-bundle: cannot write %s: %s\n",
			path, strerror(errno));
		exit(1);
	}
	if (b->len && fwrite(b->data, 1, b->len, f) != b->len)
		die("write error");
	fclose(f);
}

int main(int argc, char **argv)
{
	strlist_t incdirs = {0};
	strlist_t files = {0};
	strlist_t deps = {0};
	const char *output = NULL;
	const char *depfile = NULL;
	const char *pack_path = NULL;
	const char *bin_to_c = NULL;
	const char *c_sym = NULL;
	int compress = 0;

	for (int i = 1; i < argc; i++) {
		const char *a = argv[i];
		if (strncmp(a, "-I", 2) == 0) {
			const char *d = a[2] ? (a + 2) : (i + 1 < argc ? argv[++i] : NULL);
			if (!d)
				die("missing argument to -I");
			strlist_add_unique(&incdirs, d);
		} else if (strcmp(a, "-o") == 0 && i + 1 < argc) {
			output = argv[++i];
		} else if (strcmp(a, "-d") == 0 && i + 1 < argc) {
			depfile = argv[++i];
		} else if (strcmp(a, "--pack-vtf") == 0 && i + 1 < argc) {
			pack_path = argv[++i];
		} else if (strcmp(a, "--bin-to-c") == 0 && i + 1 < argc) {
			bin_to_c = argv[++i];
		} else if (strcmp(a, "--c-array") == 0 && i + 1 < argc) {
			c_sym = argv[++i];
		} else if (strcmp(a, "--compress") == 0) {
			compress = 1;
		} else if (a[0] == '-') {
			fprintf(stderr, "gen-forth-bundle: unknown option %s\n", a);
			return 1;
		} else {
			strlist_add_unique(&files, a);
		}
	}

	if (!output || files.len == 0)
		die("usage: gen-forth-bundle [-I dir] [-d dep] [--pack-vtf vtf] [--bin-to-c sym] [--compress] -o out files...");

	buf_t data = {0};
	if (bin_to_c) {
		strlist_add_unique(&deps, files.items[0]);
		read_entire_file(files.items[0], &data);
		c_sym = bin_to_c;
	} else {
		buf_t forth = {0};
		for (size_t i = 0; i < files.len; i++) {
			char resolved[4096];
			find_file(files.items[i], &incdirs, NULL, resolved, sizeof(resolved));
			expand_file(resolved, &incdirs, &deps, &forth);
		}
		if (pack_path) {
			strlist_add_unique(&deps, pack_path);
			pack_vtf(pack_path, &forth, &data);
			free(forth.data);
		} else {
			data = forth;
		}
	}

	if (compress) {
		buf_t comp = {0};
		vtfz_compress(&data, &comp);
		free(data.data);
		data = comp;
	}

	if (c_sym)
		write_c_array(output, c_sym, &data);
	else
		write_raw_file(output, &data);

	if (depfile) {
		FILE *f = fopen(depfile, "w");
		if (!f)
			die("cannot write depfile");
		fprintf(f, "%s:", output);
		for (size_t i = 0; i < deps.len; i++)
			fprintf(f, " %s", deps.items[i]);
		fprintf(f, "\n");
		fclose(f);
	}

	free(data.data);
	return 0;
}
