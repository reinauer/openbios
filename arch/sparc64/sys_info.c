#include "config.h"
#include "kernel/kernel.h"
#include "libopenbios/sys_info.h"
#include "context.h"
#include "boot.h"

#define printf printk
#ifdef CONFIG_DEBUG_BOOT
#define debug printk
#else
#define debug(x...)
#endif

uint64_t qemu_mem_size;
unsigned long va_shift;

void collect_multiboot_info(struct sys_info *);

void collect_sys_info(struct sys_info *info)
{
    int i;
    unsigned long long total __attribute__((unused)) = 0; /* for debug() */
    struct memrange *mmap;

    info->boot_arg = boot_ctx->param[0];
    debug("boot arg = %#lx\n", info->boot_arg);

    collect_multiboot_info(info);

    if (!info->n_memranges)
	memmap_add(info, 0, qemu_mem_size, MEMRANGE_RAM);

    debug("\n");
    mmap=info->memrange;
    for (i = 0; i < info->n_memranges; i++) {
	debug("%08lx-", (long)mmap[i].base);
	debug("%08lx\n", (long)mmap[i].base + (long)mmap[i].size);
	total += mmap[i].size;
    }
    debug("RAM %ld MB\n", (long)total >> 20);
}
