/*
 * Test of the UEFI variables in flash: whenever the power goes away, each
 * variable has its old or its new value afterwards.
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 *
 * Built for the host by run.py, together with the real code.
 */

#include <setjmp.h>
#include <stdio.h>
#include <stdlib.h>

/* These are the names of the host, too */
#define memcpy rt_memcpy
#define memset rt_memset
#include "../lib/efi/runtime/runtime.c"
#include "../lib/efi/runtime/varlog.c"

#define BLOCK	4096
#define SIZE	(4 * BLOCK)

const char _image[1], _data[1];

static uint8_t chip[SIZE], saved[SIZE];
static int chip_locked;
static long left = -1;			/* operations until the power fails */
static long done;
static jmp_buf power_off;
static int read_fails = -1;		/* number of the read, from now on */
static int write_fails = -1;		/* same for programming and erasing */
static int all_fail;			/* and what comes after it */
static int torn;			/* how the last operation is cut off */

efi_status_t rt_get_time(efi_time_t *time) { return EFI_UNSUPPORTED; }
efi_status_t rt_set_time(const efi_time_t *time) { return EFI_UNSUPPORTED; }
void rt_reset(uint32_t type) { abort(); }

static void fail(const char *what, long step)
{
	printf("FAIL: %s, power off after %ld, torn %d\n", what, step, torn);
	exit(1);
}

static int power_fails(void)
{
	done++;
	return left >= 0 && left-- == 0;
}

static int write_error(void)
{
	if (write_fails > 0)
		write_fails--;
	else if (!write_fails) {
		if (!all_fail)
			write_fails = -2;
		return 1;
	}
	return 0;
}

int flash_read(uint32_t offset, void *buf, uint32_t size)
{
	if (offset > SIZE || size > SIZE - offset)
		return -1;
	if (read_fails >= 0 && read_fails-- == 0)
		return -1;
	memcpy(buf, chip + offset, size);
	return 0;
}

/* 8 bytes at a time, as the chips can stop anywhere */
int flash_program(uint32_t offset, const void *buf, uint32_t size)
{
	const uint8_t *p = buf;
	uint32_t i, j;

	if (chip_locked)
		return -1;
	if (offset > SIZE || size > SIZE - offset || (offset & 7) || (size & 7))
		fail("bad program command", done);
	if (write_error())
		return -1;
	for (i = 0; i < size; i += 8) {
		int off = power_fails();

		for (j = 0; j < 8; j++)
			if (!off || (torn == 1 && j < 3))
				chip[offset + i + j] &= p[i + j];
			else if (torn == 2)	/* some bits only */
				chip[offset + i + j] &= p[i + j] | 0x5a;
		if (off)
			longjmp(power_off, 1);
	}
	return 0;
}

int flash_erase(uint32_t offset)
{
	int off;
	uint32_t i;

	if (chip_locked)
		return -1;
	off = power_fails();
	if (offset >= SIZE || offset % BLOCK)
		fail("bad erase command", done);
	if (write_error())
		return -1;
	for (i = 0; i < BLOCK; i++)
		if (!off || (torn == 1 && i < 100))
			chip[offset + i] = 0xff;
		else if (torn == 2)
			chip[offset + i] |= 0xa5;
	if (off)
		longjmp(power_off, 1);
	return 0;
}

/* Where the records go after the lock, as coreboot does it */
static uint8_t area[2 * BLOCK];
static int can_lock;

int flash_lock(void)
{
	if (!can_lock)
		return -1;
	chip_locked = 1;
	return 0;
}

int flash_append(const void *head, uint32_t head_size, const void *data,
		 uint32_t size)
{
	struct flash_record rec = { head_size + size, ~(head_size + size) };
	struct flash_record old;
	uint32_t pos = 0;

	if (!can_lock || (rec.size & 7))
		return -1;
	for (; pos <= sizeof(area) - sizeof(old); pos += sizeof(old) + old.size) {
		memcpy(&old, area + pos, sizeof(old));
		if (old.size == ERASED)
			break;
	}
	if (pos + sizeof(rec) + rec.size > sizeof(area))
		return -1;
	memcpy(area + pos, &rec, sizeof(rec));
	memcpy(area + pos + sizeof(rec), head, head_size);
	memcpy(area + pos + sizeof(rec) + head_size, data, size);
	return 0;
}

