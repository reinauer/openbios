/* tag: openbios forth environment, executable code
 *
 * Copyright (C) 2003 Patrick Mauritz, Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libopenbios/openbios.h"
#include "libopenbios/arch.h"
#include "libopenbios/bindings.h"
#include "libopenbios/console.h"
#include "libopenbios/efi.h"
#include "libopenbios/heap.h"
#include "libopenbios/wifi.h"
#include "asm/types.h"
#include "kernel/kernel.h"
#include "kernel/stack.h"
#include "drivers/drivers.h"
#include "drivers/pci.h"
#include "libopenbios/sys_info.h"
#include "openbios.h"
#ifdef CONFIG_OF_HYPE
#include "../../hypervisor/hype.h"
#endif
#include "relocate.h"
#include "boot.h"
#include "drivers/timer.h"

#ifdef CONFIG_DRIVER_PCI
const pci_arch_t *arch;
static const pci_arch_t default_pci_host = {
    .name = "Intel,i440FX",
    .vendor_id = PCI_VENDOR_ID_INTEL,
    .device_id = PCI_DEVICE_ID_INTEL_82441,
    .io_base = 0x1000,
    .host_ranges = {
        { .type = IO_SPACE, .parentaddr = 0, .childaddr = 0x1000, .len = 0 },
        { .type = 0, .parentaddr = 0, .childaddr = 0, .len = 0 }
     }
};
#endif

unsigned long x86_heap_phys_base;
static unsigned long x86_load_base_phys = 0x00400000UL;

/* Serves malloc() until init_memory() knows the memory map */
static char early_heap[32 * 1024];

static void init_memory(void)
{
	/* Carve a firmware heap right below relocated OpenBIOS if RAM allows,
	 * plus the low-RAM region for small allocations. */
	unsigned long prog_phys = virt_to_phys(&_start);
	unsigned long heap_size;
	int added = 0;

	for (int i = 0; i < sys_info.n_memranges; i++) {
		unsigned long long base = sys_info.memrange[i].base;
		unsigned long long end = base + sys_info.memrange[i].size;
		if (sys_info.memrange[i].type != MEMRANGE_RAM ||
		    base >= (1ULL << 32))
			continue;
		if (end > (1ULL << 32))
			end = (1ULL << 32);
		/* The dictionary alone takes 5 MB, or 6 MB with 64 bits */
		heap_size = (end - base > (128UL << 20) ? 16UL :
			     sizeof(long) == 8 ? 9UL : 8UL) << 20;
		if (prog_phys > base + heap_size && prog_phys <= end) {
			/* Avoid crossing 32-bit virtual address 0x00000000 wrap-around
			 * when subtracting virt_offset in phys_to_virt(). */
			unsigned long hp = (prog_phys - heap_size) & ~0xfffUL;
			unsigned long v = (unsigned long)phys_to_virt(hp);
			if (v + heap_size < v) {
				unsigned long wrap_phys = (0UL - 0x100000UL + virt_offset) & ~0xfffUL;
				if (wrap_phys >= heap_size)
					hp = (wrap_phys - heap_size) & ~0xfffUL;
			}
			v = (unsigned long)phys_to_virt(hp);
			if (hp >= base && hp >= 0x400000UL && hp + heap_size <= prog_phys &&
			    v + heap_size > v) {
				heap_add_region((void *)v, heap_size);
				x86_heap_phys_base = hp;
				added = 1;
				break;
			}
		}
	}
	if (added) {
		memmap_add(&sys_info, x86_heap_phys_base, heap_size,
			   MEMRANGE_FIRMWARE);
	} else {
		heap_add_region((void *)0x10000, 0x90000);
		memmap_add(&sys_info, virt_to_phys(0x10000), 0x90000,
			   MEMRANGE_FIRMWARE);
	}
	memmap_add(&sys_info, prog_phys, (unsigned long)(&_end - &_start),
		   MEMRANGE_FIRMWARE);

	if (x86_heap_phys_base >= 0x02000000UL)
		x86_load_base_phys = 0x01000000UL;
	else if (x86_heap_phys_base >= 0x00800000UL)
		x86_load_base_phys = 0x00400000UL;
	else
		x86_load_base_phys = 0x00200000UL;
}

extern void x86_arch_peek(void);
extern void x86_arch_poke(void);

/* ( phys -- addr ) Programs use flat addresses, 32-bit firmware does not */
static void x86_elf_map(void)
{
	PUSH(pointer2cell(phys_to_virt(POP())));
}

/* ( phys.lo phys.hi size -- virt ) phys.lo is the address in 64-bit cells */
static void x86_pci_map_io(void)
{
#ifdef CONFIG_AMD64
	ucell size = POP();
	ucell phys;

	POP();
	phys = POP();
	if (phys >> 32 && !amd64_map_device(phys, size)) {
		printk("PCI: cannot map %lx\n", (unsigned long)phys);
		phys = 0;
	}
	PUSH(phys);
#else
	POP();
	POP();
	x86_elf_map();
#endif
}

#ifdef CONFIG_WIFI
/* ( adr len -- ok? ) random numbers of the processor */
static void x86_random(void)
{
	int len = POP(), i, tries;
	uint8_t *p = cell2pointer(POP());
	uint32_t eax = 0, ebx = 0, ecx = 0, edx = 0, value;
	uint8_t ok = 0;

	if (x86_has_cpuid())
		x86_cpuid(1, &eax, &ebx, &ecx, &edx);
	if (!(ecx & 1U << 30))
		RET(0);
	for (i = 0; i < len; i++) {
		for (tries = 0, ok = 0; !(i & 3) && !ok; tries++) {
			__asm__ __volatile__(".byte 0x0f, 0xc7, 0xf0\n\tsetc %1"
					     : "=a"(value), "=qm"(ok) : : "cc");
			if (!ok && tries == 100)
				RET(0);
		}
		p[i] = value >> 8 * (i & 3);
	}
	PUSH(-1);
}
#endif

