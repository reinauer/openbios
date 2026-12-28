/*
 * Minimal flattened device tree (DTB) support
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
const void *fdt_get_prop(const void *dtb, const char *compat, const char *prop,
			 u32 *len);
const void *fdt_get_phandle_prop(const void *dtb, u32 phandle, const char *prop,
				 u32 *len);
const void *fdt_get_cpu_prop(const void *dtb, u64 id, const char *prop, u32 *len);
void *fdt_add_psci(const void *dtb, const char *method);
void fdt_collect_memmap(const void *dtb, struct sys_info *info);

#endif /* _H_LIBOPENBIOS_FDT */
