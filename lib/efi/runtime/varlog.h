/*
 * UEFI variables in flash memory
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#ifndef _H_EFI_RUNTIME_VARLOG
#define _H_EFI_RUNTIME_VARLOG

#include "runtime.h"

#define VAR_NV		0x01
#define VAR_BOOT	0x02
#define VAR_RUNTIME	0x04
#define VAR_AUTH	0x20		/* the data starts with a time */
#define VAR_APPEND	0x40
#define VAR_KNOWN	(VAR_NV | VAR_BOOT | VAR_RUNTIME | VAR_APPEND)

struct variable {
	uint32_t size;			/* of the record, a multiple of 8 */
	uint32_t attributes;
	uint32_t name_size;		/* in bytes, with the final 0 */
	uint32_t data_size;
	efi_guid_t vendor;
	efi_char16_t name[];
	/* followed by the data */
};

#pragma GCC visibility push(hidden)

/* runtime.c */
uint32_t crc32(const void *data, uint32_t size);
struct variable *first_variable(void);
/* The one after v, or NULL */
struct variable *next_variable(struct variable *v);
/* Memory for another variable, with the available size */
struct variable *new_variable(uint32_t *size);
/* Make it a part of the store, in place of an older one with the same name.
 * Without data, only remove the older one. */
void add_variable(struct variable *v);

/* varlog.c */
void varlog_load(void);
/* Size for all variables, or 0 if they are not kept */
uint32_t varlog_size(void);
/* Write a variable that replaces old. Without data it deletes old. */
efi_status_t varlog_write(struct variable *v, struct variable *old);
/* From now on, changes only become records for the next start */
void varlog_lock(void);
/* Such a record, also for a change that somebody has to check first */
efi_status_t varlog_append(const struct variable *v);
/* Call take for each of these records, and delete them. They come from the
 * operating system, so nothing in them can be trusted. If one of them can not
 * be written to the flash, they stay for the next start. */
void varlog_merge(void *buf, uint32_t size, void (*take)(struct variable *v));

#pragma GCC visibility pop

#endif /* _H_EFI_RUNTIME_VARLOG */
