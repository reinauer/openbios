/*
 * RISC-V 64-bit support for the shared startup
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "asm/types.h"
#include "kernel/kernel.h"
#include "kernel/stack.h"
#include "libc/string.h"
#include "libc/vsprintf.h"
#include "libopenbios/arch.h"
#include "libopenbios/bindings.h"
#include "libopenbios/fdt.h"
#include "libopenbios/startup.h"
#include "libopenbios/sys_info.h"
#include "arch.h"
#include "sbi.h"
#include "../../kernel/vtf_image.h"

unsigned long riscv64_boot_hartid;
int riscv64_smode;

static void riscv64_power_off(void);

void riscv64_trap_handler(unsigned long cause, unsigned long epc,
			  unsigned long tval, unsigned long ra);
void riscv64_trap_handler(unsigned long cause, unsigned long epc,
			  unsigned long tval, unsigned long ra)
{
	printk("\nRISC-V trap: cause=0x%lx epc=0x%lx tval=0x%lx ra=0x%lx\n",
	       cause, epc, tval, ra);
	vtf_dump_state(tval, epc, ra);
	riscv64_power_off();
}

/* The SBI firmware can keep the timer and power registers to itself */
static unsigned long long riscv64_msecs(void)
{
	unsigned long ticks;

#ifndef CONFIG_RISCV_SMODE_ONLY
	if (!riscv64_smode)
		return board_get_msecs();
#endif
	__asm__ __volatile__("rdtime %0" : "=r"(ticks));
	return ticks / (board_timebase / 1000);
}

static void riscv64_power_off(void)
{
#ifndef CONFIG_RISCV_SMODE_ONLY
	if (!riscv64_smode) {
		board_power_off();
		return;
	}
#endif
	sbi_reset(SBI_SHUTDOWN);
}

static void riscv64_reset(void)
{
#ifndef CONFIG_RISCV_SMODE_ONLY
	if (!riscv64_smode) {
		board_reset_all();
		return;
	}
#endif
	sbi_reset(SBI_COLD_REBOOT);
}

static void riscv64_sync_icache(char *start, char *stop)
{
	(void)start;
	(void)stop;
	__asm__ __volatile__("fence.i" ::: "memory");
}

/* ( virt devaddr size -- ) Order memory and device accesses */
static void dma_sync(void)
{
	POP();
	POP();
	POP();
	__asm__ __volatile__("fence iorw, iorw" ::: "memory");
}

void riscv64_init_dma(void)
{
	PUSH_xt(bind_noname_func(dma_sync));
	feval("to (dma-sync)");
}

void arch_memory_init(struct sys_info *info, void *used_end)
{
}

/* Linux boot protocol: a0 = hartid, a1 = DTB */
void arch_start_program(uintptr_t entry)
{
	((void (*)(unsigned long, unsigned long))entry)
		(riscv64_boot_hartid, boot_arg);
}

const struct arch_hooks arch_hooks = {
	.msecs = riscv64_msecs,
	.power_off = riscv64_power_off,
	.reset = riscv64_reset,
	.sync_icache = riscv64_sync_icache,
};

static unsigned long read_csr_mvendorid(void)
{
	unsigned long v;
	__asm__ __volatile__("csrr %0, mvendorid" : "=r"(v));
	return v;
}

static unsigned long read_csr_marchid(void)
{
	unsigned long v;
	__asm__ __volatile__("csrr %0, marchid" : "=r"(v));
	return v;
}

static unsigned long read_csr_mimpid(void)
{
	unsigned long v;
	__asm__ __volatile__("csrr %0, mimpid" : "=r"(v));
	return v;
}

static unsigned long read_csr_misa(void)
{
	unsigned long v;
	__asm__ __volatile__("csrr %0, misa" : "=r"(v));
	return v;
}

static unsigned long sbi_get(long fn)
{
	unsigned long v;

	return sbi_call(SBI_EXT_BASE, fn, 0, 0, &v) ? 0 : v;
}

/* S-mode cannot read misa. Build it from the device tree, for example from
 * "rv64imafdch_zicbom". */
static unsigned long misa_from_dtb(const char **full_isa)
{
	unsigned long misa = 2UL << 62;
	const char *isa;
	u32 len, i;

	isa = fdt_get_cpu_prop((const void *)(uintptr_t)sys_info.boot_arg,
			       riscv64_boot_hartid, "riscv,isa", &len);
	if (!isa)
		return misa | 1UL << ('i' - 'a');
	if (len && !isa[len - 1])
		*full_isa = isa;
	for (i = 4; i < len && isa[i] >= 'a' && isa[i] <= 'z'; i++)
		misa |= 1UL << (isa[i] - 'a');
	return misa;
}

