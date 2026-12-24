/*
 * What the UEFI services need to know about a PC
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libopenbios/efi.h"
#include "openbios.h"

void arch_efi_platform(struct efi_platform *p)
{
	p->acpi = x86_find_rsdp();
	x86_find_smbios(&p->smbios, &p->smbios3);
	x86_acpi_s5(&p->pm1a_cnt, &p->s5_typ_a, &p->pm1b_cnt, &p->s5_typ_b);
}
