/*
 * What the starter in the ROM has found out
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "asm/types.h"
#include "libopenbios/sys_info.h"
#include "arch/sparc32/rominfo.h"
#include "boot.h"

void collect_builtin_dict(struct sys_info *info);

/* entry.S fills this in before it clears the BSS */
struct rom_info rom_info = { .magic = ROM_INFO_MAGIC };

int memory_bank(unsigned int n, uint32_t *base, uint32_t *size)
{
	if (n >= rom_info.num_banks)
		return 0;
	*base = rom_info.bank[n].base;
	*size = rom_info.bank[n].size;
	return 1;
}

void collect_builtin_dict(struct sys_info *info)
{
	info->dict_start = (unsigned long *)rom_info.dict;
	info->dict_end = (unsigned long *)(rom_info.dict + rom_info.dict_size);
	info->dict_last = NULL;
	info->dict_limit = rom_info.dict_size;
}
