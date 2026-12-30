/*
 * What the code that starts from the ROM has in common
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#ifndef _SPARC32_ROM_H
#define _SPARC32_ROM_H

#include "asm/types.h"
#include "arch/sparc32/rominfo.h"

/* With the usual parameters lc=3 lp=0 */
#define LZMA_PROBS	(1860 + (0x300 << 3))

int unlzma(uint8_t *out, uint32_t size, const uint8_t *in, uint16_t *probs,
	   uint32_t max_probs);

/* Each machine has its own */
void put_char(int c);

void put_string(const char *s);
void put_hex(uint32_t value);
void halt(const char *why);
void rom_trap(unsigned int trap, uint32_t pc);

#endif
