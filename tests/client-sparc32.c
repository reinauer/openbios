/*
 * A program for the tests that calls the sparc32 firmware like a kernel
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 *
 * It has page tables of its own, without the addresses of the firmware that
 * Linux leaves out, fef00000 to ffbfffff. The machine code is in image.py, made
 * with
 *
 *   sparc-elf-gcc -mcpu=v8 -Os -ffreestanding -fno-toplevel-reorder -nostdlib
 *                 -Wl,-Ttext=0x4000 -o client.elf client-sparc32.c
 *   sparc-elf-objcopy -O binary client.elf client.bin
 */

#include "../arch/sparc32/openprom.h"

typedef unsigned int u32;

/* Free memory behind the program, where addresses are physical ones */
#define CONTEXTS	((u32 *)0x40000)
#define LEVEL1		((u32 *)0x50000)
#define LEVEL2		((u32 *)0x50400)	/* for fe000000 and ff000000 */

#define PMD_SHIFT	18
#define POINTER(p)	(((u32)(p) >> 4) | 1)

static u32 phys(u32 address)
{
	u32 value;

	asm volatile("lda [%1] 0x20, %0" : "=r"(value) : "r"(address));
	return value;
}

static u32 table(u32 entry)
{
	return (entry & ~3) << 4;
}

static u32 length(const char *s)
{
	u32 n = 0;

	while (s[n])
		n++;
	return n;
}

/* A stack of its own, nothing of the firmware in the register windows, and
 * interrupts from level 14 on */
asm(".section .text.startup; .globl _start; _start:"
    "mov %o0, %g2; rd %psr, %g1; andn %g1, 0xf1f, %g1; wr %g1, 0xd00, %psr;"
    "nop; nop; nop; wr %g0, 2, %wim; nop; nop; nop;"
    "set 0x60000 - 96, %sp; clr %fp; ba main; mov %g2, %o0; .text");

void main(struct linux_romvec *rom)
{
	const struct linux_nodeops *ops = rom->pv_nodeops;
	u32 firmware, root, i, j, va, ticks;
	const char *name;
	char value[64];
	int node;

	asm volatile("lda [%1] 4, %0" : "=r"(firmware) : "r"(0x100));
	root = table(phys(firmware << 4));
	for (i = 0; i < 256; i++)
		LEVEL1[i] = phys(root + 4 * i);
	for (i = 0; i < 2; i++) {
		for (j = 0; j < 64; j++) {
			va = ((254 + i) << 24) | (j << PMD_SHIFT);
			LEVEL2[64 * i + j] =
				(LEVEL1[254 + i] & 3) != 1 ||
				(va >= 0xfef00000 && va < 0xffc00000) ? 0 :
				phys(table(LEVEL1[254 + i]) + 4 * j);
		}
		LEVEL1[254 + i] = POINTER(LEVEL2 + 64 * i);
	}
	CONTEXTS[0] = POINTER(LEVEL1);
	/* The interrupts of the firmware have to work, too */
	asm volatile("sta %0, [%1] 4; sta %%g0, [%2] 3" : :
		     "r"((u32)CONTEXTS >> 4), "r"(0x100), "r"(0x400) :
		     "memory");

	rom->pv_putstr("own tables|", 11);
	node = ops->no_child(ops->no_nextnode(0));
	name = ops->no_nextprop(node, "");
	rom->pv_v2devops.v2_dev_write(*rom->pv_v2bootargs.fd_stdout,
				      (char *)name, length(name));
	rom->pv_putstr("|", 1);
	for (i = ops->no_nextnode(0); i; i = ops->no_child(i)) {
		j = ops->no_proplen(i, "name");
		if (j < sizeof(value)) {
			ops->no_getprop(i, "name", value);
			rom->pv_putstr(value, j - 1);
		}
		rom->pv_putstr("|", 1);
	}
	rom->pv_fortheval.v2_eval("d# 123 .d", 0, 0, 0, 0, 0);
	/* Wait for a tick with these page tables */
	ticks = *rom->pv_ticks;
	for (i = 0; i < 100000000 && ticks == *rom->pv_ticks; i++)
		;
	rom->pv_putstr(ticks == *rom->pv_ticks ? "|no ticks|end|" :
		       "|ticks|end|", ticks == *rom->pv_ticks ? 14 : 11);
	/* The user can continue with "go" */
	rom->pv_abort();
	rom->pv_putstr("back|", 5);
	rom->pv_halt();
}
