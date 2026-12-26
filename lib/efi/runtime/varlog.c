/*
 * UEFI variables in flash memory
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 *
 * The region has two banks. One of them has a log: each change of a variable
 * that survives a reset adds a record to it, and the last record for a name
 * counts. When the bank is full, the current variables go to the other bank.
 * Its header is written last, so there is a complete bank at any time.
 *
 * A record that was cut off by a loss of power has a wrong checksum. It ends
 * the log, and the next change goes to the other bank.
 */

#include "flash.h"
#include "varlog.h"

#define BANK_MAGIC	0x5645424f	/* "OBEV" */
#define ERASED		0xffffffff

struct bank_header {
	uint32_t magic;
	uint32_t sequence;		/* the higher one is valid */
	uint32_t crc;			/* of the fields before */
	uint32_t unused;
};

struct record_header {
	uint32_t size;			/* of the variable that follows */
	uint32_t crc;			/* of it */
};

static uint32_t bank_size;		/* 0: there is no flash */
static uint32_t bank;			/* offset of the valid bank */
static uint32_t sequence;		/* 0: there is no valid bank */
static uint32_t log_end;		/* offset in the bank */
static int log_broken;			/* nothing can be added */
static int locked;
static int unreadable;			/* there may be variables, leave them alone */
static int merging;			/* the list of changes is in use */
static int pending;			/* a change of it is not in the log yet */

uint32_t varlog_size(void)
{
	return bank_size ? bank_size - sizeof(struct bank_header) : 0;
}

/* Program and compare */
static int write_flash(uint32_t offset, const void *data, uint32_t size)
{
	const uint8_t *p = data;
	uint64_t buf[8];
	uint32_t i, n;

	if (flash_program(offset, data, size))
		return -1;
	for (; size; size -= n, offset += n, p += n) {
		n = size < sizeof(buf) ? size : sizeof(buf);
		if (flash_read(offset, buf, n))
			return -1;
		for (i = 0; i < n; i++)
			if (((uint8_t *)buf)[i] != p[i])
				return -1;
	}
	return 0;
}

static int write_record(uint32_t offset, const struct variable *v)
{
	struct record_header h = { v->size, crc32(v, v->size) };

	return write_flash(offset, &h, sizeof(h)) ||
	       write_flash(offset + sizeof(h), v, v->size);
}

/* Write all variables to the other bank, but v in place of old */
static efi_status_t change_bank(struct variable *v, struct variable *old)
{
	uint32_t other = sequence && !bank ? bank_size : 0;
	uint32_t pos = sizeof(struct bank_header);
	struct bank_header h;
	struct variable *p;
	uint32_t i;

	for (p = first_variable(); p; p = next_variable(p))
		if ((p->attributes & VAR_NV) && p != old)
			pos += sizeof(struct record_header) + p->size;
	if (v->data_size)
		pos += sizeof(struct record_header) + v->size;
	if (pos > bank_size)
		return EFI_OUT_OF_RESOURCES;

	for (i = 0; i < bank_size; i += rt_data.platform.flash.block)
		if (flash_erase(other + i))
			return EFI_DEVICE_ERROR;

	pos = sizeof(h);
	for (p = first_variable(); p; p = next_variable(p)) {
		if (!(p->attributes & VAR_NV) || p == old)
			continue;
		if (write_record(other + pos, p))
			return EFI_DEVICE_ERROR;
		pos += sizeof(struct record_header) + p->size;
	}
	if (v->data_size) {
		if (write_record(other + pos, v))
			return EFI_DEVICE_ERROR;
		pos += sizeof(struct record_header) + v->size;
	}

	h.magic = BANK_MAGIC;
	h.sequence = sequence + 1;
	h.crc = crc32(&h, 8);
	h.unused = ERASED;
	if (write_flash(other, &h, sizeof(h)))
		return EFI_DEVICE_ERROR;
	bank = other;
	sequence++;
	log_end = pos;
	log_broken = 0;
	/* All variables are in the new bank, so the list is not needed */
	if (pending && !merging)
		flash_clear_append();
	pending = 0;
	return EFI_SUCCESS;
}

static efi_status_t write_change(struct variable *v, struct variable *old)
{
	uint32_t need = sizeof(struct record_header) + v->size;

	if (!bank_size)
		return unreadable ? EFI_DEVICE_ERROR : EFI_SUCCESS;
	if (sequence && !log_broken && need <= bank_size - log_end) {
		if (!write_record(bank + log_end, v)) {
			log_end += need;
			return EFI_SUCCESS;
		}
		log_broken = 1;
	}
	return change_bank(v, old);
}

efi_status_t varlog_write(struct variable *v, struct variable *old)
{
	efi_status_t status;

	if (locked)
		return varlog_append(v);
	status = write_change(v, old);
	if (!merging || status != EFI_DEVICE_ERROR)
		return status;
	/* Use it now, and keep the list for the next start. Until then, only a
	 * new bank is good enough: the list would undo what is written after
	 * the old one. */
	pending = 1;
	log_broken = 1;
	return EFI_SUCCESS;
}

