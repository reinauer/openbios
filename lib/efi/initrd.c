/*
 * The initial RAM disk of a Linux kernel
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 *
 * A kernel that is a UEFI program asks for its RAM disk with the protocol
 * EFI_LOAD_FILE2, on a handle with a device path that Linux has defined for
 * this. It works the same on all architectures.
 */

#include "config.h"
#include "libc/string.h"
#include "libopenbios/bindings.h"
#include "efi.h"

typedef struct load_file2 {
	efi_status_t (EFIAPI *load_file)(struct load_file2 *this,
					 const efi_device_path_t *path,
					 efi_bool_t boot_policy,
					 efi_uintn_t *size, void *buf);
} load_file2_t;

static const efi_guid_t guid_load_file2 =
	{ 0x4006c0c1, 0xfcb3, 0x403e, { 0x99, 0x6d, 0x4a, 0x6c, 0x87, 0x24, 0xe0, 0x6d } };

static const struct {
	efi_device_path_t node;
	efi_guid_t guid;
	efi_device_path_t end;
} __attribute__((packed)) initrd_path = {
	{ EFI_DP_MEDIA, EFI_DP_MEDIA_VENDOR, { sizeof(efi_device_path_t) + sizeof(efi_guid_t), 0 } },
	{ 0x5568e427, 0x68fc, 0x4f3d, { 0xac, 0x74, 0xca, 0x55, 0x52, 0x31, 0xcc, 0x68 } },
	{ EFI_DP_END, EFI_DP_END_ENTIRE, { sizeof(efi_device_path_t), 0 } }
};

static uint64_t initrd;
static efi_uintn_t initrd_size;
static efi_handle_t initrd_handle;

static efi_status_t EFIAPI load_file(load_file2_t *this,
				     const efi_device_path_t *path,
				     efi_bool_t boot_policy,
				     efi_uintn_t *size, void *buf)
{
	(void)this;
	if (boot_policy)
		return EFI_UNSUPPORTED;
	if (!path || !size)
		return EFI_INVALID_PARAMETER;
	/* Nothing may follow after our part of the path */
	if (path->type != EFI_DP_END)
		return EFI_NOT_FOUND;
	if (!buf || *size < initrd_size) {
		*size = initrd_size;
		return EFI_BUFFER_TOO_SMALL;
	}
	memcpy(buf, (const void *)(uintptr_t)initrd, initrd_size);
	*size = initrd_size;
	return EFI_SUCCESS;
}

static load_file2_t load_file2 = { load_file };

/* The next program gets this RAM disk. Returns 0 if that is possible. */
int efi_set_initrd(uint64_t addr, uint64_t size)
{
	efi_clear_initrd();
	if (efi_reserve(addr, size, EFI_BOOT_SERVICES_DATA) != EFI_SUCCESS)
		return -1;
	initrd = addr;
	initrd_size = size;
	if (efi_bs.install_multiple(&initrd_handle, &efi_guid_device_path,
				    &initrd_path, &guid_load_file2, &load_file2,
				    NULL) != EFI_SUCCESS) {
		initrd_handle = NULL;
		efi_clear_initrd();
		return -1;
	}
	return 0;
}

void efi_clear_initrd(void)
{
	uint64_t start = initrd & ~(uint64_t)(EFI_PAGE_SIZE - 1);

	if (initrd_handle)
		efi_bs.uninstall_multiple(initrd_handle, &efi_guid_device_path,
					  &initrd_path, &guid_load_file2,
					  &load_file2, NULL);
	if (initrd_size)
		efi_free_pages(start, EFI_PAGES(initrd + initrd_size - start));
	initrd_handle = NULL;
	initrd_size = 0;
}
