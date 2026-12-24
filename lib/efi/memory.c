/*
 * UEFI memory services
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libc/string.h"
#include "libopenbios/bindings.h"
#include "libopenbios/memmap.h"
#include "libopenbios/sys_info.h"
#include "efi.h"

/* Memory below this is preferred, some devices cannot reach more */
#define LOW_LIMIT	(1ULL << 32)

/* RISC-V code reaches 2 GiB in each direction, and RAM starts at 2 GiB there.
 * GRUB takes its heap from the top of RAM and needs to be near it. */
#ifdef CONFIG_RISCV64
#define PREFER_LOW	0
#else
#define PREFER_LOW	1
#endif

/* Nothing is allocated above the memory that is mapped */
static uint64_t mapped_limit;

#define MAX_REGIONS	512

struct region {
	uint64_t start;		/* page numbers */
	uint64_t end;
	uint32_t type;
};

/* Sorted by address, without overlaps. Neighbours of the same type are
 * merged. */
static struct region regions[MAX_REGIONS];
static unsigned int n_regions;
static efi_uintn_t map_key;

static void remove_region(unsigned int i)
{
	n_regions--;
	memmove(&regions[i], &regions[i + 1],
		(n_regions - i) * sizeof(regions[0]));
}

static void insert_region(unsigned int i, uint64_t start, uint64_t end,
			  uint32_t type)
{
	memmove(&regions[i + 1], &regions[i],
		(n_regions - i) * sizeof(regions[0]));
	regions[i].start = start;
	regions[i].end = end;
	regions[i].type = type;
	n_regions++;
}

/* Change the type of pages that lie within region i */
static efi_status_t set_type(unsigned int i, uint64_t start, uint64_t end,
			     uint32_t type)
{
	struct region old = regions[i];

	/* A split adds up to two regions */
	if (n_regions + 2 > MAX_REGIONS)
		return EFI_OUT_OF_RESOURCES;

	if (old.end > end)
		insert_region(i + 1, end, old.end, old.type);
	regions[i].start = start;
	regions[i].end = end;
	regions[i].type = type;
	if (old.start < start)
		insert_region(i++, old.start, start, old.type);

	if (i + 1 < n_regions && regions[i + 1].type == type &&
	    regions[i + 1].start == end) {
		regions[i].end = regions[i + 1].end;
		remove_region(i + 1);
	}
	if (i > 0 && regions[i - 1].type == type && regions[i - 1].end == start) {
		regions[i - 1].end = regions[i].end;
		remove_region(i);
	}
	map_key++;
	return EFI_SUCCESS;
}

/* Registers that the runtime services need */
static uint64_t runtime_mmio[2];
static unsigned int n_runtime_mmio;

static int find_region(uint64_t start, uint64_t end)
{
	unsigned int i;

	for (i = 0; i < n_regions; i++)
		if (start >= regions[i].start && end <= regions[i].end)
			return i;
	return -1;
}

static uint32_t region_type(enum memrange_type type)
{
	switch (type) {
	case MEMRANGE_RAM:
		return EFI_CONVENTIONAL_MEMORY;
	case MEMRANGE_FIRMWARE:
		return EFI_BOOT_SERVICES_DATA;
	case MEMRANGE_ACPI:
		return EFI_ACPI_RECLAIM_MEMORY;
	case MEMRANGE_ACPI_NVS:
		return EFI_ACPI_MEMORY_NVS;
	case MEMRANGE_MMIO:
		return EFI_MEMORY_MAPPED_IO;
	case MEMRANGE_UNUSABLE:
		return EFI_UNUSABLE_MEMORY;
	default:
		return EFI_RESERVED_MEMORY;
	}
}

/* A cleared page for page tables, or NULL */
static void *alloc_table(void)
{
	uint64_t page;

	if (efi_allocate_pages(EFI_ALLOCATE_ANY_PAGES, EFI_BOOT_SERVICES_DATA, 1,
			       &page) != EFI_SUCCESS)
		return NULL;
	return memset((void *)page, 0, EFI_PAGE_SIZE);
}

/* The memory map has byte granularity. A page that is shared by several
 * ranges gets the type of the least usable one, which has the highest
 * number. */
