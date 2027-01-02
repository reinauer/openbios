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
#include "drivers/drivers.h"
#include "asm/types.h"
#include "kernel/stack.h"
#include "libopenbios/sys_info.h"
#include "openbios.h"
#include "boot.h"
#include "romvec.h"
#include "openprom.h"
#include "psr.h"
#define NO_QEMU_PROTOS
#include "arch/common/fw_cfg.h"
#include "libc/vsprintf.h"
#include "arch/sparc32/ofmem_sparc32.h"
#include "arch/sparc32/rominfo.h"
#include "iommu.h"
#include "sun4d.h"
#include "asm/asi.h"
#include "arch/sparc32/pgtsrmmu.h"

int qemu_machine_type;

/* Forth has all of its memory there */
#ifdef CONFIG_SMALL_FORTH
#define HEAP_SIZE 0x300000
#else
#define HEAP_SIZE 0x800000
#endif

struct hwdef {
    uint64_t iommu_base, iounit_base, serial_base;
    uint32_t simm_size;
    int machine_id_low, machine_id_high;
};

/* What is needed before the device tree exists. drivers/bus/obio.fs and
 * drivers/bus/sbus.fs know the other devices. */
static const struct hwdef hwdefs[] = {
    /* SS-5 */
    {
        .iommu_base   = 0x10000000,
        .serial_base  = 0x71100000,
        .simm_size    = 0x2000000,
        .machine_id_low = 32,
        .machine_id_high = 63,
    },
    /* SS-10, SS-20, SS-600MP */
    {
        .iommu_base   = 0xfe0000000ULL,
        .serial_base  = 0xff1100000ULL,
        .simm_size    = 0x4000000,
        .machine_id_low = 64,
        .machine_id_high = 66,
    },
    /* SS-1000, whose IOMMU has its page table in memory of its own */
    {
        .iounit_base  = 0xf02000000ULL,
        .serial_base  = 0xf00200000ULL,
        .simm_size    = 0x2000000,
        .machine_id_low = SUN4D_MACHINE_ID,
        .machine_id_high = SUN4D_MACHINE_ID,
    },
};

static const struct hwdef *hwdef;

extern struct _console_ops arch_console_ops;

#ifndef CONFIG_SUN4M_ROM
int memory_bank(unsigned int n, uint32_t *base, uint32_t *size)
{
    *base = n * hwdef->simm_size;
    *size = hwdef->simm_size;
    return n < qemu_mem_size / hwdef->simm_size;
}
#endif

static volatile uintptr_t intregs_base;

/* SMP CPU boot structure */
struct smp_cfg {
    uint32_t smp_ctx;
    uint32_t smp_ctxtbl;
    uint32_t smp_entry;
    uint32_t valid;
};

static struct smp_cfg *smp_header;

int start_cpu(unsigned int pc, unsigned int context_ptr, unsigned int context, int cpu)
{
    if (!cpu || !smp_header || !(intregs_base || hwdef->iounit_base))
        return -1;

    cpu &= 7;

    smp_header->smp_entry = pc;
    smp_header->smp_ctxtbl = context_ptr;
    smp_header->smp_ctx = context;
    smp_header->valid = cpu;

    if (hwdef->iounit_base) {
        /* Level 15 for one CPU, by the number it has on the bus */
        uint32_t message = (cpu << 3) << 23 | 1 << (15 - 1);

        __asm__ __volatile__("sta %0, [%1] %2"
                             : : "r" (message), "r" (SUN4D_CC_IGEN),
                             "i" (ASI_CONTROL));
        return 0;
    }

    *(volatile uint32_t *)(intregs_base + (cpu * PAGE_SIZE) + 8) = (1U << (16 + 14));

    return 0;
}

#ifndef CONFIG_SUN4M_ROM
static void ob_smp_init(unsigned long mem_size)
{
    /* See arch/sparc32/entry.S for memory layout */
    smp_header = (struct smp_cfg *)ofmem_map_io((uint64_t)(mem_size - 0x100),
                                                sizeof(struct smp_cfg));
}
#endif

