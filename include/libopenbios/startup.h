/*
 * Interface of the startup code shared by arm, arm64 and riscv64
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#ifndef _H_LIBOPENBIOS_STARTUP
#define _H_LIBOPENBIOS_STARTUP

#include "asm/types.h"

struct sys_info;

/*
 * entry.S stores the loader's argument in boot_arg and calls openbios()
 * in lib/startup.c.
 */
extern unsigned long boot_arg;
int openbios(void);

/* Provided by the architecture */
void arch_start_program(uintptr_t entry);
/* Called once the memory map is known. The firmware has written only to its
 * own memory yet, which ends at used_end. */
void arch_memory_init(struct sys_info *info, void *used_end);

/* Provided by the board */
void board_early_console_init(void);
unsigned long board_find_dtb(void);		/* if boot_arg is 0 */
void board_memmap_init(struct sys_info *info);	/* if nothing else knows */
void board_init(struct sys_info *info);
void board_power_off(void);
void board_reset_all(void);

/*
 * Access 1, 2, 4 or 8 bytes. Returns -1 if this causes an exception: the
 * handler continues at arch_probe_fail when it finds the program counter
 * between arch_probe_start and arch_probe_end.
 */
int arch_probe_read(uintptr_t addr, int size, ucell *val);
int arch_probe_write(uintptr_t addr, int size, ucell val);

#endif /* _H_LIBOPENBIOS_STARTUP */
