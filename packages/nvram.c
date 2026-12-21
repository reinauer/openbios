/*
 *   Creation Date: <2003/12/01 00:26:13 samuel>
 *   Time-stamp: <2004/01/07 19:59:53 samuel>
 *
 *	<nvram.c>
 *
 *	Thin architecture NVRAM hardware bridge for the FCode nvram module
 *
 *   Copyright (C) 2003, 2004 Samuel Rydh (samuel@ibrium.se)
 *   Copyright (C) 2026 Stefan Reinauer
 *
 *   This program is free software; you can redistribute it and/or
 *   modify it under the terms of the GNU General Public License
 *   version 2
 *
 */

#include "config.h"
#include "libopenbios/bindings.h"
#include "arch/common/nvram.h"
#include "packages/nvram.h"

static int nvram_fcode_loaded = 0;

/* ( -- size ) */
static void
forth_arch_nvram_size(void)
{
	PUSH(arch_nvram_size());
}

/* ( buf -- ) */
static void
forth_arch_nvram_get(void)
{
	char *buf = (char *)cell2pointer(POP());
	arch_nvram_get(buf);
}

/* ( buf -- ) */
static void
forth_arch_nvram_put(void)
{
	char *buf = (char *)cell2pointer(POP());
	arch_nvram_put(buf);
}

static void
nvram_ensure_fcode(void)
{
	if (nvram_fcode_loaded)
		return;
	nvram_fcode_loaded = 1;

	feval("active-package device-end");
	bind_func("(arch-nvram-size)", forth_arch_nvram_size);
	bind_func("(arch-nvram-get)", forth_arch_nvram_get);
	bind_func("(arch-nvram-put)", forth_arch_nvram_put);

	feval("\" /packages\" find-device new-device "
	      "\" nvram\" eval-fcode-module finish-device active-package!");
}

void
update_nvram(void)
{
	nvram_ensure_fcode();
	fword("(update-nvram)");
}

void
nvconf_init(void)
{
	nvram_ensure_fcode();
	fword("(nvconf-init)");
}

phandle_t
nvram_init(const char *path)
{
	phandle_t ph;

	nvram_ensure_fcode();

	push_str(path);
	fword("find-device");
	fword("new-device");
	feval("\" nvram\" eval-fcode-module");
	ph = get_cur_dev();
	fword("finish-device");

	return ph;
}