void efi_memory_init(void)
{
	const struct memrange *r = sys_info.memrange;
	int n = sys_info.n_memranges;
	uint64_t end;
	int i;

	n_regions = 0;
	for (i = 0; i < n; i++) {
		uint64_t start = r[i].base >> EFI_PAGE_SHIFT;
		uint32_t type = region_type(r[i].type);
		struct region *last;

		end = ((r[i].base + r[i].size - 1) >> EFI_PAGE_SHIFT) + 1;
		if (r[i].type == MEMRANGE_RAM) {
			/* Pages that are RAM only in part are not usable */
			start = (r[i].base + EFI_PAGE_SIZE - 1) >> EFI_PAGE_SHIFT;
			end = (r[i].base + r[i].size) >> EFI_PAGE_SHIFT;
		}
		last = n_regions ? &regions[n_regions - 1] : NULL;
		if (last && last->end > start) {
			if (i && r[i].type > r[i - 1].type) {
				last->end = start;
				if (last->start == last->end)
					n_regions--;
			} else {
				start = last->end;
			}
		}
		if (start >= end)
			continue;
		last = n_regions ? &regions[n_regions - 1] : NULL;
		if (last && last->end == start && last->type == type)
			last->end = end;
		else if (n_regions < MAX_REGIONS)
			insert_region(n_regions, start, end, type);
	}
	map_key++;

	mapped_limit = LOW_LIMIT;
	for (end = 0, i = 0; i < (int)n_regions; i++)
		if (regions[i].type == EFI_CONVENTIONAL_MEMORY)
			end = regions[i].end << EFI_PAGE_SHIFT;
	if (end > LOW_LIMIT)
		mapped_limit = arch_efi_map_memory(end, alloc_table);
}

efi_uintn_t efi_memory_map_key(void)
{
	return map_key;
}

/* Take free memory at a fixed address, given in bytes */
efi_status_t efi_reserve(uint64_t base, uint64_t size, uint32_t type)
{
	uint64_t memory = base & ~(uint64_t)(EFI_PAGE_SIZE - 1);

	return efi_allocate_pages(EFI_ALLOCATE_ADDRESS, type,
				  EFI_PAGES(base + size - memory), &memory);
}

/* Allocate between two page numbers, from the top down */
static efi_status_t allocate_below(uint64_t bottom, uint64_t limit, uint32_t type,
				   efi_uintn_t pages, uint64_t *memory)
{
	efi_status_t status;
	int i;

	for (i = n_regions - 1; i >= 0; i--) {
		uint64_t first = regions[i].start > bottom ? regions[i].start : bottom;
		uint64_t end = regions[i].end < limit ? regions[i].end : limit;

		if (regions[i].type != EFI_CONVENTIONAL_MEMORY ||
		    end < first + pages)
			continue;
		status = set_type(i, end - pages, end, type);
		if (status == EFI_SUCCESS)
			*memory = (end - pages) << EFI_PAGE_SHIFT;
		return status;
	}
	return EFI_OUT_OF_RESOURCES;
}

efi_status_t EFIAPI efi_allocate_pages(uint32_t how, uint32_t type,
				       efi_uintn_t pages, uint64_t *memory)
{
	uint64_t limit = mapped_limit >> EFI_PAGE_SHIFT;
	uint64_t low = LOW_LIMIT >> EFI_PAGE_SHIFT;
	uint64_t start;
	efi_status_t status;
	int i;

	if (!memory || how > EFI_ALLOCATE_ADDRESS ||
	    type == EFI_CONVENTIONAL_MEMORY || type == EFI_PERSISTENT_MEMORY ||
	    type == EFI_UNACCEPTED_MEMORY ||
	    (type >= EFI_MAX_MEMORY_TYPE && type < 0x70000000))
		return EFI_INVALID_PARAMETER;
	if (!pages)
		return EFI_INVALID_PARAMETER;
	if (pages > limit)
		return how == EFI_ALLOCATE_ADDRESS ? EFI_NOT_FOUND
						   : EFI_OUT_OF_RESOURCES;

	if (how == EFI_ALLOCATE_ADDRESS) {
		if (*memory & (EFI_PAGE_SIZE - 1))
			return EFI_NOT_FOUND;
		start = *memory >> EFI_PAGE_SHIFT;
		i = find_region(start, start + pages);
		if (i < 0 || regions[i].type != EFI_CONVENTIONAL_MEMORY)
			return EFI_NOT_FOUND;
		return set_type(i, start, start + pages, type);
	}

	if (how == EFI_ALLOCATE_MAX_ADDRESS &&
	    (*memory >> EFI_PAGE_SHIFT) < limit)
		limit = (*memory + 1) >> EFI_PAGE_SHIFT;

	if (!PREFER_LOW)
		low = limit;

	/* Page 0 stays free, it would look like NULL */
	status = allocate_below(1, limit < low ? limit : low, type, pages, memory);
	if (status != EFI_SUCCESS && limit > low)
		status = allocate_below(low, limit, type, pages, memory);
	return status;
}

