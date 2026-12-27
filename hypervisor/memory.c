/* OF Hype memory. See COPYING. */
#include "internal.h"

/* Keep boot images, firmware and the low part of RAM out of the pool.
 * Reserve once in the physical map before Open Firmware publishes it. */
void reserve_pool(void)
{
	int i;

	if (sys_info.n_memranges > MEMMAP_MAX - 2)
		return;
	for (i = sys_info.n_memranges - 1; i >= 0; i--) {
		const struct memrange *r = &sys_info.memrange[i];
		uint64_t end = r->base + r->size;
		uint64_t start = r->base;
		uint64_t cap = end <= 256 * MIB ? 128 * MIB : 512 * MIB;

		if (r->type != MEMRANGE_RAM || start >= (1UL << 32))
			continue;
		if (end > (1UL << 32))
			end = 1UL << 32;
		end &= ~(MIB - 1);
		if (start < 64 * MIB)
			start = 64 * MIB;
		start = (start + MIB - 1) & ~(MIB - 1);
		if (end < start + 32 * MIB)
			continue;
		if (end - start > cap)
			start = end - cap;
#ifndef CONFIG_AMD64
		/* Niagara's largest TTE spans 4 MiB. */
		start = (start + 4 * MIB - 1) & ~(4 * MIB - 1);
		if (end < start + 32 * MIB)
			continue;
#endif
		memmap_add(&sys_info, start, end - start, MEMRANGE_FIRMWARE);
		pool = start;
		limit = end;
		return;
	}
}

uint8_t *hype_allocate(unsigned long size)
{
	uintptr_t base = pool;
	unsigned int i;

	while (base <= limit && size <= limit - base) {
		for (i = 0; i < DOMAINS; i++) {
			const struct domain *d = &domains[i];
			uintptr_t other = (uintptr_t)d->ram;

			if (d->state == FREE)
				continue;
			if (base < other + d->size &&
			    base + size > other) {
				base = other + d->size;
				break;
			}
			other = (uintptr_t)d->disk.image;
			if (other && base < other + d->disk.sectors * 512 &&
			    base + size > other) {
				base = other + d->disk.sectors * 512;
				break;
			}
		}
		if (i == DOMAINS)
			return (uint8_t *)base;
#ifndef CONFIG_AMD64
		/* A RAM disk between domains may end on a smaller boundary. */
		base = (base + 4 * MIB - 1) & ~(4 * MIB - 1);
#endif
	}
	return NULL;
}