#if defined(CONFIG_DRIVER_I2C_HID) || defined(CONFIG_DRIVER_TPM)
/* ( -- addr | 0 ) */
static void x86_acpi_rsdp(void)
{
	PUSH(pointer2cell(x86_find_rsdp()));
}
#endif

/* ( virt -- phys ) */
static void x86_virt_to_phys(void)
{
	PUSH(virt_to_phys(cell2pointer(POP())));
}

#ifdef CONFIG_AMD64
/* ( -- n ) Width of a physical address */
static void x86_phys_bits(void)
{
	unsigned int eax = 0x80000008, ebx, ecx = 0, edx;

	__asm__ __volatile__("cpuid"
			     : "+a" (eax), "=b" (ebx), "+c" (ecx), "=d" (edx));
	PUSH(eax & 0xff);
}
#endif

/* ( parameter command -- status ) Ask the code of coreboot in system
 * management mode. The parameter is a physical address, and the lowest byte
 * of the command goes to the port. */
static void x86_smi(void)
{
	uint32_t command = POP();
	ucell parameter = POP();

	__asm__ __volatile__("outb %%al, $0xb2"
			     : "+a" (command) : "b" (parameter) : "memory");
	PUSH(command);
}

/* ( port buf bytes -- ) Block transfers for the IDE driver */
static void x86_port_insw(void)
{
	ucell bytes = POP();
	void *buf = cell2pointer(POP());

	insw(POP(), buf, bytes / 2);
}

static void x86_port_outsw(void)
{
	ucell bytes = POP();
	const void *buf = cell2pointer(POP());

	outsw(POP(), buf, bytes / 2);
}

static void
arch_init( void )
{
	openbios_init();
	bind_func("(elf-map)", x86_elf_map);
	bind_func("(pci-map-io)", x86_pci_map_io);
	bind_func("(virt>phys)", x86_virt_to_phys);
#ifdef CONFIG_AMD64
	bind_func("(phys-bits)", x86_phys_bits);
#endif
#if defined(CONFIG_DRIVER_I2C_HID) || defined(CONFIG_DRIVER_TPM)
	bind_func("(acpi-rsdp)", x86_acpi_rsdp);
#endif
#ifdef CONFIG_WIFI
	wifi_init();
	bind_func("(cpu-random)", x86_random);
#endif
	bind_func("(port-insw)", x86_port_insw);
	bind_func("(smi)", x86_smi);
	bind_func("(port-outsw)", x86_port_outsw);
	modules_init();
	arch_bind_hooks();
	x86_clock_init(&sys_info);
#ifdef CONFIG_COREBOOT
	coreboot_dt_init(&sys_info);
#endif
	/* A multiboot loader runs on top of a firmware that has set up PCI */
	if (sys_info.boot_type == 0x2BADB002)
		feval("true to keep-pci-allocation?");
	x86_hwinfo_dt_init(&sys_info);
#ifdef CONFIG_OF_HYPE
	hype_init();
#endif
#ifdef CONFIG_DRIVER_PCI
	arch = &default_pci_host;
#endif
	fword("x86-probe-devices");
#ifdef CONFIG_XBOX
	/* Force video to 32-bit depth */
	feval("setup-video d# 32 to depth-bits openbios-video-width 4 * to line-bytes");
#endif
	device_end();

	/* Set load-base to a safe virtual address mapping physical RAM below the heap */
	PUSH((ucell)(uintptr_t)phys_to_virt(x86_load_base_phys));
	feval("to load-base");
	bind_func("(x86-bzimage-init)", x86_bzimage_init);
#ifdef CONFIG_EFI
	efi_bind_forth();
#endif

	bind_func("(x86-peek)", x86_arch_peek);
	bind_func("(x86-poke)", x86_arch_poke);
	feval("['] (x86-peek) to (arch-peek) ['] (x86-poke) to (arch-poke)");
	feval("['] (arch-peek-dispatch) to (peek) ['] (arch-poke-dispatch) to (poke)");
}

extern struct _console_ops arch_console_ops;

int openbios(void)
{
#ifdef CONFIG_DEBUG_CONSOLE
	init_console(arch_console_ops);
#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
	uart_init(CONFIG_SERIAL_PORT, CONFIG_SERIAL_SPEED);
#endif
#endif

	heap_add_region(early_heap, sizeof(early_heap));

        collect_sys_info(&sys_info);

#ifndef CONFIG_AMD64
	relocate_image(&sys_info);
#endif

#ifdef CONFIG_DEBUG_BOOT
	printk("initializing memory...");
#endif

	init_memory();

#ifdef CONFIG_DEBUG_BOOT
	printk("done\n");
#endif

	{
		const char *dict_ptr = (const char *)sys_info.dict_start;
		ucell dict_len = (ucell)((uintptr_t)sys_info.dict_end -
					 (uintptr_t)sys_info.dict_start);
		if (sys_info.boot_type == 0x2BADB002)
			dict_ptr = (const char *)phys_to_virt((unsigned long)sys_info.dict_start);
		PC = load_dictionary(dict_ptr, dict_len);
	}
	if (!PC) {
		printk("panic: no dictionary entry point.\n");
		return -1;
	}

	forth_init();
	heap_bind_forth();

#ifdef CONFIG_DEBUG_BOOT
	printk("forth started.\n");
#endif

	PUSH_xt( bind_noname_func(arch_init) );
	fword("PREPOST-initializer");

#ifdef CONFIG_DEBUG_DICTIONARY
	printk("Jumping to dictionary...\n");
#endif

	enterforth((xt_t)PC);

	return 0;
}
