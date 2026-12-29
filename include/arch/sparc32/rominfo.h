/*
 * What the starter in the ROM tells the firmware that it has put into memory
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#ifndef _SPARC32_ROMINFO_H
#define _SPARC32_ROMINFO_H

#define ROM_INFO_MAGIC	0x4f42524d	/* OBRM */
#define ROM_MAX_BANKS	8

/* The image and its BSS are in this much memory at the end of the last bank */
#define ROM_IMAGE_SPAN	0x40000

#define ROM_INFO_SIZE	(16 + ROM_MAX_BANKS * 8)

#ifndef __ASSEMBLY
struct rom_info {
	uint32_t magic;
	uint32_t num_banks;
	struct {
		uint32_t base, size;
	} bank[ROM_MAX_BANKS];
	uint32_t dict, dict_size;	/* in memory that is free otherwise */
};
#endif

#endif
