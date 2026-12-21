/*
 *   Creation Date: <2003/12/23 00:28:05 samuel>
 *   Time-stamp: <2003/12/28 19:43:41 samuel>
 *
 *	<init.c>
 *
 *	Module intialization
 *
 *   Copyright (C) 2003 Samuel Rydh (samuel@ibrium.se)
 *
 *   This program is free software; you can redistribute it and/or
 *   modify it under the terms of the GNU General Public License
 *   version 2
 *
 */

#include "config.h"
#include "kernel/kernel.h"
#include "libopenbios/bindings.h"
#include "packages.h"

static void
init_fcode_package(const char *name)
{
	feval("active-package \" /packages\" find-device new-device");
	push_str(name);
	feval("eval-fcode-module finish-device active-package!");
}

void
modules_init( void )
{
#ifdef CONFIG_CMDLINE
	init_fcode_package("cmdline");
#endif
#ifdef CONFIG_DEBLOCKER
	init_fcode_package("deblocker");
#endif
#ifdef CONFIG_DISK_LABEL
	init_fcode_package("disk-label");
#endif
#ifdef CONFIG_HFSP
	init_fcode_package("hfsplus-file-system");
#endif
#ifdef CONFIG_HFS
	init_fcode_package("hfs-file-system");
#endif
#ifdef CONFIG_EXT2
	init_fcode_package("ext2-file-system");
#endif
#ifdef CONFIG_ISO9660
	init_fcode_package("iso9660-file-system");
#endif
#ifdef CONFIG_FAT
	init_fcode_package("fat-file-system");
#endif
#ifdef CONFIG_EXFAT
	init_fcode_package("exfat-file-system");
#endif
#ifdef CONFIG_UFS
	init_fcode_package("ufs-file-system");
#endif
#ifdef CONFIG_AFFS
	init_fcode_package("affs-file-system");
#endif
#ifdef CONFIG_NTFS
	init_fcode_package("ntfs-file-system");
#endif
#ifdef CONFIG_GRUBFS
	grubfs_init();
#endif
#ifdef CONFIG_MAC_PARTS
	init_fcode_package("mac-parts");
#endif
#ifdef CONFIG_GPT_PARTS
	init_fcode_package("gpt-parts");
#endif
#ifdef CONFIG_MBR_PARTS
	init_fcode_package("mbr-parts");
#endif
#ifdef CONFIG_SUN_PARTS
	init_fcode_package("sun-parts");
#endif
#ifdef CONFIG_LOADER_ELF
	init_fcode_package("elf-loader");
#endif
#ifdef CONFIG_LOADER_AOUT
	init_fcode_package("aout-loader");
#endif
#ifdef CONFIG_LOADER_XCOFF
	init_fcode_package("xcoff-loader");
#endif
#ifdef CONFIG_LOADER_BOOTINFO
	init_fcode_package("bootinfo-loader");
#endif
#ifdef CONFIG_LOADER_BOOTCODE
	init_fcode_package("bootcode-loader");
#endif
#ifdef CONFIG_LOADER_FCODE
	init_fcode_package("fcode-loader");
#endif
#ifdef CONFIG_LOADER_FORTH
	init_fcode_package("forth-loader");
#endif
#ifdef CONFIG_LOADER_PREP
	init_fcode_package("prep-loader");
#endif

}
