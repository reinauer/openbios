/*
 * For clocks that count the seconds since 1970
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#ifndef _H_EFI_EPOCH
#define _H_EFI_EPOCH

#include "runtime.h"

static inline uint32_t days_in_year(uint32_t year)
{
	return year % 4 ? 365 : 366;	/* right until 2099 */
}

static inline void rt_time_from_seconds(efi_time_t *time, uint64_t seconds)
{
	uint32_t days = seconds / 86400, secs = seconds % 86400;
	uint32_t year, month, len;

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
}

/* Returns 0 for years that are not supported */
static inline int rt_time_to_seconds(const efi_time_t *time, uint64_t *seconds)
{
	uint32_t days = time->day - 1, i;

	if (time->year < 1970 || time->year > 2099)
		return 0;
	for (i = 1970; i < time->year; i++)
		days += days_in_year(i);
	for (i = 1; i < time->month; i++)
		days += rt_days_in_month(time->year, i);
	*seconds = (uint64_t)days * 86400 + time->hour * 3600 +
		time->minute * 60 + time->second;
	return 1;
}

#endif /* _H_EFI_EPOCH */
