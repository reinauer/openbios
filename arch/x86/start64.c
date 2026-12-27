/*
 * Startup, relocation and context switching for 64-bit x86
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 *
 * The image is linked position independent. It moves itself to the top of
 * the RAM below 4 GiB before anything else runs, so that programs can be
 * loaded at their usual addresses. Virtual addresses equal physical ones.
 */

#include "config.h"
#include "asm/io.h"
#include "kernel/kernel.h"
#include "libopenbios/bindings.h"
#include "libopenbios/efi.h"
#include "libopenbios/initprogram.h"
#include "libopenbios/sys_info.h"
#include "boot.h"
#include "context.h"
#include "openbios.h"
#include "relocate.h"
#include "segment.h"

/* Address the image is linked at. Must match BASE_ADDR in ldscript.amd64. */
#define LINK_BASE		0x100000UL

#define R_X86_64_RELATIVE	8
#define IMAGE_STACK_SIZE	(64 * 1024)
#define NUM_VECTORS		20

/* Interrupt mask registers */
#define PIC1_DATA		0x21
#define PIC2_DATA		0xa1

struct rela {
	uint64_t offset;
	uint64_t info;
	int64_t addend;
};

struct idt_gate {
	uint16_t offset_0;
	uint16_t selector;
	uint8_t ist;
	uint8_t type;
	uint16_t offset_16;
	uint32_t offset_32;
	uint32_t reserved;
};

/* ldscript.amd64 */
extern char _image_base, _bss, _ebss;
extern const struct rela _rela[], _erela[];

/* entry64.S */
extern uint32_t boot_regs[3];
extern uint64_t pgtables[6][512];
extern const char exception_vectors[NUM_VECTORS][16];
void amd64_restart(void *tables) __attribute__((noreturn));

void amd64_start(int relocated);

unsigned long virt_offset = 0;

struct context * volatile __context;

static struct idt_gate idt[NUM_GATES];
static uint8_t image_stack[IMAGE_STACK_SIZE] __attribute__((aligned(16)));

/* Fix up the pointers in the image at base */
static void __attribute__((noinline)) apply_relocations(unsigned long base)
{
	const struct rela *r, *end;

	/* The GOT still contains link-time addresses on direct guest entry.
	 * Fetch both bounds relative to the running image. */
	asm ("lea _rela(%%rip),%0; lea _erela(%%rip),%1" : "=r"(r), "=r"(end));
	for (; r < end; r++) {
		if ((uint32_t)r->info == R_X86_64_RELATIVE)
			*(uint64_t *)(base + r->offset - LINK_BASE) =
				base + r->addend - LINK_BASE;
	}
	__asm__ __volatile__("" ::: "memory");
}

/* Returns only if there is no room */
static void relocate(const struct sys_info *info)
{
	unsigned long start = (unsigned long)&_start;
	unsigned long size = (unsigned long)&_end - start;
	unsigned long delta;
	uint64_t *tables;
	void (*restart)(void *);
	int i;

	/* The offset has to keep the page tables aligned */
	delta = relocate_target(info, start, size + 0x1000);
	if (!delta)
		return;
	delta = (delta - start + 0xfff) & ~0xfffUL;

	memcpy(&_start + delta, &_start, size);
	memset(&_bss + delta, 0, &_ebss - &_bss);
	apply_relocations((unsigned long)&_image_base + delta);

	tables = (uint64_t *)((char *)pgtables + delta);
	tables[0] += delta;
	for (i = 0; i < 4; i++)
		tables[512 + i] += delta;

	restart = (void (*)(void *))((char *)amd64_restart + delta);
	restart(tables);
}

#define PTE_PRESENT	0x001UL
#define PTE_WRITE	0x002UL
#define PTE_UNCACHED	0x018UL		/* PCD | PWT */
#define PTE_PAGE_2M	0x080UL
#define PTE_ADDR	0x000ffffffffff000UL
#define PAGE_2M		0x200000UL

/* Get the table behind an entry, allocate it if there is none */
static uint64_t *next_table(uint64_t *entry)
{
	static uint64_t tables[8][512] __attribute__((aligned(4096)));
	static unsigned int used;

	if (!(*entry & PTE_PRESENT)) {
		if (used == sizeof(tables) / sizeof(tables[0]))
			return NULL;
		*entry = (unsigned long)tables[used++] | PTE_PRESENT | PTE_WRITE;
	}
	return (uint64_t *)(*entry & PTE_ADDR);
}

