#ifndef SYS_INFO_H
#define SYS_INFO_H

#include "libopenbios/coreboot_tables.h"
#include "libopenbios/memmap.h"

/* Information collected from firmware/bootloader */

struct sys_info {
    /* Values passed by bootloader */
    unsigned long boot_type;
    unsigned long boot_data;
    unsigned long boot_arg;

    const char *firmware; /* "PCBIOS", "coreboot", etc. */
    const char *command_line; /* command line given to us */

    /* memory map */
    int n_memranges;
    struct memrange memrange[MEMMAP_MAX];
    unsigned long *dict_start;
    unsigned long *dict_end;
    cell dict_limit;
    ucell *dict_last;

    /* Parsed coreboot table info (when booted as a coreboot payload) */
    struct coreboot_info cb;
#ifdef CONFIG_OF_HYPE
    unsigned long module_base, module_size;
#endif
};

extern void *elf_boot_notes;
extern struct sys_info sys_info;

void collect_elfboot_info(struct sys_info *info);

/* Our name and version. I want to see single instance of these in the image */
extern const char *program_name, *program_version;

#define LOADER_NOT_SUPPORT 0xbadf11e

#endif /* SYS_INFO_H */
