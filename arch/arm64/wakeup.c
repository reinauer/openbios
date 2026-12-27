/*
 * Keep an interrupt pending while UEFI programs run on ARM64
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 *
 * UEFI programs may stop the CPU with the wfi instruction while they wait, as
 * other firmware has a timer interrupt. The CPU does not stop while an
 * interrupt is pending, even if interrupts are masked. So make one pending,
 * number 0, which software can raise. This needs no interrupt handler.
 */

#include "config.h"
#include "libopenbios/efi.h"
#include "libopenbios/fdt.h"
#include "libopenbios/sys_info.h"
#include "arch.h"

/* Distributor */
#define GICD_CTLR		0x000
#define GICD_ISENABLER		0x100
#define GICD_CPENDSGIR		0xf10
#define GICD_SPENDSGIR		0xf20
#define CTLR_V2_ENABLE		3	/* both groups */
#define CTLR_V3_ENABLE		0x12	/* group 1, affinity routing */

/* CPU interface of version 2 */
#define GICC_CTLR		0x000
#define GICC_PMR		0x004

/* Redistributor of version 3, the second 64 KiB are for this CPU */
#define GICR_WAKER		0x014
#define WAKER_SLEEP		(1 << 1)
#define WAKER_ASLEEP		(1 << 2)
#define GICR_SGI(reg)		(0x10000 + (reg))
#define GICR_IGROUPR		0x080
#define GICR_ISENABLER		0x100
#define GICR_ICENABLER		0x180
#define GICR_ISPENDR		0x200
#define GICR_ICPENDR		0x280
#define GICR_IPRIORITYR		0x400

/* System registers of version 3, by number for old assemblers */
#define ICC_PMR			"s3_0_c4_c6_0"
#define ICC_SRE_EL1		"s3_0_c12_c12_5"
#define ICC_SRE_EL2		"s3_4_c12_c9_5"
#define ICC_IGRPEN1		"s3_0_c12_c12_7"

#define PRIORITY_ALL		0xff

static unsigned long dist, cpu, redist;
static uint32_t old_dist, old_ctlr;
static unsigned long old_pmr, old_group;
static int running;

#define read_reg(reg) ({ unsigned long v_; \
	__asm__ __volatile__("mrs %0, " reg : "=r"(v_)); v_; })
#define write_reg(reg, val) \
	__asm__ __volatile__("msr " reg ", %0; isb" : : "r"((unsigned long)(val)))

static uint32_t get(unsigned long addr)
{
	return *(volatile uint32_t *)addr;
}

static void put(unsigned long addr, uint32_t val)
{
	*(volatile uint32_t *)addr = val;
	__asm__ __volatile__("dsb sy");
}

/* The addresses of the first two register blocks */
static int find(const char *compatible, unsigned long *second)
{
	const void *dtb = (const void *)(uintptr_t)sys_info.boot_arg;
	const uint8_t *reg;
	u32 len, i;

	if (!fdt_valid(dtb))
		return 0;
	reg = fdt_get_prop(dtb, compatible, "reg", &len);
	if (!reg || len < 32)
		return 0;
	dist = *second = 0;
	for (i = 0; i < 8; i++) {
		dist = dist << 8 | reg[i];
		*second = *second << 8 | reg[16 + i];
	}
	return 1;
}

static void start_v2(void)
{
	old_dist = get(dist + GICD_CTLR);
	old_ctlr = get(cpu + GICC_CTLR);
	old_pmr = get(cpu + GICC_PMR);
	put(dist + GICD_ISENABLER, 1);
	put(cpu + GICC_PMR, PRIORITY_ALL);
	put(cpu + GICC_CTLR, CTLR_V2_ENABLE);
	put(dist + GICD_CTLR, CTLR_V2_ENABLE);
	put(dist + GICD_SPENDSGIR, 1);
}

static void stop_v2(void)
{
	put(dist + GICD_CPENDSGIR, 0xff);
	put(dist + GICD_CTLR, old_dist);
	put(cpu + GICC_CTLR, old_ctlr);
	put(cpu + GICC_PMR, old_pmr);
}

static void start_v3(void)
{
	int tries = 100000;

	if (arm64_current_el() == 2)
		write_reg(ICC_SRE_EL2, read_reg(ICC_SRE_EL2) | 9);
	write_reg(ICC_SRE_EL1, read_reg(ICC_SRE_EL1) | 1);

	put(redist + GICR_WAKER, get(redist + GICR_WAKER) & ~WAKER_SLEEP);
	while ((get(redist + GICR_WAKER) & WAKER_ASLEEP) && --tries)
		;

	old_dist = get(dist + GICD_CTLR);
	old_pmr = read_reg(ICC_PMR);
	old_group = read_reg(ICC_IGRPEN1);
	put(dist + GICD_CTLR, old_dist | CTLR_V3_ENABLE);
	put(redist + GICR_SGI(GICR_IGROUPR),
	    get(redist + GICR_SGI(GICR_IGROUPR)) | 1);
	*(volatile uint8_t *)(redist + GICR_SGI(GICR_IPRIORITYR)) = 0x80;
	put(redist + GICR_SGI(GICR_ISENABLER), 1);
	write_reg(ICC_PMR, PRIORITY_ALL);
	write_reg(ICC_IGRPEN1, 1);
	put(redist + GICR_SGI(GICR_ISPENDR), 1);
}

static void stop_v3(void)
{
	put(redist + GICR_SGI(GICR_ICPENDR), 1);
	put(redist + GICR_SGI(GICR_ICENABLER), 1);
	write_reg(ICC_IGRPEN1, old_group);
	write_reg(ICC_PMR, old_pmr);
	put(dist + GICD_CTLR, old_dist);
}

void arch_efi_wakeup(int on)
{
	if (on == running)
		return;
	if (on && !dist && !find("arm,cortex-a15-gic", &cpu) &&
	    !find("arm,gic-400", &cpu) && !find("arm,gic-v3", &redist))
		return;
	running = on;
	if (cpu)
		on ? start_v2() : stop_v2();
	else
		on ? start_v3() : stop_v3();
}
