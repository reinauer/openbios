/* tag: shared embedded Forth dictionary loader
 *
 * Copyright (C) 2003-2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "asm/types.h"
#include "libopenbios/sys_info.h"
#include "static-dict.h"

void collect_multiboot_info(struct sys_info *info);
void collect_multiboot_info(struct sys_info *info)
{
	info->dict_start = (unsigned long *)openbios_dict_data;
	info->dict_end = (unsigned long *)(openbios_dict_data + openbios_dict_data_len);
	info->dict_last = NULL;
	info->dict_limit = (unsigned long)openbios_dict_data_len;
}
