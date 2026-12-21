/*
 *   Creation Date: <2010/06/25 20:00:00 mcayland>
 *   Time-stamp: <2010/06/25 20:00:00 mcayland>
 *
 *	<load.c>
 *
 *	C implementation of load
 *
 *   Copyright (C) 2010 Mark Cave-Ayland (mark.cave-ayland@siriusit.co.uk)
 *
 *   This program is free software; you can redistribute it and/or
 *   modify it under the terms of the GNU General Public License
 *   version 2
 *
 */

#include "config.h"
#include "kernel/kernel.h"
#include "libopenbios/bindings.h"
#include "libopenbios/initprogram.h"
#include "libopenbios/sys_info.h"
#include "libopenbios/load.h"

#ifdef CONFIG_LOADER_ELF
#include "libopenbios/elf_load.h"
#endif

#ifdef CONFIG_LOADER_AOUT
#include "libopenbios/aout_load.h"
#endif

#ifdef CONFIG_LOADER_XCOFF
#include "libopenbios/xcoff_load.h"
#endif


struct sys_info sys_info;
void *elf_boot_notes = NULL;

/* ( addr -- size ) */

void load(ihandle_t dev)
{
	/* Invoke the loaders on the specified device */
	ucell addr = POP();
#ifdef CONFIG_LOADER_ELF
	char *param;
#endif

#ifdef CONFIG_LOADER_ELF

	/* Grab the boot arguments */
	push_str("bootargs");
	push_str("/chosen");
	fword("(find-dev)");
	POP();
	fword("get-package-property");
	POP();
	param = pop_fstr_copy();

	if (elf_load(&sys_info, dev, param, &elf_boot_notes) != LOADER_NOT_SUPPORT) {
            feval("load-state >ls.file-size @");
            return;
        }
#endif

#ifdef CONFIG_LOADER_AOUT
	if (aout_load(&sys_info, dev) != LOADER_NOT_SUPPORT) {
            feval("load-state >ls.file-size @");
            return;
        }
#endif

#ifdef CONFIG_LOADER_XCOFF
	if (xcoff_load(dev) != LOADER_NOT_SUPPORT) {
            feval("load-state >ls.file-size @");
            return;
        }
#endif

	/* Delegate to registered FCode loaders (fcode, forth, bootcode, prep) */
	PUSH(addr);
	PUSH_ih(dev);
	feval("(fcode-load-dev)");
}
