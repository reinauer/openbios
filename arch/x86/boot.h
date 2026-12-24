/* tag: openbios loader prototypes for x86
 *
 * Copyright (C) 2004-2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

/* linux_load.c */
extern unsigned long x86_heap_phys_base;
void x86_bzimage_init(void);
unsigned int x86_bzimage_go(void);