void riscv64_identify_cpu(void)
{
	static const char isa_order[] = "imafdqcbvh";
	unsigned long mvendorid = riscv64_smode ?
		sbi_get(SBI_GET_MVENDORID) : read_csr_mvendorid();
	unsigned long marchid = riscv64_smode ?
		sbi_get(SBI_GET_MARCHID) : read_csr_marchid();
	unsigned long mimpid = riscv64_smode ?
		sbi_get(SBI_GET_MIMPID) : read_csr_mimpid();
	const char *full_isa = NULL;
	unsigned long misa = riscv64_smode ? misa_from_dtb(&full_isa) : read_csr_misa();
	unsigned long mxl = (misa >> 62) & 3UL;
	unsigned long g_mask = (1UL << ('I' - 'A')) | (1UL << ('M' - 'A')) |
			       (1UL << ('A' - 'A')) | (1UL << ('F' - 'A')) |
			       (1UL << ('D' - 'A'));
	char path[40], isa_lower[32], isa_short[32], model[64];
	const char *prefix;
	size_t i, lpos, spos;
	phandle_t ph;

	snprintf(path, sizeof(path), "/cpus/cpu@%lx", riscv64_boot_hartid);
	ph = find_dev(path);
	if (!ph && riscv64_boot_hartid) /* boards with one static CPU node */
		ph = find_dev("/cpus/cpu@0");
	if (!ph)
		return;

	prefix = (mxl == 1) ? "rv32" : (mxl == 3) ? "rv128" : "rv64";
	lpos = 0;
	for (i = 0; prefix[i]; i++)
		isa_lower[lpos++] = prefix[i];
	for (i = 0; isa_order[i]; i++) {
		unsigned int bit = (unsigned int)(isa_order[i] - 'a');
		if (misa & (1UL << bit))
			isa_lower[lpos++] = isa_order[i];
	}
	isa_lower[lpos] = '\0';

	prefix = (mxl == 1) ? "RV32" : (mxl == 3) ? "RV128" : "RV64";
	spos = 0;
	for (i = 0; prefix[i]; i++)
		isa_short[spos++] = prefix[i];
	if ((misa & g_mask) == g_mask) {
		isa_short[spos++] = 'G';
		for (i = 5; isa_order[i]; i++) {
			unsigned int bit = (unsigned int)(isa_order[i] - 'a');
			if (misa & (1UL << bit))
				isa_short[spos++] = (char)(isa_order[i] - 'a' + 'A');
		}
	} else {
		for (i = 0; isa_order[i]; i++) {
			unsigned int bit = (unsigned int)(isa_order[i] - 'a');
			if (misa & (1UL << bit))
				isa_short[spos++] = (char)(isa_order[i] - 'a' + 'A');
		}
	}
	isa_short[spos] = '\0';

	if (mvendorid == 0x61fUL && (marchid & 0x7fffffffUL) == 0x10000UL) {
		snprintf(model, sizeof(model), "Ventana Veyron-V1");
	} else if (mvendorid == 0x61fUL) {
		snprintf(model, sizeof(model), "Ventana %s", isa_short);
	} else if (mvendorid == 0x5b7UL) {
		snprintf(model, sizeof(model), "T-Head %s", isa_short);
	} else if (mvendorid == 0x489UL) {
		if (marchid == 1UL)
			snprintf(model, sizeof(model), "SiFive Rocket");
		else if (marchid == 7UL || marchid == 0x8000000000000007UL)
			snprintf(model, sizeof(model), "SiFive U74");
		else
			snprintf(model, sizeof(model), "SiFive %s", isa_short);
	} else if (mvendorid == 0x31eUL) {
		snprintf(model, sizeof(model), "Andes %s", isa_short);
	} else if (mvendorid == 0x67eUL) {
		snprintf(model, sizeof(model), "SpacemiT %s", isa_short);
	} else if (mvendorid == 0x710UL) {
		snprintf(model, sizeof(model), "StarFive %s", isa_short);
	} else if (mvendorid == 0UL && marchid == 1UL) {
		snprintf(model, sizeof(model), "Rocket %s", isa_short);
	} else if (mvendorid == 0UL && marchid == 2UL) {
		snprintf(model, sizeof(model), "BOOM %s", isa_short);
	} else if (mvendorid == 0UL && marchid == 3UL) {
		snprintf(model, sizeof(model), "CVA6 %s", isa_short);
	} else if (mvendorid == 0UL && marchid == 5UL) {
		snprintf(model, sizeof(model), "Spike %s", isa_short);
	} else {
		snprintf(model, sizeof(model), "RISC-V %s", isa_short);
	}

	set_property(ph, "model", model, strlen(model) + 1);
	if (!full_isa)
		full_isa = isa_lower;
	set_property(ph, "riscv,isa", full_isa, strlen(full_isa) + 1);
	set_int_property(ph, "mvendorid", (u32)mvendorid);
	set_int_property(ph, "marchid", (u32)marchid);
	set_int_property(ph, "mimpid", (u32)mimpid);
}

void arch_halt(void)
{
	if (riscv64_smode)
		__asm__ __volatile__("csrw sie, zero");
	else
		__asm__ __volatile__("csrw mie, zero");
	for (;;)
		__asm__ __volatile__("wfi");
}
