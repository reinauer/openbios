/*
 * The image with the UEFI runtime services
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 *
 * This image stays in memory while the operating system runs, so it must not
 * depend on the rest of the firmware. It is linked on its own and holds
 * everything that has to survive: the system table, the runtime services
 * table, the list of configuration tables and the variables.
 */

#ifndef _H_EFI_RUNTIME
#define _H_EFI_RUNTIME

#include "../efi.h"

#define EFI_RT_MAGIC	0x5452494645424f4fULL	/* "OOBEFIRT" */

/* At the start of the image, made by runtime.lds. All are offsets in it. */
struct efi_rt_header {
	uint64_t magic;
	uint64_t data_start;		/* page aligned, code is before it */
	uint64_t file_size;
	uint64_t mem_size;		/* with bss */
	uint64_t rela_start;
	uint64_t rela_end;
	uint64_t data;			/* struct efi_rt_data */
};

struct efi_rela {
	uint64_t offset;
	uint64_t info;
	int64_t addend;
};

/* Nothing is shared with other images, so no global offset table is needed */
#pragma GCC visibility push(hidden)

extern struct efi_rt_data rt_data;

/* runtime.lds */
extern const char _image[], _data[], _rela[], _erela[];

/* Right from 1901 to 2099, which is more than the clocks can store */
static inline uint32_t rt_days_in_month(uint32_t year, uint32_t month)
{
	if (month == 2)
		return year % 4 ? 28 : 29;
	return 30 + ((month + (month >> 3)) & 1);
}

/* arch/<arch>/efi_runtime.c */
efi_status_t rt_get_time(efi_time_t *time);
efi_status_t rt_set_time(const efi_time_t *time);	/* gets valid times only */
void rt_reset(uint32_t type) __attribute__((noreturn));

#pragma GCC visibility pop

#endif /* _H_EFI_RUNTIME */
