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

/* The data register of a PL031 clock counts the seconds since 1970 */
efi_status_t rt_get_time(efi_time_t *time)
{
	uint32_t secs, days, year, month, len;

	if (!rt_data.platform.rtc)
		return EFI_UNSUPPORTED;
	secs = *(volatile uint32_t *)rt_data.platform.rtc;
	days = secs / 86400;
	secs %= 86400;

	for (year = 1970;; year++) {
		len = year % 4 ? 365 : 366;	/* right until 2099 */
		if (days < len)
			break;
		days -= len;
	}
	for (month = 1;; month++) {
		if (month == 2)
			len = year % 4 ? 28 : 29;
		else
			len = 30 + ((month + (month >> 3)) & 1);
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

void rt_reset(uint32_t type)
{
	psci_call(rt_data.platform.psci_smc, type == EFI_RESET_SHUTDOWN ?
		  PSCI_SYSTEM_OFF : PSCI_SYSTEM_RESET);
	for (;;)
		__asm__ __volatile__("wfe");
}
