/*
 * Clock and reset for the UEFI runtime services on ARM64
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "../../lib/efi/runtime/epoch.h"
#include "psci.h"

/* The registers of a PL031 clock count the seconds since 1970 */
#define PL031_DR	0x00
#define PL031_LR	0x08	/* sets the clock */

efi_status_t rt_get_time(efi_time_t *time)
{
	if (!rt_data.platform.rtc)
		return EFI_UNSUPPORTED;
	rt_time_from_seconds(time, *(volatile uint32_t *)
			     (rt_data.platform.rtc + PL031_DR));
	return EFI_SUCCESS;
}

efi_status_t rt_set_time(const efi_time_t *time)
{
	uint64_t seconds;

	if (!rt_data.platform.rtc || !rt_time_to_seconds(time, &seconds))
		return EFI_UNSUPPORTED;
	*(volatile uint32_t *)(rt_data.platform.rtc + PL031_LR) = seconds;
	return EFI_SUCCESS;
}

void rt_reset(uint32_t type)
{
	psci_call(rt_data.platform.psci_smc, type == EFI_RESET_SHUTDOWN ?
		  PSCI_SYSTEM_OFF : PSCI_SYSTEM_RESET);
	for (;;)
		__asm__ __volatile__("wfe");
}
