/*
 * Clock and reset for the UEFI runtime services on PCs
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "asm/io.h"
#include "../../lib/efi/runtime/runtime.h"

#define CMOS_INDEX	0x70
#define CMOS_DATA	0x71
#define RTC_UIP		0x80	/* register A: update in progress */
#define RTC_SET		0x80	/* register B: stop updates */
#define RTC_24H		0x02
#define RTC_BINARY	0x04

#define PM1_CNT_TYP(t)	(((t) & 7) << 10)
#define PM1_CNT_SLP_EN	(1 << 13)

static uint8_t cmos(uint8_t reg)
{
	outb(reg, CMOS_INDEX);
	return inb(CMOS_DATA);
}

static void set_cmos(uint8_t reg, uint8_t val)
{
	outb(reg, CMOS_INDEX);
	outb(val, CMOS_DATA);
}

/* Seconds, minutes, hours, day, month, year */
static const uint8_t regs[6] = { 0, 2, 4, 7, 8, 9 };

static void read_clock(uint8_t *t)
{
	int i;

	for (i = 0; i < 1000000 && (cmos(0x0a) & RTC_UIP); i++)
		;
	for (i = 0; i < 6; i++)
		t[i] = cmos(regs[i]);
}

efi_status_t rt_get_time(efi_time_t *time)
{
	uint8_t t[6], again[6], mode, pm;
	int i, tries, same = 0;

	/* An update between two registers gives a wrong time */
	read_clock(t);
	for (tries = 0; !same && tries < 10; tries++) {
		read_clock(again);
		for (same = 1, i = 0; i < 6; i++) {
			same &= t[i] == again[i];
			t[i] = again[i];
		}
	}
	mode = cmos(0x0b);
	pm = !(mode & RTC_24H) && (t[2] & 0x80);
	t[2] &= 0x7f;
	if (!(mode & RTC_BINARY))
		for (i = 0; i < 6; i++)
			t[i] = (t[i] >> 4) * 10 + (t[i] & 15);
	if (!(mode & RTC_24H))
		t[2] = t[2] % 12 + (pm ? 12 : 0);
	if (!same || t[0] > 59 || t[1] > 59 || t[2] > 23 || !t[3] || t[3] > 31 ||
	    !t[4] || t[4] > 12)
		return EFI_DEVICE_ERROR;

	time->year = 2000 + t[5];
	time->month = t[4];
	time->day = t[3];
	time->hour = t[2];
	time->minute = t[1];
	time->second = t[0];
	time->pad1 = 0;
	time->nanosecond = 0;
	time->time_zone = EFI_UNSPECIFIED_TIMEZONE;
	time->daylight = 0;
	time->pad2 = 0;
	return EFI_SUCCESS;
}

efi_status_t rt_set_time(const efi_time_t *time)
{
	uint8_t t[6] = { time->second, time->minute, time->hour, time->day,
			 time->month, time->year % 100 };
	uint8_t mode = cmos(0x0b), pm = 0;
	int i;

	if (time->year < 2000 || time->year > 2099)
		return EFI_UNSUPPORTED;
	if (!(mode & RTC_24H)) {
		pm = t[2] >= 12 ? 0x80 : 0;
		t[2] = t[2] % 12 ? t[2] % 12 : 12;
	}
	if (!(mode & RTC_BINARY))
		for (i = 0; i < 6; i++)
			t[i] = t[i] / 10 << 4 | t[i] % 10;
	t[2] |= pm;

	set_cmos(0x0b, mode | RTC_SET);
	for (i = 0; i < 6; i++)
		set_cmos(regs[i], t[i]);
	set_cmos(0x0b, mode & ~RTC_SET);
	return EFI_SUCCESS;
}

static void delay(void)
{
	int i;

	for (i = 0; i < 100000; i++)
		inb(0x80);
}

void rt_reset(uint32_t type)
{
	const struct efi_platform *p = &rt_data.platform;
	const struct {
		uint16_t limit;
		uint64_t base;
	} __attribute__((packed)) no_idt = { 0, 0 };

	if (type == EFI_RESET_SHUTDOWN && p->pm1a_cnt) {
		outw(PM1_CNT_TYP(p->s5_typ_a), p->pm1a_cnt);
		if (p->pm1b_cnt)
			outw(PM1_CNT_TYP(p->s5_typ_b), p->pm1b_cnt);
		outw(PM1_CNT_TYP(p->s5_typ_a) | PM1_CNT_SLP_EN, p->pm1a_cnt);
		if (p->pm1b_cnt)
			outw(PM1_CNT_TYP(p->s5_typ_b) | PM1_CNT_SLP_EN, p->pm1b_cnt);
		delay();
	}

	outb(0x02, 0xcf9);		/* reset control register, full reset */
	outb(0x06, 0xcf9);
	delay();
	outb(0xfe, 0x64);		/* keyboard controller */
	delay();
	/* A fault without exception handlers resets the CPU */
	__asm__ __volatile__("lidt %0; int3" : : "m"(no_idt));
	for (;;)
		;
}
