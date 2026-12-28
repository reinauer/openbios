#include "config.h"
#include "kernel/kernel.h"
#include "libopenbios/sys_info.h"
#include "openbios.h"

#ifdef CONFIG_DEBUG_BOOT
#define debug printk
#else
#define debug(x...)
#endif

void collect_builtin_dict(struct sys_info *);
void collect_multiboot_info(struct sys_info *);

void collect_sys_info(struct sys_info *info)
{
    int i;
    unsigned long long total = 0;
    struct memrange *mmap;

    debug("boot eax = %#lx\n", info->boot_type);
    debug("boot ebx = %#lx\n", info->boot_data);
    debug("boot arg = %#lx\n", info->boot_arg);

    collect_elfboot_info(info);
#ifdef CONFIG_COREBOOT
    collect_coreboot_info(info);
#endif
    collect_multiboot_info(info);
    collect_builtin_dict(info);

    if (!info->n_memranges) {
	printk("Can't get memory map from firmware. "
		"Using hardcoded default.\n");
	memmap_add(info, 0, 640*1024, MEMRANGE_RAM);
	memmap_add(info, 1024*1024, 31*1024*1024, MEMRANGE_RAM);
    }

#ifdef CONFIG_OF_HYPE
    if (info->module_size)
        memmap_add(info, info->module_base, info->module_size, MEMRANGE_FIRMWARE);
#endif
    debug("\n");
    mmap=info->memrange;
    for (i = 0; i < info->n_memranges; i++) {
	debug("%016Lx-", mmap[i].base);
	debug("%016Lx type %d\n", mmap[i].base+mmap[i].size, mmap[i].type);
	if (mmap[i].type == MEMRANGE_RAM)
	    total += mmap[i].size;
    }
    debug("RAM %Ld MB\n", (total + 512*1024) >> 20);
}
