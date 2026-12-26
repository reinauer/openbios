/*
 * What the UEFI services need to know about a RISC-V machine
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libopenbios/bindings.h"
#include "libopenbios/efi.h"
#include "libopenbios/fdt.h"
#include "libopenbios/sys_info.h"
#include "arch.h"

void arch_efi_platform(struct efi_platform *p)
{
	const void *dtb = (const void *)(uintptr_t)sys_info.boot_arg;
	const uint8_t *reg;
	u32 len, i;

	if (!riscv64_smode)
		printk("Operating systems need SBI firmware and the image for S-mode\n");

	reg = fdt_get_prop(dtb, "google,goldfish-rtc", "reg", &len);
	if (reg && len >= 8)
		for (i = 0; i < 8; i++)
			p->rtc = p->rtc << 8 | reg[i];

	p->boot_hart = riscv64_boot_hartid;
#ifdef CONFIG_DRIVER_FW_CFG
	p->smbios3 = efi_qemu_smbios3();
#endif
	if (fdt_valid(dtb))
		p->dtb = dtb;
}

/* The MMU is off, which is one of the two ways that the UEFI specification
 * allows (2.10, section 2.3.7) */
uint64_t arch_efi_map_memory(uint64_t end, void *(*alloc_page)(void))
{
	return end;
}
