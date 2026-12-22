/* tag: openbios forth environment, executable code
 *
 * Copyright (C) 2003 Patrick Mauritz, Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libopenbios/openbios.h"
#include "libopenbios/bindings.h"
#include "libopenbios/console.h"
#include "asm/types.h"
#include "dict.h"
#include "kernel/kernel.h"
#include "kernel/stack.h"
#include "drivers/drivers.h"
#include "drivers/pci.h"
#include "libopenbios/sys_info.h"
#include "libopenbios/video.h"
#include "openbios.h"
#include "relocate.h"
#include "boot.h"
#include "../../drivers/timer.h"

void collect_sys_info(struct sys_info *info);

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

static void
x86_pci_init(void)
{
    push_str("/");
    fword("find-device");
    fword("new-device");
    push_str("pci");
    fword("device-name");
    push_str("pci");
    fword("device-type");
    feval("\" pci\" eval-fcode-module");
    fword("finish-device");
}
#endif

static void init_memory(void)
{
	/* push start and end of available memory to the stack
	 * so that the forth word QUIT can initialize memory
	 * management. For now we use hardcoded memory between
	 * 0x10000 and 0x9ffff (576k). If we need more memory
	 * than that we have serious bloat.
	 */

	PUSH(0x10000);
	PUSH(0x9FFFF);
}

extern void x86_arch_peek(void);
extern void x86_arch_poke(void);

#ifdef CONFIG_DRIVER_IDE
void setup_timers(void)
{
	outb((inb(PPC_PORTB) & ~PPCB_SPKR) | PPCB_T2GATE, PPC_PORTB);
	outb(TIMER2_SEL | WORD_ACCESS | MODE0 | BINARY_COUNT,
	     TIMER_MODE_PORT);
	outb(0, TIMER2_PORT);
	outb(0, TIMER2_PORT);
}

void udelay(unsigned int usecs)
{
	unsigned int ticks = (usecs * TICKS_PER_MS) / 1000;
	outb((inb(PPC_PORTB) & ~PPCB_SPKR) | PPCB_T2GATE, PPC_PORTB);
	outb(TIMER2_SEL | WORD_ACCESS | MODE0 | BINARY_COUNT,
	     TIMER_MODE_PORT);
	outb(ticks & 0xFF, TIMER2_PORT);
	outb(ticks >> 8, TIMER2_PORT);
	while ((inb(PPC_PORTB) & PPCB_T2OUT) == 0);
}

void ndelay(unsigned int nsecs)
{
	udelay((nsecs + 999) / 1000);
}

void mdelay(unsigned int msecs)
{
	udelay(msecs * 1000);
}
#endif

static void
arch_init( void )
{
	openbios_init();
	modules_init();
#ifdef CONFIG_DRIVER_PCI
	arch = &default_pci_host;

	push_str("/");
	fword("find-device");
	feval("\" /\" open-dev to my-self");

	x86_pci_init();

	feval("0 to my-self");
#endif
#ifdef CONFIG_DRIVER_IDE
	{
		phandle_t ide_parent;
		const char *dev_name =
#ifdef CONFIG_IDE_DEV_NAME
			CONFIG_IDE_DEV_NAME;
#else
			"ide";
#endif
		const char *dev_type =
#ifdef CONFIG_IDE_DEV_TYPE
			CONFIG_IDE_DEV_TYPE;
#else
			"ide";
#endif
		int first_unit =
#ifdef CONFIG_IDE_FIRST_UNIT
			CONFIG_IDE_FIRST_UNIT;
#else
			0;
#endif

		if (find_dev("/pci/isa")) {
			push_str("/pci/isa");
		} else {
			push_str("/");
		}
		fword("find-device");
		ide_parent = get_cur_dev();

		fword("new-device");
		set_int_property(get_cur_dev(), "io-base", 0x40);
		set_int_property(get_cur_dev(), "system-clock?", 1);
		feval("\" timer\" eval-fcode-module");
		fword("finish-device");

		feval("\" (ide-probe-bus)\" $find if drop else 2drop "
		      "\" /packages\" find-device new-device "
		      "\" ide\" eval-fcode-module finish-device then");
		PUSH(ide_parent);
		fword("active-package!");
		PUSH(0x1f0);
		PUSH(0x3f6);
		PUSH(0x170);
		PUSH(0x376);
		push_str(dev_name);
		push_str(dev_type);
		PUSH(first_unit);
		PUSH(1);
		fword("(ide-probe-bus)");
	}
#endif
#ifdef CONFIG_DRIVER_FLOPPY
	{
		phandle_t aliases;
		int created_isa = 0;

		if (find_dev("/isa")) {
			push_str("/isa");
			fword("find-device");
		} else {
			push_str("/");
			fword("find-device");
			fword("new-device");
			push_str("isa");
			fword("device-name");
			created_isa = 1;
		}
		fword("new-device");
		push_str("floppy0");
		fword("device-name");
		push_str("block");
		fword("device-type");
		PUSH(0);
		fword("encode-int");
		PUSH(0);
		fword("encode-int");
		fword("encode+");
		PUSH(0);
		fword("encode-int");
		fword("encode+");
		push_str("reg");
		fword("property");
		set_int_property(get_cur_dev(), "io-base", 0x3f0);
		set_int_property(get_cur_dev(), "mmio?", 0);
		fword("is-deblocker");
		feval("\" floppy\" eval-fcode-module");
		fword("finish-device");
		if (created_isa)
			fword("finish-device");

		aliases = find_dev("/aliases");
		set_property(aliases, "floppy", "/isa/floppy0",
			     strlen("/isa/floppy0") + 1);
	}
#endif
#ifdef CONFIG_XBOX
	setup_video();

	/* Force video to 32-bit depth */
	VIDEO_DICT_VALUE(video.depth) = 32;

	init_video();
	node_methods_init();
#endif
	device_end();
	bind_func("platform-boot", boot );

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
	/* Clear the screen.  */
	cls();
#endif

        collect_sys_info(&sys_info);

        dict = (unsigned char *)sys_info.dict_start;
        dicthead = (cell)sys_info.dict_end;
        last = sys_info.dict_last;
        dictlimit = sys_info.dict_limit;

	forth_init();

	relocate(&sys_info);

#ifdef CONFIG_DEBUG_CONSOLE_VGA
	video_init();
#endif
#ifdef CONFIG_DEBUG_BOOT
	printk("forth started.\n");
	printk("initializing memory...");
#endif

	init_memory();

#ifdef CONFIG_DEBUG_BOOT
	printk("done\n");
#endif

	PUSH_xt( bind_noname_func(arch_init) );
	fword("PREPOST-initializer");

	PC = (ucell)findword("initialize-of");

	if (!PC) {
		printk("panic: no dictionary entry point.\n");
		return -1;
	}
#ifdef CONFIG_DEBUG_DICTIONARY
	printk("done (%d bytes).\n", dicthead);
	printk("Jumping to dictionary...\n");
#endif

	enterforth((xt_t)PC);

	return 0;
}
