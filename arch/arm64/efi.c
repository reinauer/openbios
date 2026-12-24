/*
 * What the UEFI services need to know about an ARM64 machine
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libopenbios/efi.h"
#include "libopenbios/fdt.h"
#include "libopenbios/sys_info.h"
#include "arch.h"

#define FADT_PSCI_COMPLIANT	1		/* and called with smc */

void arch_efi_platform(struct efi_platform *p)
{
	const void *dtb = (const void *)(uintptr_t)sys_info.boot_arg;
	const uint8_t *reg;
	u32 len, i;

	p->psci_smc = arm64_psci_smc();
	reg = fdt_get_prop(dtb, "arm,pl031", "reg", &len);
	if (reg && len >= 8)
		for (i = 0; i < 8; i++)
			p->rtc = p->rtc << 8 | reg[i];

	/* QEMU does not know about the PSCI of secure firmware */
	p->acpi = efi_qemu_acpi(arm64_below_el3() ? FADT_PSCI_COMPLIANT : 0);
	p->smbios3 = efi_qemu_smbios3();
	/* An operating system that gets both would have to choose */
	if (!p->acpi && fdt_valid(dtb))
		p->dtb = dtb;
}

uint64_t arch_efi_map_memory(uint64_t end, void *(*alloc_page)(void))
{
	/* arch_memory_init() has mapped it */
	return end < ARM64_MAPPED_END ? end : ARM64_MAPPED_END;
}