int flash_read_append(uint32_t offset, void *buf, uint32_t size)
{
	if (!can_lock || offset > sizeof(area) || size > sizeof(area) - offset)
		return 1;
	if (read_fails >= 0 && read_fails-- == 0)
		return -1;
	memcpy(buf, area + offset, size);
	return 0;
}

int flash_clear_append(void)
{
	int i;

	if (!can_lock || chip_locked)
		return -1;
	for (i = 1; i >= 0; i--) {
		if (power_fails())
			longjmp(power_off, 1);
		memset(area + i * BLOCK, 0xff, BLOCK);
	}
	return 0;
}

static const efi_guid_t guid = { 1, 2, 3, { 4 } };

/* What the variables are, and may become */
static uint8_t now[4], next[4];
static uint32_t now_size[4], next_size[4];

static void start(void)
{
	memset(store, 0, sizeof(store));
	store_used = 0;
	bank_size = bank = sequence = log_end = 0;
	log_broken = pending = merging = 0;
	locked = chip_locked = 0;
	rt_data.at_runtime = 0;
	rt_data.variables_lost = 0;
	rt_data.platform.flash = (struct efi_flash){
		.type = EFI_FLASH_CFI, .size = SIZE, .block = BLOCK
	};
	varlog_load();
}

static int has(int i, uint8_t value, uint32_t want)
{
	efi_char16_t name[2] = { 'a' + i, 0 };
	static uint8_t buf[4096];
	efi_uintn_t size = sizeof(buf);
	efi_status_t status = get_variable(name, &guid, 0, &size, buf);
	uint32_t j;

	if (!want)
		return status == EFI_NOT_FOUND;
	if (status != EFI_SUCCESS || size != want)
		return 0;
	for (j = 0; j < want; j++)
		if (buf[j] != value)
			return 0;
	return 1;
}

static void check(const char *what, long step)
{
	int i;

	for (i = 0; i < 4; i++)
		if (has(i, now[i], now_size[i]))
			;
		else if (has(i, next[i], next_size[i]))
			now[i] = next[i], now_size[i] = next_size[i];
		else
			fail(what, step);
}

static void set(int i, uint8_t value, uint32_t size)
{
	efi_char16_t name[2] = { 'a' + i, 0 };
	static uint8_t buf[4096];
	efi_status_t status;

	memset(buf, value, sizeof(buf));
	next[i] = value;
	next_size[i] = size;
	/* The last one has a time before its data, that nobody gets to see */
	if (i == 3)
		status = store_variable(name, &guid, VAR_NV | VAR_BOOT | VAR_AUTH,
					size ? size + sizeof(efi_time_t) : 0, buf);
	else
		status = set_variable(name, &guid, VAR_NV | VAR_BOOT, size, buf);
	if (status != EFI_SUCCESS)
		fail("set_variable", done);
	now[i] = value;
	now_size[i] = size;
}

/* Changes, additions and deletions that go through both banks */
static void work(uint8_t seed)
{
	int i;

	for (i = 0; i < 24; i++)
		if (i % 6 == 5 && now_size[i % 4])
			set(i % 4, 0, 0);
		else
			set(i % 4, seed + i, 100 + 97 * (i % 11));
}

/*
 * The operating system can only add records
 */
#define VISIBLE	(VAR_NV | VAR_BOOT | VAR_RUNTIME)

static int asked;			/* changes of the key lists */

static efi_status_t EFIAPI count_write(const efi_char16_t *name,
				       const efi_guid_t *vendor,
				       uint32_t attributes, efi_uintn_t size,
				       const void *buf)
{
	if (attributes != (VISIBLE | VAR_AUTH | VAR_APPEND) || size != 100 ||
	    ((const uint8_t *)buf)[99] != 9)
		fail("a signed change arrives damaged", size);
	asked++;
	return EFI_SUCCESS;
}

