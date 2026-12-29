/*
 * 64-bit multiplication for processors that cannot multiply
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "asm/types.h"

int64_t __muldi3(int64_t a, int64_t b);

int64_t __muldi3(int64_t a, int64_t b)
{
	uint64_t factor = a, step = b, product = 0;

	for (; factor; factor >>= 1, step <<= 1) {
		if (factor & 1)
			product += step;
	}
	return product;
}
