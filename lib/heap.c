/*
 * Unified address-ordered coalescing/splitting firmware heap allocator
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libc/string.h"
#include "libopenbios/bindings.h"
#include "libopenbios/heap.h"
#ifdef CONFIG_OFMEM
#include "libopenbios/ofmem.h"
#endif

typedef struct heap_block {
	struct heap_block *next;
	ucell size; /* total block size including this header */
} heap_block_t;

#ifdef CONFIG_OFMEM_MALLOC_ALIGN
#define HEAP_CFG_ALIGN ((size_t)(CONFIG_OFMEM_MALLOC_ALIGN))
#else
#define HEAP_CFG_ALIGN sizeof(ucell)
#endif

#define HEAP_MIN_ALIGN (HEAP_CFG_ALIGN > sizeof(ucell) ? HEAP_CFG_ALIGN : sizeof(ucell))
#define HEAP_HDR_SIZE  ((sizeof(heap_block_t) + HEAP_MIN_ALIGN - 1) & ~(HEAP_MIN_ALIGN - 1))
#define HEAP_MIN_BLOCK (HEAP_HDR_SIZE + HEAP_MIN_ALIGN)

static heap_block_t *heap_free_list = NULL;
static uintptr_t heap_end = 0; /* end of the highest region added */

static inline uintptr_t align_up_ptr(uintptr_t x, size_t a)
{
	if ((a & (a - 1)) == 0)
		return (x + a - 1) & ~(uintptr_t)(a - 1);
	return ((x + a - 1) / a) * a;
}

static inline phys_addr_t align_up_phys(phys_addr_t x, size_t a)
{
	if ((a & (a - 1)) == 0)
		return (x + (phys_addr_t)a - 1) & ~((phys_addr_t)a - 1);
	return ((x + (phys_addr_t)a - 1) / (phys_addr_t)a) * (phys_addr_t)a;
}

static inline phys_addr_t heap_va2pa(uintptr_t va)
{
#ifdef CONFIG_OFMEM
	return va2pa((unsigned long)va);
#else
	return (phys_addr_t)va;
#endif
}

static void heap_insert_free(heap_block_t *d)
{
	heap_block_t *prev = NULL;
	heap_block_t *cur = heap_free_list;
	uintptr_t d_start = (uintptr_t)d;
	uintptr_t d_end = d_start + (uintptr_t)d->size;

	while (cur && (uintptr_t)cur < d_start) {
		prev = cur;
		cur = cur->next;
	}

	/* Guard against double-free creating a cycle in the free list */
	if (cur && (uintptr_t)cur == d_start)
		return;

	/* Coalesce with right neighbor if adjacent */
	if (cur && d_end == (uintptr_t)cur) {
		d->size += cur->size;
		d->next = cur->next;
	} else {
		d->next = cur;
	}

	/* Coalesce with left neighbor if adjacent */
	if (prev && (uintptr_t)prev + (uintptr_t)prev->size == d_start) {
		prev->size += d->size;
		prev->next = d->next;
	} else if (prev) {
		prev->next = d;
	} else {
		heap_free_list = d;
	}
}

void heap_reset(void)
{
	heap_free_list = NULL;
	heap_end = 0;
}

void heap_add_region(void *base, size_t size)
{
	uintptr_t start, end;
	heap_block_t *blk;

	if (!base || size < HEAP_MIN_BLOCK)
		return;

	start = align_up_ptr((uintptr_t)base, HEAP_MIN_ALIGN);
	end = ((uintptr_t)base + size) & ~(uintptr_t)(HEAP_MIN_ALIGN - 1);
	if (end <= start || (end - start) < HEAP_MIN_BLOCK)
		return;

	blk = (heap_block_t *)start;
	blk->next = NULL;
	blk->size = (ucell)(end - start);
	heap_insert_free(blk);

	if (end > heap_end)
		heap_end = end;
}