static void forth_set_int_regs(void)
{
    intregs_base = (uintptr_t)POP();
}

/* The obio driver provides power-off and reset-all */
const struct arch_hooks arch_hooks = {
	.msecs = get_ticks,
};

#ifdef CONFIG_SUN4M_ROM

static void platform_init(void)
{
    PUSH(rom_info.mhz);
    fword("set-clock");
}

static void platform_boot_init(void)
{
    obp_arg.argv[1] = "";
}

void rom_exception(unsigned int trap, unsigned long pc, unsigned long npc);

void rom_exception(unsigned int trap, unsigned long pc, unsigned long npc)
{
    unsigned int status = srmmu_get_fstatus();
    unsigned int address = srmmu_get_faddr();

#ifdef CONFIG_DEBUG_CONSOLE
    init_console(arch_console_ops);
#endif
    printk("\nUnhandled Exception 0x%08x\nPC = 0x%08lx NPC = 0x%08lx\n"
           "Bus error 0x%08x at 0x%08x\nStopping execution\n",
           trap, pc, npc, status, address);
    arch_halt();
}

#define SET_CONSOLE "rom-set-console"

#else

static void check_fw_cfg(void)
{
    char buf[5];
    uint32_t version;

    fw_cfg_init();
    fw_cfg_read(FW_CFG_SIGNATURE, buf, 4);
    buf[4] = '\0';
    version = fw_cfg_read_i32(FW_CFG_ID);
    printk("Configuration device id %s version %d machine id %d\n", buf,
           version, qemu_machine_type);
    if (version != 1) {
        printk("Incompatible configuration device version, freezing\n");
        arch_halt();
    }
}

static void platform_init(void)
{
    PUSH(fw_cfg_read_i16(FW_CFG_NB_CPUS));
    feval("to sparc32-#cpus");
    PUSH((ucell)fw_cfg_virt_base());
    fword("sparc32-probe-fw-cfg");
}

/* What QEMU has loaded, and its settings for booting */
static void platform_boot_init(void)
{
    /* A kernel reads it. It does not have the heap in its page tables. */
    static char kernel_args[1024];
    const char *cmdline;

    kernel_size = fw_cfg_read_i32(FW_CFG_KERNEL_SIZE);
    if (kernel_size) {
        kernel_image = fw_cfg_read_i32(FW_CFG_KERNEL_ADDR);

        /* Map krnel memory a similar way to SILO */
        ofmem_map(PAGE_ALIGN(kernel_image), IMAGE_VIRT_ADDR, PAGE_ALIGN(kernel_size), -1);
    }

    cmdline = (const char *) fw_cfg_read_i32(FW_CFG_KERNEL_CMDLINE);
    snprintf(kernel_args, sizeof(kernel_args), "%s", cmdline ? cmdline : "");
    obp_arg.argv[1] = kernel_args;

    initrd_size = fw_cfg_read_i32(FW_CFG_INITRD_SIZE);
    if (initrd_size) {
        initrd_image = fw_cfg_read_i32(FW_CFG_INITRD_ADDR);

        /* Map krnel memory a similar way to SILO */
        ofmem_map(PAGE_ALIGN(initrd_image), INITRD_VIRT_ADDR, PAGE_ALIGN(initrd_size), -1);
    }

    if (kernel_size)
        printk("kernel phys 0x%x virt 0x%x size 0x%x\n", kernel_image, 0x4000, kernel_size);
    if (initrd_size)
        printk("initrd phys 0x%x virt 0x%x size 0x%x\n", initrd_image, INITRD_VIRT_ADDR, initrd_size);

    /* Setup nvram variables */
    push_str(obp_arg.argv[1]);
    fword("sparc32-set-options");
    fword("sparc-set-uuid");
}

#define SET_CONSOLE "sparc-set-console"

#endif

