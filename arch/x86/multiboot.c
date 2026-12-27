/* Support for Multiboot */

#include "config.h"
#include "asm/io.h"
#include "libopenbios/sys_info.h"
#include "multiboot.h"

#ifdef CONFIG_DEBUG_BOOT
#define debug printk
#else
#define debug(x...)
#endif

struct mbheader {
    unsigned int magic, flags, checksum;
};

const struct mbheader multiboot_header
	__attribute__((section (".hdr"))) =
{
    MULTIBOOT_HEADER_MAGIC,
    MULTIBOOT_HEADER_FLAGS,
    -(MULTIBOOT_HEADER_MAGIC + MULTIBOOT_HEADER_FLAGS)
};

/* Multiboot information structure, provided by loader to us */

struct multiboot_mmap {
	unsigned entry_size;
	unsigned base_lo, base_hi;
	unsigned size_lo, size_hi;
	unsigned type;
};

#define MULTIBOOT_MEM_VALID       0x01
#define MULTIBOOT_BOOT_DEV_VALID  0x02
#define MULTIBOOT_CMDLINE_VALID   0x04
#define MULTIBOOT_MODS_VALID      0x08
#define MULTIBOOT_AOUT_SYMS_VALID 0x10
#define MULTIBOOT_ELF_SYMS_VALID  0x20
#define MULTIBOOT_MMAP_VALID      0x40

void collect_multiboot_info(struct sys_info *info);
void collect_multiboot_info(struct sys_info *info)
{
    struct multiboot_info *mbinfo;
    struct multiboot_mmap *mbmem;
    unsigned mbaddr;
    module_t *mod;

    if (info->boot_type != 0x2BADB002)
	return;

    debug("Using Multiboot information at %#lx\n", info->boot_data);

    mbinfo = phys_to_virt(info->boot_data);

#ifdef CONFIG_OF_HYPE
    if (mbinfo->mods_count == 2) {
        mod = (module_t *)(unsigned long)mbinfo->mods_addr + 1;
        if (mod->mod_end > mod->mod_start) {
            info->module_base = mod->mod_start;
            info->module_size = mod->mod_end - mod->mod_start;
        }
    } else
#endif
    if (mbinfo->mods_count != 1) {
	    printk("multiboot: no dictionary\n");
	    return;
    }

    mod = (module_t *)(unsigned long)mbinfo->mods_addr;
    info->dict_start=(unsigned long *)(unsigned long)mod->mod_start;
    info->dict_end=(unsigned long *)(unsigned long)mod->mod_end;
    debug("multiboot: dictionary at %p-%p\n",
		    info->dict_start, info->dict_end);

    if (mbinfo->flags & MULTIBOOT_MMAP_VALID) {
	unsigned mbend = mbinfo->mmap_addr + mbinfo->mmap_length;
	int ram_ranges = 0;

	info->n_memranges = 0;
	for (mbaddr = mbinfo->mmap_addr; mbaddr < mbend;
	     mbaddr += mbmem->entry_size + 4) {
	    mbmem = phys_to_virt(mbaddr);
	    debug("%08x%08x %08x%08x (%d)\n",
		    mbmem->base_hi,
		    mbmem->base_lo,
		    mbmem->size_hi,
		    mbmem->size_lo,
		    mbmem->type);
	    if (mbmem->type == 1)
		ram_ranges++;
	    memmap_add(info,
		    mbmem->base_lo + ((unsigned long long)mbmem->base_hi << 32),
		    mbmem->size_lo + ((unsigned long long)mbmem->size_hi << 32),
		    memmap_e820_type(mbmem->type));
	}
	/* simple sanity check - there should be at least 2 RAM segments
	 * (base 640k and extended) */
	if (ram_ranges >= 2)
	    return;

	printk("Multiboot mmap is broken\n");
	/* fall back to mem_lower/mem_upper */
    }

    if (mbinfo->flags & MULTIBOOT_MEM_VALID) {
	info->n_memranges = 0;
	memmap_add(info, 0, (unsigned long long)mbinfo->mem_lower << 10,
		MEMRANGE_RAM);
	memmap_add(info, 1 << 20, (unsigned long long)mbinfo->mem_upper << 10,
		MEMRANGE_RAM);
	return;
    }

    printk("Can't get memory information from Multiboot\n");
}
