/*
 * Main program for the sun4c machines and the Sun 4/300
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libopenbios/openbios.h"
#include "libopenbios/arch.h"
#include "libopenbios/bindings.h"
#include "libopenbios/console.h"
#include "libopenbios/sys_info.h"
#include "drivers/drivers.h"
#include "arch/sparc32/ofmem_sparc32.h"
#include "arch/sparc32/rominfo.h"
#include "arch/sparc32/sun4c.h"
#include "openbios.h"
#include "boot.h"
#include "romvec.h"
#include "openprom.h"
#include "psr.h"
#include "iommu.h"

/* entry.S fills this in before it clears the BSS */
struct rom_info rom_info = { .magic = ROM_INFO_MAGIC };

int qemu_machine_type;

void collect_builtin_dict(struct sys_info *info);
void sun4c_exception(unsigned int trap, unsigned long pc, unsigned long npc);

int memory_bank(unsigned int n, uint32_t *base, uint32_t *size)
{
	if (n >= rom_info.num_banks)
		return 0;
	*base = rom_info.bank[n].base;
	*size = rom_info.bank[n].size;
	return 1;
}

void collect_builtin_dict(struct sys_info *info)
{
	info->dict_start = (unsigned long *)rom_info.dict;
	info->dict_end = (unsigned long *)(rom_info.dict + rom_info.dict_size);
	info->dict_last = NULL;
	info->dict_limit = rom_info.dict_size;
}

/* These have one CPU */
int start_cpu(unsigned int pc, unsigned int context_ptr, unsigned int context,
	      int cpu)
{
	return -1;
}

/* The console before there is a driver for it */
static int early_putchar(int c)
{
	if (c == '\n')
		early_putchar('\r');
	while (!(s4c_control_byte(S4C_UART + 4) & 4))
		;
	s4c_set_control_byte(S4C_UART + 6, c);
	return c;
}

static struct _console_ops early_console = {
	.putchar = early_putchar,
};

void sun4c_exception(unsigned int trap, unsigned long pc, unsigned long npc)
{
	uint32_t error = s4c_control(S4C_SYNC_ERROR);
	uint32_t va = s4c_control(S4C_SYNC_ERROR + 4);

	init_console(early_console);
	printk("\nUnhandled Exception 0x%08x\nPC = 0x%08lx NPC = 0x%08lx\n"
	       "Bus error 0x%08x at 0x%08x\nStopping execution\n",
	       trap, pc, npc, error, va);
	arch_halt();
}

static void sun4c_reset(void)
{
	s4c_set_control_byte(S4C_ENABLE, S4C_ENABLE_RESET);
	for (;;)
		;
}

const struct arch_hooks arch_hooks = {
	.msecs = get_ticks,
	.reset = sun4c_reset,
};

/* ( -- contexts pmegs ) */
static void mmu_size(void)
{
	PUSH(mmu_contexts());
	PUSH(mmu_pmegs());
}

static unsigned long hidden_screen;
static uint32_t hidden_screen_pte;

static uint32_t screen_page(void)
{
	return s4c_pte(hidden_screen) & (S4C_PTE_V | S4C_PTE_IO | S4C_PTE_FRAME);
}

/*
 * If the kernel has taken a frame buffer away that is not in our range, write
 * to the serial port instead. Returns 0 if the screen is still there.
 */
int screen_lost(const char *text, int len)
{
	if (!hidden_screen || screen_page() == hidden_screen_pte)
		return 0;
	while (len-- > 0)
		early_putchar(*text++);
	return 1;
}

static void arch_go(void)
{
	PUSH(OF_CODE_START);
	PUSH(ofmem_arch_get_iomem_top());
	fword("hide-displays");
	hidden_screen = POP();
	if (hidden_screen)
		hidden_screen_pte = screen_page();
	setup_romvec();
#ifdef CONFIG_SUN4
	sun4_boot_param();
	dvma_keep();
#endif
}

#ifdef CONFIG_SUN4
/* ( control-addr -- byte ) */
static void control_fetch(void)
{
	PUSH(s4c_control_byte(POP()));
}
#endif

static void arch_init(void)
{
	ucell saved_self;

	openbios_init();
	modules_init();
	ob_init_mmu();
	init_dvma();
	device_end();
	feval("my-self");
	saved_self = POP();
	feval("0 to my-self");

	sparc32_bind_words();
	arch_bind_hooks();
	bind_func("mmu-size", mmu_size);
#ifdef CONFIG_SUN4
	bind_func("control@", control_fetch);
#endif
	start_ticks();
	fword("probe-machine");

	device_end();
	PUSH(saved_self);
	feval("to my-self");

	fword("set-console");
	if (POP()) {
		obp_stdin = PROMDEV_KBD;
		obp_stdout = PROMDEV_SCREEN;
	} else {
		obp_stdin = PROMDEV_TTYA;
		obp_stdout = PROMDEV_TTYA;
	}

	romvec = init_openprom();
#ifdef CONFIG_SUN4
	init_sun4_vector();
#endif
	obp_arg.argv[1] = "";

	bind_func("platform-boot", boot);
	bind_func("(arch-go)", arch_go);
}

int openbios(void)
{
	uint32_t base, size;
	unsigned int i;

	init_console(early_console);
	ofmem_init();
	init_mmu();

	for (i = 0; memory_bank(i, &base, &size); i++)
		memmap_add(&sys_info, base, size, MEMRANGE_RAM);
	collect_sys_info(&sys_info);

	/* All that the operating system may call has to be in the range that
	 * it leaves to the firmware: the heap has the rest of it. */
#ifdef CONFIG_SUN4
	/* The image is in the middle of it */
	init_memory(OF_CODE_START, (unsigned long)&_start - OF_CODE_START);
#endif
	base = (unsigned long)&_end;
	init_memory(base, ofmem_arch_get_iomem_base() - base);

	return start_forth(arch_init);
}