static void expect(int ok, const char *what)
{
	if (!ok)
		fail(what, 0);
}

static efi_status_t put(char name, const efi_guid_t *vendor, uint32_t attributes,
			uint8_t value, uint32_t size)
{
	efi_char16_t text[2] = { name, 0 };
	static uint8_t buf[4096];

	memset(buf, value, sizeof(buf));
	return set_variable(text, vendor, attributes, size, buf);
}

static void start_os(void)
{
	varlog_lock();
	rt_data.at_runtime = 1;
}

static void merge(void)
{
	static uint64_t buf[8192];

	merge_changes(buf, sizeof(buf));
}

/* What a program could write with the SMI itself */
static void forge(const efi_char16_t *name, uint32_t attributes, uint8_t value,
		  int damage)
{
	static uint64_t buf[64];
	struct variable *v = (struct variable *)buf;
	struct record_header h;

	memset(buf, 0, sizeof(buf));
	while (name[v->name_size / 2])
		v->name_size += 2;
	v->name_size += 2;
	v->data_size = 16;
	v->size = (sizeof(*v) + v->name_size + v->data_size + 7) & ~7;
	v->attributes = attributes;
	v->vendor = guid;
	memcpy(v->name, name, v->name_size);
	memset(VAR_DATA(v), value, v->data_size);
	if (damage == 1)
		v->name_size = 0xfffffffe;
	if (damage == 2)
		v->data_size = 0xfffffff0;
	if (damage == 3)
		v->name[v->name_size / 2 - 1] = 'x';
	if (damage == 6)	/* a deletion */
		v->data_size = 0;
	h.size = damage == 4 ? 0xfffffff8 : v->size;
	h.crc = crc32(v, v->size) ^ (damage == 5);
	expect(!flash_append(&h, sizeof(h), v, v->size), "append");
}

