/*
 * Timer interrupt for UEFI programs
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 *
 * UEFI programs may halt the CPU while they wait, as the firmware of a PC has
 * a timer interrupt. Ours does nothing but wake the CPU up: the events of the
 * boot services are polled. It comes from the timer in the local APIC, which
 * is stopped again before an operating system takes over.
 */

#include "config.h"
#include "libopenbios/bindings.h"
#include "libopenbios/efi.h"
#include "openbios.h"

#define CPUID_APIC		(1 << 9)

#define MSR_APIC_BASE		0x1b
#define APIC_BASE_ENABLE	(1 << 11)
#define APIC_BASE_X2APIC	(1 << 10)
#define MSR_X2APIC		0x800

/* Offsets of the registers */
#define APIC_EOI		0x0b0
#define APIC_SPURIOUS		0x0f0
#define APIC_LVT_TIMER		0x320
#define APIC_TIMER_INIT		0x380
#define APIC_TIMER_COUNT	0x390
#define APIC_TIMER_DIVIDE	0x3e0

#define SPURIOUS_ENABLE		0x100
#define LVT_MASKED		0x10000
#define LVT_PERIODIC		0x20000
#define DIVIDE_BY_16		3

#define CALIBRATE_MS		5
#define PERIOD_MS		10

extern const char apic_timer_vector[], apic_spurious_vector[];

/* Used by the interrupt handler. 0 means x2APIC mode. */
unsigned long apic_eoi;

static unsigned long apic_base;
static uint32_t period, old_spurious, old_divide;
static int running;

/* The spurious interrupt is not acknowledged */
__asm__(
"	.text\n"
"	.balign	16\n"
"apic_timer_vector:\n"
"	pushq	%rax\n"
"	pushq	%rcx\n"
"	pushq	%rdx\n"
"	movq	apic_eoi(%rip), %rcx\n"
"	xorl	%eax, %eax\n"
"	testq	%rcx, %rcx\n"
"	jz	1f\n"
"	movl	%eax, (%rcx)\n"
"	jmp	2f\n"
"1:	xorl	%edx, %edx\n"
"	movl	$0x80b, %ecx\n"
"	wrmsr\n"
"2:	popq	%rdx\n"
"	popq	%rcx\n"
"	popq	%rax\n"
"apic_spurious_vector:\n"
"	iretq\n"
);

static uint64_t rdmsr(uint32_t msr)
{
	uint32_t lo, hi;

	__asm__ __volatile__("rdmsr" : "=a"(lo), "=d"(hi) : "c"(msr));
	return (uint64_t)hi << 32 | lo;
}

static uint32_t apic_read(uint32_t reg)
{
	if (!apic_base)
		return rdmsr(MSR_X2APIC + (reg >> 4));
	return *(volatile uint32_t *)(apic_base + reg);
}

static void apic_write(uint32_t reg, uint32_t val)
{
	if (!apic_base)
		__asm__ __volatile__("wrmsr" : :
			"a"(val), "d"(0), "c"(MSR_X2APIC + (reg >> 4)));
	else
		*(volatile uint32_t *)(apic_base + reg) = val;
}

static ucell msecs(void)
{
	fword("get-msecs");
	return POP();
}

/* The rate of the timer differs between machines */
static uint32_t measure_period(void)
{
	ucell start = msecs();
	uint32_t count;

	while (msecs() == start)
		;
	apic_write(APIC_TIMER_INIT, 0xffffffff);
	start = msecs();
	while (msecs() - start < CALIBRATE_MS)
		;
	count = 0xffffffff - apic_read(APIC_TIMER_COUNT);
	apic_write(APIC_TIMER_INIT, 0);
	return count / CALIBRATE_MS * PERIOD_MS;
}

static void start_timer(void)
{
	uint32_t eax, ebx, ecx, edx;
	uint64_t base;

	x86_cpuid(1, &eax, &ebx, &ecx, &edx);
	if (!(edx & CPUID_APIC))
		return;
	base = rdmsr(MSR_APIC_BASE);
	if (!(base & APIC_BASE_ENABLE))
		return;
	apic_base = base & APIC_BASE_X2APIC ? 0 : base & 0xffffff000UL;
	apic_eoi = apic_base ? apic_base + APIC_EOI : 0;

	amd64_set_vector(VECTOR_TIMER, apic_timer_vector);
	amd64_set_vector(VECTOR_SPURIOUS, apic_spurious_vector);

	old_spurious = apic_read(APIC_SPURIOUS);
	old_divide = apic_read(APIC_TIMER_DIVIDE);
	apic_write(APIC_SPURIOUS, SPURIOUS_ENABLE | VECTOR_SPURIOUS);
	apic_write(APIC_LVT_TIMER, LVT_MASKED | VECTOR_TIMER);
	apic_write(APIC_TIMER_DIVIDE, DIVIDE_BY_16);
	if (!period)
		period = measure_period();
	apic_write(APIC_LVT_TIMER, LVT_PERIODIC | VECTOR_TIMER);
	apic_write(APIC_TIMER_INIT, period ? period : 1);
	running = 1;
	__asm__ __volatile__("sti");
}

static void stop_timer(void)
{
	/* Take an interrupt that is already on its way */
	apic_write(APIC_TIMER_INIT, 0);
	__asm__ __volatile__("sti; nop; nop; cli");
	apic_write(APIC_LVT_TIMER, LVT_MASKED);
	apic_write(APIC_TIMER_DIVIDE, old_divide);
	apic_write(APIC_SPURIOUS, old_spurious);
	running = 0;
}

void arch_efi_wakeup(int on)
{
	if (on && !running)
		start_timer();
	else if (!on && running)
		stop_timer();
}
