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
/* Flash for the variables, with a driver in lib/efi/runtime/flash.c */
enum {
	EFI_FLASH_NONE,
	EFI_FLASH_SPI_HW,		/* Intel SPI, hardware sequencing */
	EFI_FLASH_SPI_SW,		/* Intel SPI, software sequencing */
	EFI_FLASH_CFI,			/* parallel, Intel command set */
	EFI_FLASH_SMM,			/* by coreboot in SMM */
};

struct efi_flash {
	uint64_t regs;			/* CFI: address of the region, SMM: buffer */
	uint32_t offset;		/* of the region in the chip, or SMMSTORE */
	uint32_t size;			/* of the region */
	uint32_t block;			/* size that can be erased */
	uint8_t type;
	uint8_t erase_command;		/* software sequencing */
	uint8_t bank_width;		/* CFI, in bytes */
	uint8_t device_width;
	uint8_t smi_command;		/* SMM */
	uint32_t buffer;		/* its physical address */
	uint32_t append;		/* offset in SMMSTORE */
	uint32_t append_size;
};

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
	struct efi_flash flash;
};

/* Tables that QEMU provides. The flags are for the FADT, if it says that there
 * is no PSCI. */
const void *efi_qemu_acpi(uint8_t arm_boot_arch);
const void *efi_qemu_smbios3(void);

void arch_efi_platform(struct efi_platform *p);

/* Map the memory from 4 GiB up to end one to one. alloc_page returns cleared
 * pages for page tables. Returns the end of the memory that is mapped. */
uint64_t arch_efi_map_memory(uint64_t end, void *(*alloc_page)(void));

/* While this is on, an instruction that waits for an interrupt returns after
 * at most a few milliseconds. UEFI programs use it when they have to wait. */
void arch_efi_wakeup(int on);

#endif /* _H_LIBOPENBIOS_EFI */
