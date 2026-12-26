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
#include "libopenbios/arch.h"
#include "libopenbios/bindings.h"
#include "runtime/runtime.h"
#include "efi-runtime.h"

/* Granularity of the memory that the runtime services use (UEFI specification
 * 2.10, section 2.3.6 for AArch64) */
#ifdef __aarch64__
#define RT_PAGES	16UL
#else
#define RT_PAGES	1UL
#endif

/* Registers of the Intel SPI controllers that runtime/flash.c uses */
#define SPI_REGS_SIZE	0x200

struct efi_rt_data *efi_rt;

/* Linux maps each runtime descriptor separately in 64 KiB units on
 * RISC-V. Keep the PC-relative distance between code and data intact. */
#ifdef __riscv
#define IMAGE_PAGES	16UL
#else
#define IMAGE_PAGES	RT_PAGES
#endif

static void add_flash(struct efi_flash *flash)
{
	const uint64_t mask = RT_PAGES * EFI_PAGE_SIZE - 1;
	uint64_t size;

	if (efi_find_flash(flash))
		efi_rt->variables_lost = 1;
	if (flash->type == EFI_FLASH_SMM) {
		/* coreboot has reserved it */
		efi_set_memory_type(flash->buffer, EFI_PAGES(flash->block),
				    EFI_RUNTIME_SERVICES_DATA);
		return;
	}
	size = flash->type == EFI_FLASH_CFI ? flash->size : SPI_REGS_SIZE;
	/* It is of no use when the operating system does not map it */
	if (flash->type &&
	    efi_add_runtime_mmio(flash->regs & ~mask,
				 ((flash->regs & mask) + size + mask) / (mask + 1) *
				 RT_PAGES)) {
		flash->type = EFI_FLASH_NONE;
		efi_rt->variables_lost = 1;
	}
}

int efi_runtime_init(void)
{
	struct efi_rt_header h;
	uint64_t base, start;
	efi_uintn_t pages;
	uint8_t *image;

	/* The array has no particular alignment */
	memcpy(&h, efi_runtime_image, sizeof(h));
	/* The memory must fit to all page sizes that the OS can have */
	pages = (EFI_PAGES(h.mem_size) + IMAGE_PAGES - 1) & ~(IMAGE_PAGES - 1);
	if (h.magic != EFI_RT_MAGIC ||
	    efi_allocate_pages(EFI_ALLOCATE_ANY_PAGES, EFI_RUNTIME_SERVICES_DATA,
			       pages + IMAGE_PAGES - 1, &start) != EFI_SUCCESS)
		return -1;
	base = (start + IMAGE_PAGES * EFI_PAGE_SIZE - 1) &
	       ~(uint64_t)(IMAGE_PAGES * EFI_PAGE_SIZE - 1);
	if (base > start)
		efi_free_pages(start, (base - start) >> EFI_PAGE_SHIFT);
	if (base - start < (IMAGE_PAGES - 1) * EFI_PAGE_SIZE)
		efi_free_pages(base + pages * EFI_PAGE_SIZE,
			       IMAGE_PAGES - 1 - ((base - start) >> EFI_PAGE_SHIFT));

	/* Separate regions let the OS write-protect the code */
	efi_set_memory_type(base, EFI_PAGES(h.data_start), EFI_RUNTIME_SERVICES_CODE);

	image = (uint8_t *)base;
	memset(image, 0, h.mem_size);
	memcpy(image, efi_runtime_image, h.file_size);
	if (arch_hooks.sync_icache)
		arch_hooks.sync_icache((char *)image, (char *)image + h.data_start);
	((void (*)(void))(image + h.init))();
	efi_rt = (struct efi_rt_data *)(image + h.data);
	arch_efi_platform(&efi_rt->platform);
	if (efi_rt->platform.rtc)
		efi_add_runtime_mmio(efi_rt->platform.rtc, RT_PAGES);
	add_flash(&efi_rt->platform.flash);
	efi_rt->load_variables();
	return 0;
}
