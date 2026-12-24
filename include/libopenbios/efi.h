/*
 * Entry points of the UEFI support
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#ifndef _H_LIBOPENBIOS_EFI
#define _H_LIBOPENBIOS_EFI

#include "asm/types.h"

#define LS_PE	4	/* pe in forth/debugging/client.fs */

void efi_bind_forth(void);

/* Run the PE file at load-base and return its status */
unsigned int efi_go(void);

/* Provided by the architecture. Addresses are physical, 0 if there is none. */
struct efi_platform {
	const void *acpi;		/* RSDP */
	const void *smbios;
	const void *smbios3;
	const void *dtb;		/* device tree */
	uint64_t rtc;			/* registers of the clock */
	uint16_t pm1a_cnt, pm1b_cnt;	/* ACPI registers to enter S5 */
	uint8_t s5_typ_a, s5_typ_b;
	uint8_t psci_smc;		/* instruction that calls PSCI */
	uint32_t boot_hart;		/* RISC-V */
};

/* Tables that QEMU provides. The flags are for the FADT, if it says that there
 * is no PSCI. */
const void *efi_qemu_acpi(uint8_t arm_boot_arch);
const void *efi_qemu_smbios3(void);

void arch_efi_platform(struct efi_platform *p);

/* Map the memory from 4 GiB up to end one to one. alloc_page returns cleared
 * pages for page tables. Returns the end of the memory that is mapped. */
uint64_t arch_efi_map_memory(uint64_t end, void *(*alloc_page)(void));

#endif /* _H_LIBOPENBIOS_EFI */
