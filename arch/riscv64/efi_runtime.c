/*
 * Clock and reset for the UEFI runtime services on RISC-V
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "../../lib/efi/runtime/epoch.h"
#include "sbi.h"

/* The Goldfish clock counts the nanoseconds since 1970. Reading the low half
 * latches the high half, and writing the low half sets the clock. */
#define RTC_TIME_LOW	0x00
#define RTC_TIME_HIGH	0x04
#define NSEC		1000000000ULL

static volatile uint32_t *rtc_reg(uint32_t reg)
{
	return (volatile uint32_t *)(rt_data.platform.rtc + reg);
}

efi_status_t rt_get_time(efi_time_t *time)
{
	uint64_t ns;

	if (!rt_data.platform.rtc)
		return EFI_UNSUPPORTED;
	ns = *rtc_reg(RTC_TIME_LOW);
	ns |= (uint64_t)*rtc_reg(RTC_TIME_HIGH) << 32;
	rt_time_from_seconds(time, ns / NSEC);
	return EFI_SUCCESS;
}

efi_status_t rt_set_time(const efi_time_t *time)
{
	uint64_t ns;

	if (!rt_data.platform.rtc || !rt_time_to_seconds(time, &ns))
		return EFI_UNSUPPORTED;
	ns *= NSEC;
	*rtc_reg(RTC_TIME_HIGH) = ns >> 32;
	*rtc_reg(RTC_TIME_LOW) = ns;
	return EFI_SUCCESS;
}

void rt_reset(uint32_t type)
{
	sbi_reset(type == EFI_RESET_SHUTDOWN ? SBI_SHUTDOWN : SBI_COLD_REBOOT);
	for (;;)
		__asm__ __volatile__("wfi");
}
