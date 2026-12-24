/*
 * Connection between the UEFI services and Forth
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 *
 * No other file in this directory calls Forth. Forth exceptions are caught
 * here. Nothing here may run after ExitBootServices().
 */

#include "config.h"
#include "libopenbios/bindings.h"
#include "libopenbios/efi.h"
#include "efi.h"

void efi_putchar(int c)
{
	PUSH(c);
	eword("emit", 1);
}

int efi_getchar(void)
{
	if (eword("key?", 0) || !POP())
		return -1;
	if (eword("key", 0))
		return -1;
	return POP() & 0xff;
}

uint64_t efi_msecs(void)
{
	if (eword("get-msecs", 0))
		return 0;
	return POP();
}

void efi_quiesce(void)
{
	eword("quiesce", 0);
}

/* The services keep their state, so that drivers can stay in memory */
static void init_once(void)
{
	static int done;

	if (done)
		return;
	done = 1;
	efi_memory_init();
	efi_boottime_init();
	efi_console_init();
}

/* ( -- ) Called by the pe-loader package */
static void init_program(void)
{
	PUSH(LS_PE);
	feval("load-state >ls.file-type !");
	feval("0 load-state >ls.entry ! 0 load-state >ls.param ! 1 state-valid !");
}

unsigned int efi_go(void)
{
	uint64_t base;
	efi_uintn_t size;
	efi_handle_t handle;
	efi_status_t status;

	feval("load-base");
	base = POP();
	feval("load-size");
	size = POP();

	init_once();

	/* Keep the allocator away from the file while it is in use */
	status = efi_reserve(base, size, EFI_BOOT_SERVICES_DATA);
	if (status == EFI_SUCCESS) {
		status = efi_load_image(0, NULL, NULL, (void *)base, size, &handle);
		efi_free_pages(base & ~(EFI_PAGE_SIZE - 1),
			       EFI_PAGES((base & (EFI_PAGE_SIZE - 1)) + size));
	}
	if (status != EFI_SUCCESS) {
		printk("Cannot load the EFI program, status %lx\n", status);
		return status;
	}
	status = efi_start_image(handle, NULL, NULL);
	if (status != EFI_SUCCESS)
		printk("\nThe EFI program returned status %lx\n", status);
	return status;
}

void efi_bind_forth(void)
{
	bind_func("(efi-init-program)", init_program);
}
