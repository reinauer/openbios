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

extern unsigned long riscv64_boot_hartid;

unsigned long long board_get_msecs(void);
void riscv64_identify_cpu(void);

#endif
