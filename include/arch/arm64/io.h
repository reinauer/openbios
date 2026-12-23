/* tag: ARM 64-bit MMIO and address helpers
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#ifndef _ASM_IO_H
#define _ASM_IO_H

#include "asm/types.h"

extern char _start, _end;
extern unsigned long virt_offset;

#define phys_to_virt(phys) ((void *)((uintptr_t)(phys) - virt_offset))
#define virt_to_phys(virt) ((uintptr_t)(virt) + virt_offset)

#if !defined(BOOTSTRAP) && !defined(CONFIG_HOST_UNIX)
static inline u8 inb(unsigned long addr)
{
	return *(volatile u8 *)(uintptr_t)addr;
}

static inline u16 inw(unsigned long addr)
{
	return *(volatile u16 *)(uintptr_t)addr;
}

static inline u32 inl(unsigned long addr)
{
	return *(volatile u32 *)(uintptr_t)addr;
}

static inline void outb(u8 val, unsigned long addr)
{
	*(volatile u8 *)(uintptr_t)addr = val;
}

static inline void outw(u16 val, unsigned long addr)
{
	*(volatile u16 *)(uintptr_t)addr = val;
}

static inline void outl(u32 val, unsigned long addr)
{
	*(volatile u32 *)(uintptr_t)addr = val;
}
#else /* BOOTSTRAP || CONFIG_HOST_UNIX */
#ifdef FCOMPILER
#define inb(reg) ((u8)0xff)
#define inw(reg) ((u16)0xffff)
#define inl(reg) ((u32)0xffffffff)
#define outb(val, reg) do {} while (0)
#define outw(val, reg) do {} while (0)
#define outl(val, reg) do {} while (0)
#else
extern u8 inb(u32 reg);
extern u16 inw(u32 reg);
extern u32 inl(u32 reg);
extern void insw(u32 reg, void *addr, unsigned long count);
extern void outb(u8 val, u32 reg);
extern void outw(u16 val, u32 reg);
extern void outl(u32 val, u32 reg);
extern void outsw(u32 reg, const void *addr, unsigned long count);
#endif
#endif

#endif
