/*
 * The RISC-V EFI boot protocol, written from the "RISC-V UEFI Protocol
 * Specification", version 1.0
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "efi.h"

#define BOOT_PROTOCOL_REVISION	0x00010000

typedef struct efi_riscv_boot efi_riscv_boot_t;
struct efi_riscv_boot {
	uint64_t revision;
	efi_status_t (EFIAPI *get_boot_hartid)(efi_riscv_boot_t *, efi_uintn_t *);
};

static const efi_guid_t guid_riscv_boot =
	{ 0xccd15fec, 0x6f73, 0x4eec, { 0x83, 0x95, 0x3e, 0x69, 0xe4, 0xb9, 0x40, 0xbf } };

static efi_status_t EFIAPI get_boot_hartid(efi_riscv_boot_t *this,
					   efi_uintn_t *hartid)
{
	if (!this || !hartid)
		return EFI_INVALID_PARAMETER;
	*hartid = efi_rt->platform.boot_hart;
	return EFI_SUCCESS;
}

static efi_riscv_boot_t riscv_boot = {
	.revision = BOOT_PROTOCOL_REVISION,
	.get_boot_hartid = get_boot_hartid,
};

void efi_riscv_init(void)
{
	efi_handle_t handle = NULL;

	efi_bs.install_protocol(&handle, &guid_riscv_boot, 0, &riscv_boot);
}
