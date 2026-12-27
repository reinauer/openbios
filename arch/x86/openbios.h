/*
 *   Creation Date: <2004/01/15 16:14:05 samuel>
 *   Time-stamp: <2004/01/15 16:14:05 samuel>
 *
 *	<openbios.h>
 *
 *
 *
 *   Copyright (C) 2004 Samuel Rydh (samuel@ibrium.se)
 *
 *   This program is free software; you can redistribute it and/or
 *   modify it under the terms of the GNU General Public License
 *   version 2
 *
 */

#ifndef _H_OPENBIOS
#define _H_OPENBIOS

#include "asm/types.h"

int openbios(void);

/* entry.S */
void init_exceptions(void);

struct sys_info;
void collect_sys_info(struct sys_info *info);
void x86_hwinfo_dt_init(const struct sys_info *info);

/* start64.c */
int amd64_map_device(unsigned long phys, unsigned long size);
/* The exceptions have the first vectors, these are for efi_timer.c */
#define VECTOR_TIMER	0x20
#define VECTOR_SPURIOUS	0x2f
#define NUM_GATES	0x30
void amd64_set_vector(int vector, const char *handler);

/* hype/core.c */
void hype_init(void);

/* power.c */
const void *x86_find_rsdp(void);
const uint8_t *x86_find_acpi_table(const char *signature);
/* PM1 control registers and sleep types for S5, returns 0 if unknown */
int x86_acpi_s5(uint16_t *cnt_a, uint8_t *typ_a, uint16_t *cnt_b, uint8_t *typ_b);

/* clock.c */
void x86_clock_init(const struct sys_info *info);

/* hwinfo.c */
int x86_has_cpuid(void);
void x86_cpuid(uint32_t leaf, uint32_t *eax, uint32_t *ebx,
	       uint32_t *ecx, uint32_t *edx);
void x86_find_smbios(const void **smbios, const void **smbios3);

#endif   /* _H_OPENBIOS */
