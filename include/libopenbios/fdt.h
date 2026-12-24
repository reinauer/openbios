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

int fdt_valid(const void *dtb);
u64 fdt_ram_size(const void *dtb);
void fdt_bind_forth(void);

#endif /* _H_LIBOPENBIOS_FDT */