efi_status_t EFIAPI efi_free_pages(uint64_t memory, efi_uintn_t pages)
{
	uint64_t start = memory >> EFI_PAGE_SHIFT;
	int i;

	if ((memory & (EFI_PAGE_SIZE - 1)) || !pages ||
	    pages > (mapped_limit >> EFI_PAGE_SHIFT))
		return EFI_INVALID_PARAMETER;
	i = find_region(start, start + pages);
	if (i < 0 || regions[i].type == EFI_CONVENTIONAL_MEMORY)
		return EFI_NOT_FOUND;
	return set_type(i, start, start + pages, EFI_CONVENTIONAL_MEMORY);
}

efi_status_t EFIAPI efi_get_memory_map(efi_uintn_t *size, efi_memory_desc_t *map,
				       efi_uintn_t *key, efi_uintn_t *desc_size,
				       uint32_t *desc_version)
{
	efi_uintn_t need = n_regions * sizeof(*map);
	efi_uintn_t have;
	unsigned int i, j;

	if (!size)
		return EFI_INVALID_PARAMETER;
	have = *size;
	*size = need;
	if (desc_size)
		*desc_size = sizeof(*map);
	if (desc_version)
		*desc_version = 1;
	if (have < need)
		return EFI_BUFFER_TOO_SMALL;
	if (!map)
		return EFI_INVALID_PARAMETER;

	for (i = 0; i < n_regions; i++) {
		map[i].type = regions[i].type;
		map[i].pad = 0;
		map[i].physical_start = regions[i].start << EFI_PAGE_SHIFT;
		map[i].virtual_start = 0;
		map[i].number_of_pages = regions[i].end - regions[i].start;
		switch (regions[i].type) {
		case EFI_RESERVED_MEMORY:
		case EFI_UNUSABLE_MEMORY:
			map[i].attribute = 0;
			break;
		case EFI_MEMORY_MAPPED_IO:
			map[i].attribute = EFI_MEMORY_UC;
			for (j = 0; j < n_runtime_mmio; j++)
				if (regions[i].start == runtime_mmio[j])
					map[i].attribute |= EFI_MEMORY_RUNTIME;
			break;
		case EFI_RUNTIME_SERVICES_CODE:
		case EFI_RUNTIME_SERVICES_DATA:
			map[i].attribute = EFI_MEMORY_WB | EFI_MEMORY_RUNTIME;
			break;
		default:
			map[i].attribute = EFI_MEMORY_UC | EFI_MEMORY_WC |
					   EFI_MEMORY_WT | EFI_MEMORY_WB;
			break;
		}
	}
	if (key)
		*key = map_key;
	return EFI_SUCCESS;
}

/* For pages that are allocated already */
void efi_set_memory_type(uint64_t memory, efi_uintn_t pages, uint32_t type)
{
	uint64_t start = memory >> EFI_PAGE_SHIFT;
	int i = find_region(start, start + pages);

	if (i >= 0)
		set_type(i, start, start + pages, type);
}