static int read_header(uint32_t offset, struct bank_header *h)
{
	if (flash_read(offset, h, sizeof(*h))) {
		unreadable = 1;
		return 0;
	}
	return h->magic == BANK_MAGIC && h->sequence && h->crc == crc32(h, 8);
}

static int valid_variable(const struct variable *v, uint32_t size)
{
	uint32_t chars = v->name_size / sizeof(v->name[0]), i;
	uint32_t unknown = ~(VAR_KNOWN | VAR_AUTH);

	/* Only a change that has to be checked can be for a part */
	if (!(v->attributes & VAR_AUTH))
		unknown |= VAR_APPEND;
	size -= sizeof(*v);
	if (!(v->attributes & VAR_NV) || (v->attributes & unknown) ||
	    (v->name_size & 1) || v->name_size > size || chars < 2 ||
	    v->data_size > size - v->name_size ||
	    ((v->attributes & VAR_AUTH) && v->data_size &&
	     v->data_size < sizeof(efi_time_t)))
		return 0;
	for (i = 0; v->name[i]; i++)
		if (i + 1 == chars)
			return 0;
	return i + 1 == chars;
}

void varlog_lock(void)
{
	if (!flash_lock())
		locked = 1;
}

efi_status_t varlog_append(const struct variable *v)
{
	struct record_header h = { v->size, crc32(v, v->size) };

	if (!locked)
		return EFI_WRITE_PROTECTED;
	return flash_append(&h, sizeof(h), v, v->size) ? EFI_OUT_OF_RESOURCES :
							 EFI_SUCCESS;
}

void varlog_merge(void *buf, uint32_t size, void (*take)(struct variable *v))
{
	struct record_header *h = buf;
	struct variable *v = (struct variable *)(h + 1);
	struct flash_record rec;
	uint32_t pos;
	int end;

	/* The changes are for variables that are not known now */
	if (unreadable)
		return;
	merging = 1;
	for (pos = 0; !(end = flash_read_append(pos, &rec, sizeof(rec))); pos += rec.size) {
		if (rec.size == ERASED && rec.check == ERASED)
			break;
		pos += sizeof(rec);
		/* A wrong header ends the list, but wrong data does not */
		if (rec.check != ~rec.size || rec.size > size)
			break;
		end = flash_read_append(pos, buf, rec.size);
		if (end)
			break;
		if (rec.size >= sizeof(*h) + sizeof(*v) &&
		    h->size == rec.size - sizeof(*h) && v->size == h->size &&
		    crc32(v, h->size) == h->crc && valid_variable(v, h->size))
			take(v);
	}
	merging = 0;
	/* Try again at the next start, with what is there */
	if (end < 0) {
		rt_data.variables_lost = 1;
		return;
	}
	if (pending)
		return;
	if (pos || (!flash_read_append(0, &rec, sizeof(rec)) && rec.size != ERASED))
		flash_clear_append();
}

void varlog_load(void)
{
	const struct efi_flash *f = &rt_data.platform.flash;
	struct bank_header h[2];
	struct record_header rec;
	struct variable *v;
	uint32_t avail;
	int ok[2];

	unreadable = 0;
	if (!f->type)
		return;
	bank_size = f->size / f->block / 2 * f->block;
	ok[0] = read_header(0, &h[0]);
	ok[1] = read_header(bank_size, &h[1]);
	if (unreadable)
		goto failed;
	if (!ok[0] && !ok[1])
		return;
	if (ok[1] && (!ok[0] || h[1].sequence > h[0].sequence)) {
		bank = bank_size;
		sequence = h[1].sequence;
	} else {
		sequence = h[0].sequence;
	}

	log_end = sizeof(h[0]);
	log_broken = 1;
	while (bank_size - log_end >= sizeof(rec)) {
		if (flash_read(bank + log_end, &rec, sizeof(rec)))
			goto failed;
		if (rec.size == ERASED && rec.crc == ERASED)
			break;
		v = new_variable(&avail);
		if (rec.size < sizeof(*v) || (rec.size & 7) || rec.size > avail ||
		    rec.size > bank_size - log_end - sizeof(rec))
			return;
		if (flash_read(bank + log_end + sizeof(rec), v, rec.size))
			goto failed;
		if (v->size != rec.size || crc32(v, rec.size) != rec.crc ||
		    !valid_variable(v, rec.size))
			return;
		add_variable(v);
		log_end += sizeof(rec) + rec.size;
	}
	log_broken = 0;
	return;
failed:
	/* Not the same as damaged records. A new log would replace good ones. */
	unreadable = 1;
	rt_data.variables_lost = 1;
	bank_size = 0;
}
