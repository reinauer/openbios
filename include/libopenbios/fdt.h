/*
 * Minimal flattened device tree (DTB) reader
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#ifndef _H_LIBOPENBIOS_FDT
#define _H_LIBOPENBIOS_FDT

#include "asm/types.h"

struct sys_info;

int fdt_valid(const void *dtb);
u32 fdt_size(const void *dtb);
void fdt_collect_memmap(const void *dtb, struct sys_info *info);

#endif /* _H_LIBOPENBIOS_FDT */
