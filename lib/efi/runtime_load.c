/*
 * Loader for the image with the UEFI runtime services
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libc/string.h"
#include "libopenbios/bindings.h"
#include "runtime/runtime.h"
#include "efi-runtime.h"

struct efi_rt_data *efi_rt;

int efi_runtime_init(void)
{
	struct efi_rt_header h;
	const struct efi_rela *r, *end;
	uint64_t base;
	uint8_t *image;

	/* The array has no particular alignment */
	memcpy(&h, efi_runtime_image, sizeof(h));
	if (h.magic != EFI_RT_MAGIC ||
	    efi_allocate_pages(EFI_ALLOCATE_ANY_PAGES, EFI_RUNTIME_SERVICES_DATA,
			       EFI_PAGES(h.mem_size), &base) != EFI_SUCCESS)
		return -1;

	/* Separate regions let the OS write-protect the code */
	efi_set_memory_type(base, EFI_PAGES(h.data_start), EFI_RUNTIME_SERVICES_CODE);

	image = (uint8_t *)base;
	memset(image, 0, h.mem_size);
	memcpy(image, efi_runtime_image, h.file_size);
	r = (const void *)(image + h.rela_start);
	end = (const void *)(image + h.rela_end);
	for (; r < end; r++)
		*(uint64_t *)(image + r->offset) = base + r->addend;
	efi_rt = (struct efi_rt_data *)(image + h.data);
	arch_efi_platform(&efi_rt->platform);
	return 0;
}
