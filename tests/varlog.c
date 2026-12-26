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
static long left = -1;			/* operations until the power fails */
static long done;
static jmp_buf power_off;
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

int flash_read(uint32_t offset, void *buf, uint32_t size)
{
	if (offset > SIZE || size > SIZE - offset)
		return -1;
	memcpy(buf, chip + offset, size);
	return 0;
}

/* 8 bytes at a time, as the chips can stop anywhere */
int flash_program(uint32_t offset, const void *buf, uint32_t size)
{
	const uint8_t *p = buf;
	uint32_t i, j;

	if (offset > SIZE || size > SIZE - offset || (offset & 7) || (size & 7))
		fail("bad program command", done);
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
	int off = power_fails();
	uint32_t i;

	if (offset >= SIZE || offset % BLOCK)
		fail("bad erase command", done);
	for (i = 0; i < BLOCK; i++)
		if (!off || (torn == 1 && i < 100))
			chip[offset + i] = 0xff;
		else if (torn == 2)
			chip[offset + i] |= 0xa5;
	if (off)
		longjmp(power_off, 1);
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
	log_broken = 0;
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
	printf("%ld power failures, PASS\n", cuts);
	return 0;
}