static long check_append(void)
{
	static const efi_char16_t db[] = u"db";
	static const efi_guid_t security =
		{ 0xd719b2cb, 0x3d3a, 0x4596, { 0xa3, 0xbc, 0xda, 0xd0, 0x0e, 0x67, 0x65, 0x6f } };
	static uint8_t saved_area[sizeof(area)];
	uint8_t data[100];
	volatile long step;
	volatile int n;
	efi_uintn_t size;
	int i;

	can_lock = 1;
	memset(chip, 0xff, SIZE);
	memset(area, 0xff, sizeof(area));
	start();
	rt_data.secure_write = count_write;
	put('a', &guid, VISIBLE, 1, 100);
	put('b', &guid, VISIBLE, 2, 100);
	put('c', &guid, VAR_NV | VAR_BOOT, 3, 100);

	start_os();
	memcpy(saved, chip, SIZE);
	expect(put('a', &guid, VISIBLE, 11, 200) == EFI_SUCCESS, "change");
	expect(put('a', &guid, VISIBLE, 12, 300) == EFI_SUCCESS, "second change");
	expect(put('b', &guid, 0, 0, 0) == EFI_SUCCESS, "deletion");
	expect(put('d', &guid, VISIBLE, 14, 50) == EFI_SUCCESS, "new variable");
	expect(put('c', &guid, VISIBLE, 13, 50) != EFI_SUCCESS, "hidden variable");
	memset(data, 9, sizeof(data));
	expect(set_variable(db, &security, VISIBLE | VAR_AUTH | VAR_APPEND,
			    sizeof(data), data) == EFI_SUCCESS, "signed change");
	size = sizeof(data);
	expect(get_variable(db, &security, NULL, &size, data) == EFI_NOT_FOUND,
	       "a signed change counts before the check");
	expect(!asked && has(0, 12, 300) && has(1, 0, 0) && has(3, 14, 50),
	       "variables at runtime");
	for (i = 0; i < SIZE; i++)
		expect(saved[i] == chip[i], "the locked chip has changed");

	/* Nothing of this may have an effect */
	forge(u"c", VAR_NV | VAR_BOOT, 66, 0);
	forge(u"c", VISIBLE, 66, 0);
	forge(u"c", VISIBLE, 66, 6);
	forge(u"c", VAR_NV | VAR_BOOT, 66, 6);
	forge(u"e", VAR_NV | VAR_BOOT, 66, 0);
	forge(u"e", VISIBLE | VAR_AUTH, 66, 0);
	forge(u"e", VISIBLE | VAR_APPEND, 66, 0);
	for (i = 1; i <= 5; i++)
		forge(u"e", VISIBLE, 66, i);
	/* But this is behind it */
	expect(put('f', &guid, VISIBLE, 16, 40) == EFI_SUCCESS, "last change");
	memcpy(saved_area, area, sizeof(area));

	/* The power can fail while the changes are merged */
	for (step = 0, n = 1; n; step++) {
		memcpy(chip, saved, SIZE);
		memcpy(area, saved_area, sizeof(area));
		start();
		asked = 0;
		left = step;
		n = setjmp(power_off);	/* 0 if it does not fail any more */
		if (!n)
			merge();
		left = -1;
		start();
		merge();
		expect(has(0, 12, 300) && has(1, 0, 0) && has(2, 3, 100) &&
		       has(3, 14, 50) && has(4, 0, 0) && has(5, 16, 40),
		       "variables after the merge");
		expect(asked >= 1, "the signed change was not checked");
		for (i = 0; i < (int)sizeof(area); i++)
			expect(area[i] == 0xff, "the records are still there");
		start();
		merge();
		expect(has(0, 12, 300) && has(1, 0, 0) && has(5, 16, 40),
		       "variables after another reset");
	}

	/* When there is no more space, the variable stays as it was */
	start_os();
	for (i = 0; i < 100; i++)
		if (put('a', &guid, VISIBLE, i, 500) != EFI_SUCCESS)
			break;
	expect(i > 5 && i < 100 && has(0, i - 1, 500), "a full list");
	start();
	merge();
	expect(has(0, i - 1, 500), "variables after a full list");
	return step;
}

/* Nothing gets lost when the flash can not be read for once */
static long check_read_errors(void)
{
	static uint8_t saved_area[sizeof(area)];
	volatile int n;
	int failed;

	can_lock = 1;
	memset(chip, 0xff, SIZE);
	memset(area, 0xff, sizeof(area));
	start();
	put('a', &guid, VISIBLE, 1, 100);
	put('b', &guid, VISIBLE, 2, 100);
	start_os();
	put('a', &guid, VISIBLE, 3, 100);
	put('c', &guid, VISIBLE, 4, 100);
	memcpy(saved, chip, SIZE);
	memcpy(saved_area, area, sizeof(area));
	for (n = 0;; n++) {
		read_fails = n;
		start();
		failed = read_fails < 0;
		merge();
		if (read_fails >= 0)
			break;
		/* Reading back what was written can fail without harm */
		expect(rt_data.variables_lost ||
		       (has(0, 3, 100) && has(1, 2, 100) && has(2, 4, 100)),
		       "a read error that nobody notices");
		if (failed) {
			expect(put('d', &guid, VISIBLE, 5, 100) == EFI_DEVICE_ERROR,
			       "a change without the old variables");
			expect(!__builtin_memcmp(chip, saved, SIZE), "flash after a read error");
			start_os();
			expect(put('d', &guid, VISIBLE, 5, 100) == EFI_SUCCESS,
			       "an appended change after a read error");
		}
		start();
		merge();
		expect(has(0, 3, 100) && has(1, 2, 100) && has(2, 4, 100) &&
		       has(3, 5, failed ? 100 : 0), "variables after a read error");
		memcpy(chip, saved, SIZE);
		memcpy(area, saved_area, sizeof(area));
	}
	read_fails = -1;
	expect(n > 8, "number of reads");
	return 0;
}

