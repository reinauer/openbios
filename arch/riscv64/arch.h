/*
 * RISC-V 64-bit CPU / board interface declarations
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#ifndef RISCV64_ARCH_H
#define RISCV64_ARCH_H

#include "libopenbios/sys_info.h"

extern unsigned long riscv64_boot_hartid;
extern unsigned long riscv64_boot_arg;

void board_early_console_init(void);
void board_heap_init(void);
void board_init(struct sys_info *info);
void board_power_off(void);
void board_reset_all(void);
unsigned long long board_get_msecs(void);

int openbios(void);

#endif
