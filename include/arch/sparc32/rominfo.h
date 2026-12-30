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

/* The number that the firmware has for the machine. sun4c finds it out later. */
#if defined(CONFIG_MRCOFFEE)
#define ROM_MACHINE_ID	38
#elif defined(CONFIG_SUN4M_ROM)
#define ROM_MACHINE_ID	32
#else
#define ROM_MACHINE_ID	0
#endif

/* sun4c: the image and its BSS are in this much memory at the end of the last
 * bank */
#define ROM_IMAGE_SPAN	0x40000

#define ROM_INFO_SIZE	(20 + ROM_MAX_BANKS * 8)

#ifndef __ASSEMBLY
struct rom_info {
	uint32_t magic;
	uint32_t num_banks;
	struct {
		uint32_t base, size;
	} bank[ROM_MAX_BANKS];
	uint32_t dict, dict_size;	/* in memory that is free otherwise */
	uint32_t mhz;			/* 0 if unknown */
};

extern struct rom_info rom_info;
#endif

#endif