int efi_add_runtime_mmio(uint64_t addr, efi_uintn_t pages)
{
	uint64_t start = addr >> EFI_PAGE_SHIFT;
	unsigned int i = 0;

	while (i < n_regions && regions[i].end <= start)
		i++;
	if (n_regions == MAX_REGIONS ||
	    n_runtime_mmio == sizeof(runtime_mmio) / sizeof(runtime_mmio[0]) ||
	    (i < n_regions && regions[i].start < start + pages))
		return -1;
	insert_region(i, start, start + pages, EFI_MEMORY_MAPPED_IO);
	runtime_mmio[n_runtime_mmio++] = start;
	map_key++;
	return 0;
}

/*
 * Pool memory. Small requests are rounded up to a power of two and served
 * from one page at a time. Freed blocks go to a list for their size and
 * memory type. Everything else gets its own pages.
 */
#define POOL_MAGIC	0x6c6f6f50	/* "Pool" */
#define POOL_MIN_SHIFT	6
#define POOL_MAX_SHIFT	11
#define POOL_SIZES	(POOL_MAX_SHIFT - POOL_MIN_SHIFT + 1)

struct pool_header {
	uint32_t magic;
	uint32_t type;
	uint64_t pages;		/* 0 for small blocks */
	uint64_t shift;
	uint64_t pad;		/* keeps the data aligned to 16 bytes */
};

struct pool_free {
	struct pool_free *next;
};

static struct pool_free *pool_lists[EFI_MAX_MEMORY_TYPE][POOL_SIZES];

efi_status_t EFIAPI efi_allocate_pool(uint32_t type, efi_uintn_t size, void **buf)
{
	struct pool_header *hdr;
	uint64_t memory, offset;
	unsigned int shift = POOL_MIN_SHIFT;
	efi_uintn_t total = size + sizeof(*hdr);
	efi_status_t status;

	if (!buf)
		return EFI_INVALID_PARAMETER;
	if (total < size)
		return EFI_OUT_OF_RESOURCES;

	if (type >= EFI_MAX_MEMORY_TYPE || total > (1UL << POOL_MAX_SHIFT)) {
		status = efi_allocate_pages(EFI_ALLOCATE_ANY_PAGES, type,
					    EFI_PAGES(total), &memory);
		if (status != EFI_SUCCESS)
			return status;
		hdr = (struct pool_header *)memory;
		hdr->pages = EFI_PAGES(total);
		hdr->shift = 0;
	} else {
		struct pool_free **list;

		while ((1UL << shift) < total)
			shift++;
		list = &pool_lists[type][shift - POOL_MIN_SHIFT];
		if (!*list) {
			status = efi_allocate_pages(EFI_ALLOCATE_ANY_PAGES, type,
						    1, &memory);
			if (status != EFI_SUCCESS)
				return status;
			for (offset = 0; offset < EFI_PAGE_SIZE;
			     offset += 1UL << shift) {
				struct pool_free *f = (void *)(memory + offset);

				f->next = *list;
				*list = f;
			}
		}
		hdr = (struct pool_header *)*list;
		*list = (*list)->next;
		hdr->pages = 0;
		hdr->shift = shift;
	}
	hdr->magic = POOL_MAGIC;
	hdr->type = type;
	*buf = hdr + 1;
	return EFI_SUCCESS;
}

efi_status_t EFIAPI efi_free_pool(void *buf)
{
	struct pool_header *hdr = (struct pool_header *)buf - 1;
	struct pool_free *f, **list;

	if (!buf || hdr->magic != POOL_MAGIC)
		return EFI_INVALID_PARAMETER;
	hdr->magic = 0;
	if (hdr->pages)
		return efi_free_pages((uint64_t)hdr, hdr->pages);
	list = &pool_lists[hdr->type][hdr->shift - POOL_MIN_SHIFT];
	f = (struct pool_free *)hdr;
	f->next = *list;
	*list = f;
	return EFI_SUCCESS;
}

void *efi_alloc(efi_uintn_t size)
{
	void *p;

	if (efi_allocate_pool(EFI_BOOT_SERVICES_DATA, size, &p) != EFI_SUCCESS)
		return NULL;
	memset(p, 0, size);
	return p;
}

void efi_free(void *p)
{
	efi_free_pool(p);
}