/* Changes of the operating system are there at once, even if they can not be
 * written, and they are not lost */
static long check_write_errors(void)
{
	static uint8_t saved_area[sizeof(area)];
	long n = 0, errors = 0;
	int later;

	can_lock = 1;
	memset(chip, 0xff, SIZE);
	memset(area, 0xff, sizeof(area));
	start();
	put('a', &guid, VISIBLE, 1, 1000);
	put('b', &guid, VISIBLE, 2, 1000);
	put('d', &guid, VISIBLE, 5, 1000);
	put('c', &guid, VISIBLE, 1, 4000);	/* so the bank gets full */
	start_os();
	put('a', &guid, VISIBLE, 3, 1000);
	put('b', &guid, VISIBLE, 6, 1000);
	put('c', &guid, VISIBLE, 4, 1000);
	put('d', &guid, VISIBLE, 0, 0);
	memcpy(saved, chip, SIZE);
	memcpy(saved_area, area, sizeof(area));
	for (all_fail = 0; all_fail < 2; all_fail++) {
		for (n = 0; n >= 0; n++) {
			for (later = 0; later < 3; later++) {
				memcpy(chip, saved, SIZE);
				memcpy(area, saved_area, sizeof(area));
				start();
				write_fails = n;
				merge();
				if (write_fails > 0) {
					n = -2;		/* all done */
					break;
				}
				errors++;
				expect(has(0, 3, 1000) && has(1, 6, 1000) &&
				       has(2, 4, 1000) && has(3, 0, 0),
				       "changes that can not be written");
				write_fails = -1;
				/* It works again, and somebody changes one */
				if (later)
					expect(put('b', &guid, VISIBLE, 7, 100) ==
					       EFI_SUCCESS, "a later change");
				if (later == 2)
					expect(put('d', &guid, VISIBLE, 8, 100) ==
					       EFI_SUCCESS, "one more change");
				start();
				merge();
				expect(has(0, 3, 1000) && has(2, 4, 1000) &&
				       (later ? has(1, 7, 100) : has(1, 6, 1000)) &&
				       has(3, 8, later == 2 ? 100 : 0),
				       "changes after a write error");
				expect(area[0] == 0xff, "the list after that");
				start();
				expect(has(0, 3, 1000) && has(2, 4, 1000) &&
				       (later ? has(1, 7, 100) : has(1, 6, 1000)) &&
				       has(3, 8, later == 2 ? 100 : 0),
				       "variables without the list");
			}
		}
	}
	write_fails = -1;
	return errors;
}

int main(void)
{
	static uint8_t old[4];
	static uint32_t old_size[4];
	long steps, step, cuts = 0;
	int i;

	memset(chip, 0xff, SIZE);
	start();
	work(1);
	check("variables", 0);
	start();
	check("variables after a reset", 0);
	memcpy(saved, chip, SIZE);
	memcpy(old, now, sizeof(now));
	memcpy(old_size, now_size, sizeof(now_size));

	done = 0;
	work(100);
	steps = done;
	for (torn = 0; torn < 3; torn++)
		for (step = 0; step < steps; step++, cuts++) {
			memcpy(chip, saved, SIZE);
			memcpy(now, old, sizeof(now));
			memcpy(now_size, old_size, sizeof(now_size));
			memcpy(next, old, sizeof(now));
			memcpy(next_size, old_size, sizeof(now_size));
			start();
			left = step;
			if (!setjmp(power_off)) {
				work(100);
				fail("the power was not switched off", step);
			}
			left = -1;
			start();
			check("variables after the power failed", step);
			/* Everything has to work from there */
			for (i = 0; i < 9; i++)
				set(i % 4, 200 + i, 700);
			check("new variables", step);
			start();
			check("new variables after a reset", step);
		}
	torn = 0;
	cuts += check_append();
	check_read_errors();
	expect(check_write_errors() > 50, "number of write errors");
	printf("%ld power failures, PASS\n", cuts);
	return 0;
}
