/*
 * Report exceptions on ARM64
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "asm/types.h"
#include "kernel/kernel.h"
#include "libopenbios/bindings.h"
#include "arch.h"
#include "../../kernel/vtf_image.h"

void arm64_exception(const uint64_t *x, unsigned long vector);

static const char *exception_name(unsigned int class)
{
	switch (class) {
	case 0x00:
		return "undefined instruction";
	case 0x07:
		return "floating point disabled";
	case 0x15:
		return "svc";
	case 0x16:
		return "hvc";
	case 0x17:
		return "smc";
	case 0x18:
		return "trapped system register";
	case 0x20:
	case 0x21:
		return "instruction abort";
	case 0x22:
		return "pc alignment fault";
	case 0x24:
	case 0x25:
		return "data abort";
	case 0x26:
		return "sp alignment fault";
	case 0x3c:
		return "brk";
	default:
		return "exception";
	}
}

/* Vectors come in groups of four: synchronous, IRQ, FIQ, SError */
void arm64_exception(const uint64_t *x, unsigned long vector)
{
	static const char * const kind[] = { NULL, "IRQ", "FIQ", "SError" };
	unsigned long esr, elr, far, spsr;
	static int again;
	int i;

	if (again++)
		return;
	if (arm64_current_el() == 2) {
		__asm__("mrs %0, esr_el2" : "=r"(esr));
		__asm__("mrs %0, elr_el2" : "=r"(elr));
		__asm__("mrs %0, far_el2" : "=r"(far));
		__asm__("mrs %0, spsr_el2" : "=r"(spsr));
	} else {
		__asm__("mrs %0, esr_el1" : "=r"(esr));
		__asm__("mrs %0, elr_el1" : "=r"(elr));
		__asm__("mrs %0, far_el1" : "=r"(far));
		__asm__("mrs %0, spsr_el1" : "=r"(spsr));
	}

	printk("\nUnexpected %s @ %016lx - Halting\n",
	       vector & 3 ? kind[vector & 3] : exception_name(esr >> 26 & 63),
	       elr);
	printk("esr: %08lx far: %016lx spsr: %08lx vector: %ld\n",
	       esr, far, spsr, vector);
	for (i = 0; i < 32; i++)
		printk("%s%d: %016lx%s", i < 10 ? " x" : "x", i,
		       (unsigned long)x[i], i % 4 == 3 ? "\n" : " ");
	vtf_dump_state(far, elr, x[30]);
}
