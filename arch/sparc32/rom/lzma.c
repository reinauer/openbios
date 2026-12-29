/*
 * Unpack LZMA data
 *
 * This runs from the ROM, before there is a heap. The caller has the memory
 * for the probabilities.
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "rom.h"

#define PROB_BITS	11
#define PROB_INIT	(1 << (PROB_BITS - 1))
#define PROB_MOVE	5
#define TOP		(1U << 24)

#define LEN_LOW		2	/* 16 * 8, for lengths from 2 */
#define LEN_MID		(LEN_LOW + 16 * 8)
#define LEN_HIGH	(LEN_MID + 16 * 8)
#define LEN_PROBS	(LEN_HIGH + 256)

#define IS_MATCH	0
#define IS_REP		(IS_MATCH + 12 * 16)
#define IS_REP_G0	(IS_REP + 12)
#define IS_REP_G1	(IS_REP_G0 + 12)
#define IS_REP_G2	(IS_REP_G1 + 12)
#define IS_REP0_LONG	(IS_REP_G2 + 12)
#define POS_SLOT	(IS_REP0_LONG + 12 * 16)
#define POS_SPECIAL	(POS_SLOT + 4 * 64)
#define POS_ALIGN	(POS_SPECIAL + 128)
#define LEN_MATCH	(POS_ALIGN + 16)
#define LEN_REP		(LEN_MATCH + LEN_PROBS)
#define LITERAL		(LEN_REP + LEN_PROBS)

struct range {
	const uint8_t *in;
	uint32_t range, code;
	uint16_t *p;
};

static void normalize(struct range *r)
{
	if (r->range < TOP) {
		r->range <<= 8;
		r->code = r->code << 8 | *r->in++;
	}
}

/* The CPU of a sun4c has no multiplication. This one is for 11 bits. */
static uint32_t scale(uint32_t range, unsigned int prob)
{
	uint32_t sum = 0;

	range >>= PROB_BITS;
	while (prob) {
		if (prob & 1)
			sum += range;
		range <<= 1;
		prob >>= 1;
	}
	return sum;
}

static unsigned int bit(struct range *r, unsigned int index)
{
	uint16_t *p = r->p + index;
	uint32_t bound = scale(r->range, *p);

	if (r->code < bound) {
		r->range = bound;
		*p += ((1 << PROB_BITS) - *p) >> PROB_MOVE;
		normalize(r);
		return 0;
	}
	r->range -= bound;
	r->code -= bound;
	*p -= *p >> PROB_MOVE;
	normalize(r);
	return 1;
}

static unsigned int tree(struct range *r, unsigned int index, unsigned int bits)
{
	unsigned int m = 1, i;

	for (i = 0; i < bits; i++)
		m = m << 1 | bit(r, index + m);
	return m - (1 << bits);
}

static unsigned int reverse_tree(struct range *r, unsigned int index,
				 unsigned int bits)
{
	unsigned int m = 1, value = 0, i, b;

	for (i = 0; i < bits; i++) {
		b = bit(r, index + m);
		m = m << 1 | b;
		value |= b << i;
	}
	return value;
}

static unsigned int direct(struct range *r, unsigned int bits)
{
	unsigned int value = 0;

	while (bits--) {
		r->range >>= 1;
		value <<= 1;
		if (r->code >= r->range) {
			r->code -= r->range;
			value |= 1;
		}
		normalize(r);
	}
	return value;
}

static unsigned int length(struct range *r, unsigned int index,
			   unsigned int pos)
{
	if (!bit(r, index))
		return 2 + tree(r, index + LEN_LOW + pos * 8, 3);
	if (!bit(r, index + 1))
		return 10 + tree(r, index + LEN_MID + pos * 8, 3);
	return 18 + tree(r, index + LEN_HIGH, 8);
}

/* The data begins with the 13 bytes that lzma(1) puts there: the parameters,
 * the size of the window and the size of the result, all with the lowest byte
 * first. Returns 0 when size bytes have come out. */
int unlzma(uint8_t *out, uint32_t size, const uint8_t *in, uint16_t *probs,
	   uint32_t max_probs)
{
	uint32_t rep0 = 0, rep1 = 0, rep2 = 0, rep3 = 0, dist, len, n = 0, i;
	unsigned int lc = in[0], lp = 0, pb = 0, state = 0, pos, slot, m, b, match;
	struct range r;

	while (lc >= 45) {
		lc -= 45;
		pb++;
	}
	while (lc >= 9) {
		lc -= 9;
		lp++;
	}
	if (LITERAL + (0x300U << (lc + lp)) > max_probs)
		return -1;
	for (i = 0; i < LITERAL + (0x300U << (lc + lp)); i++)
		probs[i] = PROB_INIT;

	r.p = probs;
	r.in = in + 14;			/* the first byte is always 0 */
	r.range = 0xffffffff;
	r.code = 0;
	for (i = 0; i < 4; i++)
		r.code = r.code << 8 | *r.in++;

	while (n < size) {
		pos = n & ((1 << pb) - 1);
		if (!bit(&r, IS_MATCH + state * 16 + pos)) {
			m = (n & ((1 << lp) - 1)) << lc;
			if (n)
				m += out[n - 1] >> (8 - lc);
			m = LITERAL + (m << 9) + (m << 8);
			i = 1;
			if (state >= 7) {
				match = out[n - rep0 - 1];
				do {
					b = bit(&r, m + i + (((match >> 7 & 1) + 1) << 8));
					i = i << 1 | b;
					if (b != (match >> 7 & 1))
						break;
					match <<= 1;
				} while (i < 0x100);
			}
			while (i < 0x100)
				i = i << 1 | bit(&r, m + i);
			out[n++] = i;
			state = state < 4 ? 0 : state < 10 ? state - 3 : state - 6;
			continue;
		}
		if (!bit(&r, IS_REP + state)) {
			rep3 = rep2;
			rep2 = rep1;
			rep1 = rep0;
			len = length(&r, LEN_MATCH, pos);
			slot = tree(&r, POS_SLOT + (len < 6 ? len - 2 : 3) * 64, 6);
			rep0 = slot;
			if (slot >= 4) {
				b = (slot >> 1) - 1;
				rep0 = (2 | (slot & 1)) << b;
				if (slot < 14) {
					rep0 += reverse_tree(&r, POS_SPECIAL +
							     rep0 - slot, b);
				} else {
					rep0 += direct(&r, b - 4) << 4;
					rep0 += reverse_tree(&r, POS_ALIGN, 4);
				}
			}
			if (rep0 == 0xffffffff)
				break;			/* the end mark */
			state = state < 7 ? 7 : 10;
		} else {
			if (!bit(&r, IS_REP_G0 + state)) {
				if (!bit(&r, IS_REP0_LONG + state * 16 + pos)) {
					if (rep0 >= n)
						return -1;
					out[n] = out[n - rep0 - 1];
					n++;
					state = state < 7 ? 9 : 11;
					continue;
				}
			} else {
				if (!bit(&r, IS_REP_G1 + state)) {
					dist = rep1;
				} else {
					if (!bit(&r, IS_REP_G2 + state)) {
						dist = rep2;
					} else {
						dist = rep3;
						rep3 = rep2;
					}
					rep2 = rep1;
				}
				rep1 = rep0;
				rep0 = dist;
			}
			len = length(&r, LEN_REP, pos);
			state = state < 7 ? 8 : 11;
		}
		if (rep0 >= n || len > size - n)
			return -1;
		while (len--) {
			out[n] = out[n - rep0 - 1];
			n++;
		}
	}
	return n == size ? 0 : -1;
}