static void
arch_init( void )
{
        ucell saved_self;

#ifndef CONFIG_SUN4M_ROM
        check_fw_cfg();
#endif
	openbios_init();
	modules_init();
        PUSH(qemu_machine_type);
        feval("to sparc32-id");
        platform_init();
        ob_init_mmu();
#ifndef CONFIG_SUN4M_ROM
        fword("sparc32-choose-tree");
#endif
        if (hwdef->iounit_base)
            ob_init_iounit(hwdef->iounit_base);
        else
            ob_init_iommu(hwdef->iommu_base);
        device_end();
        feval("my-self");
        saved_self = POP();
        feval("0 to my-self");

        sparc32_bind_words();
        bind_func("(set-int-regs)", forth_set_int_regs);
        arch_bind_hooks();

#ifdef CONFIG_DRIVER_OBIO
        fword("sparc32-set-machine");

        if (hwdef->iounit_base) {
            fword("sun4d-probe-bootbus");
        } else {
            PUSH(qemu_machine_type);
            fword("sparc32-probe-obio");
        }
        start_ticks();

#ifndef CONFIG_SUN4M_ROM
        ob_smp_init(fw_cfg_read_i32(FW_CFG_RAM_SIZE));
#endif
        fword("(nvconf-init)");
        fword("tty-properties");
#endif
#ifdef CONFIG_DRIVER_SBUS
#ifdef CONFIG_DEBUG_CONSOLE_VIDEO
#ifdef CONFIG_SUN4M_ROM
	PUSH(1024);
	PUSH(768);
	fword("(setup-video)");
#else
	fword("setup-video");
#endif
#endif
        PUSH(qemu_machine_type);
        fword(hwdef->iounit_base ? "sun4d-probe-sbus" : "sparc32-probe-sbus");
        push_str(hwdef->iounit_base ? ":e" : ":d");
        fword("sun-cdrom-alias");
#ifndef CONFIG_SUN4M_ROM
        PUSH(qemu_machine_type);
        fword("sparc32-probe-vsimms");
#endif
#endif
	device_end();
        PUSH(saved_self);
        feval("to my-self");

        PUSH(get_psr());
        fword("sparc32-make-cpus");

        /* The console as the old romvec interface describes it */
        fword(SET_CONSOLE);
        if (POP()) {
            obp_stdin = PROMDEV_KBD;
            obp_stdout = PROMDEV_SCREEN;
        } else {
            obp_stdin = PROMDEV_TTYA;
            obp_stdout = PROMDEV_TTYA;
        }

	/* Initialiase openprom romvec */
        romvec = init_openprom();

	platform_boot_init();

	bind_func("platform-boot", boot );
	bind_func("(arch-go)", setup_romvec );
}

int openbios(void)
{
        unsigned int i;

        for (i = 0; i < sizeof(hwdefs) / sizeof(struct hwdef); i++) {
            if (hwdefs[i].machine_id_low <= qemu_machine_type &&
                hwdefs[i].machine_id_high >= qemu_machine_type) {
                hwdef = &hwdefs[i];
                break;
            }
        }
        if (!hwdef)
            arch_halt(); // Internal inconsistency, hang

#ifdef CONFIG_DEBUG_CONSOLE
        init_console(arch_console_ops);
#endif
        /* Make sure we setup OFMEM before the MMU as we need malloc() to setup page tables */
        ofmem_init();

#ifdef CONFIG_DRIVER_SBUS
        init_mmu();
#endif
#ifdef CONFIG_DEBUG_CONSOLE
#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
#ifdef CONFIG_MRCOFFEE
	js1_uart_init();
#else
	escc_uart_init(hwdef->serial_base | (CONFIG_SERIAL_PORT? 0ULL: 4ULL),
                  CONFIG_SERIAL_SPEED);
#endif
#endif
#endif

        collect_sys_info(&sys_info);

#ifdef CONFIG_DEBUG_BOOT
	printk("initializing memory...");
#endif

	init_memory(HEAP_VIRT(HEAP_SIZE), HEAP_SIZE);

#ifdef CONFIG_DEBUG_BOOT
	printk("done\n");
#endif

	return start_forth(arch_init);
}
