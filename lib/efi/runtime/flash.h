/*
 * Flash memory for the UEFI variables
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#ifndef _H_EFI_RUNTIME_FLASH
#define _H_EFI_RUNTIME_FLASH

#include "runtime.h"

#pragma GCC visibility push(hidden)

/* All offsets are in the region for the variables, and offsets and sizes are
 * multiples of 8. These return nonzero if they fail. */
int flash_read(uint32_t offset, void *buf, uint32_t size);
int flash_program(uint32_t offset, const void *buf, uint32_t size);
int flash_erase(uint32_t offset);	/* one block */

/* After the lock, records can only be added in a region of their own, with a
 * header in front of each. All of this fails if the flash has no lock. */
struct flash_record {
	uint32_t size;
	uint32_t check;			/* ~size */
};

int flash_lock(void);
int flash_append(const void *head, uint32_t head_size, const void *data,
		 uint32_t size);
int flash_read_append(uint32_t offset, void *buf, uint32_t size);
int flash_clear_append(void);

#pragma GCC visibility pop

#endif /* _H_EFI_RUNTIME_FLASH */