/*
 * entry64.S maps the first 4 GiB. Map registers of a device above that, also
 * one to one. Returns 0 if there are no more page tables.
 */
int amd64_map_device(unsigned long phys, unsigned long size)
{
	unsigned long addr = phys & ~(PAGE_2M - 1);
	uint64_t *table;

	for (; addr < phys + size; addr += PAGE_2M) {
		table = next_table(&pgtables[0][(addr >> 39) & 511]);
		if (table)
			table = next_table(&table[(addr >> 30) & 511]);
		if (!table)
			return 0;
		table += (addr >> 21) & 511;
		if (!(*table & PTE_PRESENT))
			*table = addr | PTE_PRESENT | PTE_WRITE | PTE_UNCACHED |
				PTE_PAGE_2M;
	}
	return 1;
}

static void get_boot_info(void)
{
	memset(&sys_info, 0, sizeof(sys_info));
	sys_info.boot_type = boot_regs[0];
	sys_info.boot_data = boot_regs[1];
	sys_info.boot_arg = boot_regs[2];
}

void amd64_set_vector(int vector, const char *handler)
{
	unsigned long addr = (unsigned long)handler;

	idt[vector].offset_0 = addr;
	idt[vector].offset_16 = addr >> 16;
	idt[vector].offset_32 = addr >> 32;
	idt[vector].selector = FLAT_CS64;
	idt[vector].type = 0x8e;	/* present, interrupt gate */
}

void init_exceptions(void)
{
	struct {
		uint16_t limit;
		uint64_t base;
	} __attribute__((packed)) idtr = {
		sizeof(idt) - 1, (unsigned long)idt
	};
	int i;

	for (i = 0; i < NUM_VECTORS; i++)
		amd64_set_vector(i, exception_vectors[i]);
	__asm__ __volatile__("lidt %0" : : "m"(idtr));

	/* Devices are polled. UEFI programs may enable interrupts, and those of
	 * the PIC would arrive at the vectors of the exceptions. */
	outb(0xff, PIC1_DATA);
	outb(0xff, PIC2_DATA);
}

/* Runs once where the boot loader put us, and again after relocation */
void amd64_start(int relocated)
{
	apply_relocations((unsigned long)&_image_base);

	if (!relocated) {
		/* The console is not set up yet, so this is silent */
		get_boot_info();
		collect_sys_info(&sys_info);
		relocate(&sys_info);
	}
	get_boot_info();
	init_exceptions();
	__context = init_context(image_stack, sizeof(image_stack), 0);
	openbios();
}

/* Set up a context on the given stack */
struct context *init_context(uint8_t *stack, uint32_t stack_size, int num_params)
{
	struct context *ctx;
	unsigned long top = (unsigned long)stack + stack_size;

	/* The ABI wants the stack aligned before the return address is pushed */
	top = ((top - num_params * sizeof(uint64_t)) & ~15UL) - 8;
	ctx = (struct context *)(top - __builtin_offsetof(struct context, return_addr));
	memset(ctx, 0, sizeof(*ctx));
	ctx->rflags = 2;
	ctx->return_addr = (unsigned long)__exit_context;
	return ctx;
}

/* init-program */
int arch_init_program(void)
{
	struct context *ctx;
	ucell param;

	ctx = init_context(image_stack, sizeof(image_stack), 0);
	__context = ctx;

	feval("load-state >ls.param @");
	param = POP();
	ctx->rdi = param;

	/* Only elf-boot type has a param */
	feval("load-state >ls.file-type @");
	if (POP() == 0) {
		ctx->rax = 0xe1fb007;
		ctx->rbx = param;
	}

	feval("load-state >ls.entry @");
	ctx->rip = POP();
	return 0;
}

struct context *switch_to(struct context *ctx)
{
	struct context *save, *ret;

	save = __context;
	__context = ctx;
	__switch_context();
	ret = __context;
	__context = save;
	return ret;
}

/* Start a loaded program */
unsigned int start_elf(void)
{
	ucell type;

	feval("load-state >ls.file-type @");
	type = POP();
	if (type == 14)		/* bzimage */
		return x86_bzimage_go();
#ifdef CONFIG_EFI
	if (type == LS_PE)
		return efi_go();
#endif

	/* Keep the state the program left for .registers */
	__context = switch_to(__context);
	return __context->rax;
}
