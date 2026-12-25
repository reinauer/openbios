/*
 * Milliseconds from the time stamp counter
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 *
 * The firmware of recent PCs may stop the clock of the 8254 timer, which then
 * never advances. The CPUs of such machines have a time stamp counter that
 * runs at a constant rate.
 */

#include "config.h"
#include "kernel/stack.h"
#include "libopenbios/bindings.h"
#include "libopenbios/sys_info.h"
#include "openbios.h"

#define CPUID_TSC_RATE		0x15
#define CPUID_EXT_MAX		0x80000000U
#define CPUID_EXT_POWER		0x80000007U
#define POWER_INVARIANT_TSC	(1 << 8)

static uint32_t tsc_khz;
static uint64_t tsc_start;

static uint64_t rdtsc(void)
{
	uint32_t lo, hi;

	__asm__ __volatile__("rdtsc" : "=a" (lo), "=d" (hi));
	return ((uint64_t)hi << 32) | lo;
}

/* The rate that the CPU reports, 0 if it does not */
static uint32_t cpuid_tsc_khz(void)
{
	uint32_t max, eax, ebx, ecx, edx;

	x86_cpuid(0, &max, &ebx, &ecx, &edx);
	if (max < CPUID_TSC_RATE)
		return 0;
	x86_cpuid(CPUID_TSC_RATE, &eax, &ebx, &ecx, &edx);
	if (!eax || !ebx || !ecx)
		return 0;
	return (uint64_t)ecx * ebx / eax / 1000;
}

/* ( -- msecs ) */
static void tsc_msecs(void)
{
	PUSH((ucell)((rdtsc() - tsc_start) / tsc_khz));
}

/* Without (tsc-msecs), the 8254 timer is the system clock */
void x86_clock_init(const struct sys_info *info)
{
	uint32_t eax, ebx, ecx, edx;

	if (!x86_has_cpuid())
		return;
	x86_cpuid(CPUID_EXT_MAX, &eax, &ebx, &ecx, &edx);
	if (eax < CPUID_EXT_POWER)
		return;
	x86_cpuid(CPUID_EXT_POWER, &eax, &ebx, &ecx, &edx);
	if (!(edx & POWER_INVARIANT_TSC))
		return;

	tsc_khz = info->cb.tsc_khz;
	if (!tsc_khz)
		tsc_khz = cpuid_tsc_khz();
	if (!tsc_khz)
		return;

	tsc_start = rdtsc();
	bind_func("(tsc-msecs)", tsc_msecs);
	feval("['] (tsc-msecs) to (get-msecs)");
}
