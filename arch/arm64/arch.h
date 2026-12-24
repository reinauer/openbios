/*
 * ARM64 CPU / board interface declarations
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#ifndef ARM64_ARCH_H
#define ARM64_ARCH_H

#include "libopenbios/sys_info.h"

extern unsigned long arm64_boot_arg;

void board_early_console_init(void);
void board_heap_init(void);
unsigned long board_find_dtb(void);
void board_init(struct sys_info *info);
void board_power_off(void);
void board_reset_all(void);

int openbios(void);

#endif