int heap_memalign(void **memptr, size_t alignment, size_t size)
{
	heap_block_t **pp, *b, *hdr, *next;
	size_t req_size;

	if (!memptr || !size)
		return ENOMEM;

	if (alignment < HEAP_MIN_ALIGN)
		alignment = HEAP_MIN_ALIGN;

	req_size = (size_t)align_up_ptr(size, HEAP_MIN_ALIGN);
	if (req_size < size)
		return ENOMEM;

	for (pp = &heap_free_list; *pp; pp = &(*pp)->next) {
		uintptr_t b_start, b_end, min_payload, payload, tail_start;
		phys_addr_t pa, aligned_pa;
		size_t delta, tail_len, alloc_size;

		b = *pp;
		b_start = (uintptr_t)b;
		b_end = b_start + (uintptr_t)b->size;
		if (b_end - b_start < HEAP_HDR_SIZE + req_size)
			continue;

		min_payload = b_start + HEAP_HDR_SIZE;
		pa = heap_va2pa(min_payload);
		aligned_pa = align_up_phys(pa, alignment);
		delta = (size_t)(aligned_pa - pa);

		/* If there is a leading alignment gap, ensure it can hold a
		 * valid free prefix block so no bytes are ever orphaned. */
		while (delta > 0 && delta < HEAP_MIN_BLOCK)
			delta += alignment;

		if (delta > (size_t)(b_end - min_payload))
			continue;

		payload = min_payload + delta;
		if (req_size > (size_t)(b_end - payload))
			continue;

		hdr = (heap_block_t *)(payload - HEAP_HDR_SIZE);
		tail_start = payload + req_size;
		tail_len = (size_t)(b_end - tail_start);
		next = b->next;

		if (tail_len >= HEAP_MIN_BLOCK) {
			heap_block_t *tail = (heap_block_t *)tail_start;
			tail->size = (ucell)tail_len;
			tail->next = next;
			next = tail;
			alloc_size = HEAP_HDR_SIZE + req_size;
		} else {
			alloc_size = (size_t)(b_end - (uintptr_t)hdr);
		}

		if (delta > 0) {
			b->size = (ucell)((uintptr_t)hdr - b_start);
			b->next = next;
		} else {
			*pp = next;
		}

		hdr->next = NULL;
		hdr->size = (ucell)alloc_size;

		memset((void *)payload, 0, req_size);
		*memptr = (void *)payload;
		return 0;
	}

	printk("out of malloc memory (%x)!\n", (unsigned int)(HEAP_HDR_SIZE + req_size));
	return ENOMEM;
}

void *heap_alloc(size_t size)
{
	void *memptr;

	if (heap_memalign(&memptr, HEAP_MIN_ALIGN, size) == 0)
		return memptr;
	return NULL;
}

void heap_free(void *ptr)
{
	heap_block_t *d;

	if (!ptr)
		return;

	d = (heap_block_t *)((uintptr_t)ptr - HEAP_HDR_SIZE);
	heap_insert_free(d);
}

void *heap_realloc(void *ptr, size_t size)
{
	heap_block_t *d;
	size_t old_payload;
	void *p;

	if (!ptr)
		return heap_alloc(size);
	if (!size) {
		heap_free(ptr);
		return NULL;
	}

	d = (heap_block_t *)((uintptr_t)ptr - HEAP_HDR_SIZE);
	old_payload = (size_t)d->size - HEAP_HDR_SIZE;
	if (size <= old_payload) {
		size_t req = (size_t)align_up_ptr(size, HEAP_MIN_ALIGN);
		if (old_payload > req && (old_payload - req) >= HEAP_MIN_BLOCK) {
			heap_block_t *tail = (heap_block_t *)((uintptr_t)ptr + req);
			tail->size = (ucell)(old_payload - req);
			d->size = (ucell)(HEAP_HDR_SIZE + req);
			heap_insert_free(tail);
		}
		return ptr;
	}

	p = heap_alloc(size);
	if (!p)
		return NULL;

	memcpy(p, ptr, old_payload);
	heap_free(ptr);
	return p;
}

/* Forth alloc-mem / free-mem bridge */
static void forth_heap_alloc(void)
{
	ucell size = POP();
#ifdef CONFIG_OFMEM
	void *p = ofmem_malloc((size_t)size);
#else
	void *p = heap_alloc((size_t)size);
#endif

	PUSH(p ? pointer2cell(p) : 0);
}

static void forth_heap_free(void)
{
	ucell addr = POP();

	if (addr)
		heap_free(cell2pointer(addr));
}

/* ( -- addr ) */
static void forth_heap_end(void)
{
	PUSH((ucell)heap_end);
}

void heap_bind_forth(void)
{
	bind_func("(heap-end)", forth_heap_end);
	PUSH_xt(bind_noname_func(forth_heap_alloc));
	feval("(alloc-mem-xt) !");
	PUSH_xt(bind_noname_func(forth_heap_free));
	feval("(free-mem-xt) !");
}
