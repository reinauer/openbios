/*
 * Clock and reset for the UEFI runtime services on ARM64
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "../../lib/efi/runtime/runtime.h"
#include "psci.h"

/* The registers of a PL031 clock count the seconds since 1970 */
#define PL031_DR	0x00
#define PL031_LR	0x08	/* sets the clock */

static uint32_t days_in_year(uint32_t year)
{
	return year % 4 ? 365 : 366;	/* right until 2099 */
}

efi_status_t rt_get_time(efi_time_t *time)
{
	uint32_t secs, days, year, month, len;

	if (!rt_data.platform.rtc)
		return EFI_UNSUPPORTED;
	secs = *(volatile uint32_t *)(rt_data.platform.rtc + PL031_DR);
	days = secs / 86400;
	secs %= 86400;

	for (year = 1970;; year++) {
		len = days_in_year(year);
		if (days < len)
			break;
		days -= len;
	}
	for (month = 1;; month++) {
		len = rt_days_in_month(year, month);
		if (days < len)
			break;
		days -= len;
	}

	time->year = year;
	time->month = month;
	time->day = days + 1;
	time->hour = secs / 3600;
	time->minute = secs / 60 % 60;
	time->second = secs % 60;
	time->pad1 = 0;
	time->nanosecond = 0;
	time->time_zone = EFI_UNSPECIFIED_TIMEZONE;
	time->daylight = 0;
	time->pad2 = 0;
	return EFI_SUCCESS;
}

efi_status_t rt_set_time(const efi_time_t *time)
{
	uint32_t days = time->day - 1, i;

	if (!rt_data.platform.rtc || time->year < 1970 || time->year > 2099)
		return EFI_UNSUPPORTED;
	for (i = 1970; i < time->year; i++)
		days += days_in_year(i);
	for (i = 1; i < time->month; i++)
		days += rt_days_in_month(time->year, i);
	*(volatile uint32_t *)(rt_data.platform.rtc + PL031_LR) = days * 86400 +
		time->hour * 3600 + time->minute * 60 + time->second;
	return EFI_SUCCESS;
}

void rt_reset(uint32_t type)
{
	psci_call(rt_data.platform.psci_smc, type == EFI_RESET_SHUTDOWN ?
		  PSCI_SYSTEM_OFF : PSCI_SYSTEM_RESET);
	for (;;)
		__asm__ __volatile__("wfe");
}
