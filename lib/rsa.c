/*
 * RSA signatures
 *
 * Written from RFC 8017. Only checks signatures, so nothing here is secret
 * and the time does not have to be constant.
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libc/string.h"
#include "libopenbios/pkcs7.h"

#define MIN_BYTES	256
#define MAX_BYTES	512
#define MAX_WORDS	(MAX_BYTES / 4)

/* Numbers have the lowest word first */
static void load(uint32_t *x, int words, const uint8_t *p, int len)
{
	int i;

	memset(x, 0, words * sizeof(*x));
	for (i = 0; i < len; i++)
		x[i / 4] |= (uint32_t)p[len - 1 - i] << (8 * (i % 4));
}

static int below(const uint32_t *a, const uint32_t *b, int words)
{
	while (words--)
		if (a[words] != b[words])
			return a[words] < b[words];
	return 0;
}

static void subtract(uint32_t *a, const uint32_t *b, int words)
{
	uint64_t x = 0;
	int i;

	for (i = 0; i < words; i++) {
		x = (uint64_t)a[i] - b[i] - x;
		a[i] = x;
		x = x >> 32 & 1;
	}
}

/* r = a * b / 2^(32 * words) mod n */
static void multiply(uint32_t *r, const uint32_t *a, const uint32_t *b,
		     const uint32_t *n, uint32_t inverse, int words)
{
	uint32_t t[MAX_WORDS + 2] = { 0 }, m;
	uint64_t x;
	int i, j;

	for (i = 0; i < words; i++) {
		x = 0;
		for (j = 0; j < words; j++) {
			x += t[j] + (uint64_t)a[j] * b[i];
			t[j] = x;
			x >>= 32;
		}
		x += t[words];
		t[words] = x;
		t[words + 1] = x >> 32;

		m = t[0] * inverse;
		x = (t[0] + (uint64_t)m * n[0]) >> 32;
		for (j = 1; j < words; j++) {
			x += t[j] + (uint64_t)m * n[j];
			t[j - 1] = x;
			x >>= 32;
		}
		x += t[words];
		t[words - 1] = x;
		t[words] = t[words + 1] + (x >> 32);
	}
	if (t[words] || !below(t, n, words))
		subtract(t, n, words);
	memcpy(r, t, words * sizeof(*r));
}

int rsa_verify(const struct rsa_key *key, struct blob signature,
	       enum digest_type type, const uint8_t *digest)
{
	/* The digest is in a structure with its algorithm */
	static const uint8_t head[] = {
		0x30, 0, 0x30, 0x0d, 0x06, 0x09, 0x60, 0x86, 0x48, 0x01, 0x65,
		0x03, 0x04, 0x02, 0, 0x05, 0x00, 0x04, 0
	};
	uint32_t n[MAX_WORDS], s[MAX_WORDS], base[MAX_WORDS], x[MAX_WORDS];
	uint32_t inverse, e = 0, bit, carry, next;
	uint8_t wanted[MAX_BYTES], *p;
	int size = digest_size(type), len = key->n.len, words, i, j;

	if (!size || len < MIN_BYTES || len > MAX_BYTES || (len & 3) ||
	    !(key->n.p[0] & 0x80) || !(key->n.p[len - 1] & 1) ||
	    signature.len != key->n.len || !key->e.len || key->e.len > 4)
		return 0;
	for (i = 0; i < (int)key->e.len; i++)
		e = e << 8 | key->e.p[i];
	if (e < 3 || !(e & 1))
		return 0;
	words = len / 4;
	load(n, words, key->n.p, len);
	load(s, words, signature.p, len);
	if (!below(s, n, words))
		return 0;

	/* -1 / n mod 2^32: each step doubles the number of correct bits */
	inverse = n[0];
	for (i = 0; i < 4; i++)
		inverse *= 2 - n[0] * inverse;
	inverse = -inverse;

	/* x = 2^(64 * words) mod n takes numbers into the form for multiply() */
	memset(x, 0, sizeof(x));
	x[0] = 1;
	for (i = 0; i < 64 * words; i++) {
		carry = 0;
		for (j = 0; j < words; j++) {
			next = x[j] >> 31;
			x[j] = x[j] << 1 | carry;
			carry = next;
		}
		if (carry || !below(x, n, words))
			subtract(x, n, words);
	}
	multiply(base, s, x, n, inverse, words);
	memcpy(x, base, sizeof(x));
	for (bit = 0x80000000; !(e & bit); bit >>= 1)
		;
	while (bit >>= 1) {
		multiply(x, x, x, n, inverse, words);
		if (e & bit)
			multiply(x, x, base, n, inverse, words);
	}
	memset(s, 0, sizeof(s));
	s[0] = 1;
	multiply(x, x, s, n, inverse, words);

	/* Compare all of it, not only the digest at the end */
	memset(wanted, 0xff, len);
	wanted[0] = 0;
	wanted[1] = 1;
	p = wanted + len - size - sizeof(head);
	p[-1] = 0;
	memcpy(p, head, sizeof(head));
	p[1] = sizeof(head) - 2 + size;
	p[14] = type == DIGEST_SHA256 ? 1 : type == DIGEST_SHA384 ? 2 : 3;
	p[18] = size;
	memcpy(p + sizeof(head), digest, size);
	load(s, words, wanted, len);
	return !memcmp(x, s, len);
}
