/*
 * What the starter for sun4m machines knows about the hardware
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#ifndef _SPARC32_ROM_SUN4M_H
#define _SPARC32_ROM_SUN4M_H

/* Where this program runs, after it has left the ROM */
#define RAM_START	0x4000

/* Who may use the SBus for DMA: five slots in the bits 16 to 20, SCSI and
 * Ethernet in bit 21. Nobody, after power-on. Without bit 21 both work alone,
 * but the machine stops when they use the bus at the same time. */
#define SBUS_ARBITER	0x10002000
#define SBUS_ALL	0x003f0000

/* On the board */
#define AUXIO		0x71900000
#define COUNTER		0x71d10004	/* bit 9 changes every 500 ns */
#define INTR_MASK_SET	0x71e1000c
#define INTR_MASK_ALL	0xffffffff
#define RESET_STATUS	0x71f00000

/* The processor control register of the microSPARC-II */
#define PCR_EN		0x00000001	/* MMU */
#define PCR_DE		0x00000100	/* data cache */
#define PCR_IE		0x00000200	/* instruction cache */
#define PCR_RC_SHIFT	10		/* memory refresh */
#define PCR_AC		0x00008000	/* caches without the MMU */
#define PCR_PC		0x00020000	/* odd parity */
/* These, no fault, store allocate, boot mode and parity enable */
#define PCR_CLEAR	0x0006ff83

#define MMU_CONTEXTS	0x100
#define MMU_CONTEXT	0x200
#define FLUSH_ALL	0x400

#define ICACHE_SIZE	0x4000
#define ICACHE_LINE	0x20
#define DCACHE_SIZE	0x2000
#define DCACHE_LINE	0x10

#define SPIN_CYCLES	128

#endif
