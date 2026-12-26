/*
 * SHA-384 and SHA-512
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#ifndef _H_LIBOPENBIOS_SHA512
#define _H_LIBOPENBIOS_SHA512

#include "asm/types.h"

#define SHA384_SIZE	48
#define SHA512_SIZE	64

struct sha512 {
	uint64_t state[8];
	uint64_t len;			/* of the data */
	int size;			/* of the digest, one of the above */
	uint8_t buf[128];
};

void sha512_init(struct sha512 *h, int size);
void sha512_update(struct sha512 *h, const void *data, unsigned long len);
void sha512_final(struct sha512 *h, uint8_t *out);

#endif /* _H_LIBOPENBIOS_SHA512 */
