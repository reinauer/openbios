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
#include "libc/string.h"
#include "libc/vsprintf.h"
#include "libopenbios/arch.h"
#include "libopenbios/bindings.h"
#include "libopenbios/startup.h"
#include "arch.h"
#include "../../kernel/vtf_image.h"

unsigned long riscv64_boot_hartid;

void riscv64_trap_handler(unsigned long mcause, unsigned long mepc,
			  unsigned long mtval, unsigned long ra);
void riscv64_trap_handler(unsigned long mcause, unsigned long mepc,
			  unsigned long mtval, unsigned long ra)
{
	printk("\nRISC-V trap: mcause=0x%lx mepc=0x%lx mtval=0x%lx ra=0x%lx\n",
	       mcause, mepc, mtval, ra);
	vtf_dump_state(mtval, mepc, ra);
	board_power_off();
}

static void riscv64_sync_icache(char *start, char *stop)
{
	(void)start;
	(void)stop;
	__asm__ __volatile__("fence.i" ::: "memory");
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
	.msecs = board_get_msecs,
	.power_off = board_power_off,
	.reset = board_reset_all,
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

void riscv64_identify_cpu(void)
{
	static const char isa_order[] = "imafdqcbvh";
	unsigned long mvendorid = read_csr_mvendorid();
	unsigned long marchid = read_csr_marchid();
	unsigned long mimpid = read_csr_mimpid();
	unsigned long misa = read_csr_misa();
	unsigned long mxl = (misa >> 62) & 3UL;
	unsigned long g_mask = (1UL << ('I' - 'A')) | (1UL << ('M' - 'A')) |
			       (1UL << ('A' - 'A')) | (1UL << ('F' - 'A')) |
			       (1UL << ('D' - 'A'));
	char isa_lower[32], isa_short[32], model[64];
	const char *prefix;
	size_t i, lpos, spos;
	phandle_t ph;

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
		else if (marchid == 7UL)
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
	set_property(ph, "riscv,isa", isa_lower, strlen(isa_lower) + 1);
	set_int_property(ph, "mvendorid", (u32)mvendorid);
	set_int_property(ph, "marchid", (u32)marchid);
	set_int_property(ph, "mimpid", (u32)mimpid);
}
