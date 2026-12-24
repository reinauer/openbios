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

/* Provided by the board */
void board_early_console_init(void);
unsigned long board_find_dtb(void);		/* if boot_arg is 0 */
void board_memmap_init(struct sys_info *info);	/* if nothing else knows */
void board_init(struct sys_info *info);
void board_power_off(void);
void board_reset_all(void);

#endif /* _H_LIBOPENBIOS_STARTUP */
