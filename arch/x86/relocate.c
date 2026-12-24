/* Choose where the firmware image moves to
 *
 * 2003-07 by SONE Takeshi
 */

#include "config.h"
#include "libopenbios/sys_info.h"
#include "relocate.h"

/* The image moves by whole pages, so memory that is aligned for a device at
 * its virtual address is also aligned at its physical address */
#define ALIGNMENT 4096UL

/* Return the highest address below 4 GiB that has room for the image and
 * does not overlap its current location, or 0 */
unsigned long relocate_target(const struct sys_info *info,
			      unsigned long prog_addr, unsigned long prog_size)
{
    int i;
    unsigned long addr, new_base;
    unsigned long long segsize;

    new_base = 0;
    for (i = 0; i < info->n_memranges; i++) {
	if (info->memrange[i].type != MEMRANGE_RAM ||
	    info->memrange[i].base >= 1ULL<<32)
	    continue;
	segsize = info->memrange[i].size;
	if (info->memrange[i].base + segsize > 1ULL<<32)
	    segsize = (1ULL<<32) - info->memrange[i].base;
	if (segsize < prog_size+ALIGNMENT)
	    continue;
	addr = info->memrange[i].base + segsize - prog_size;
	addr -= (addr - prog_addr) & (ALIGNMENT-1);
	if (addr >= prog_addr && addr < prog_addr + prog_size)
	    continue;
	if (prog_addr >= addr && prog_addr < addr + prog_size)
	    continue;
	if (addr > new_base)
	    new_base = addr;
    }
    return new_base;
}
