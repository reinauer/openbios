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
#include "arch/sparc32/ofmem_sparc32.h"
#include "iommu.h"
#include "sun4d.h"
#include "asm/asi.h"

int qemu_machine_type;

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

int memory_bank(unsigned int n, uint32_t *base, uint32_t *size)
{
    *base = n * hwdef->simm_size;
    *size = hwdef->simm_size;
    return n < qemu_mem_size / hwdef->simm_size;
}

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

static void ob_smp_init(unsigned long mem_size)
{
    /* See arch/sparc32/entry.S for memory layout */
    smp_header = (struct smp_cfg *)ofmem_map_io((uint64_t)(mem_size - 0x100),
                                                sizeof(struct smp_cfg));
}

static void forth_set_int_regs(void)
{
    intregs_base = (uintptr_t)POP();
}

/* The obio driver provides power-off and reset-all */
const struct arch_hooks arch_hooks = {
	.msecs = get_ticks,
};

static void
arch_init( void )
{
	char *cmdline;
        const char *kernel_cmdline;
        uint32_t temp;
        uint16_t machine_id;
        char buf[256];
        unsigned long mem_size;

        fw_cfg_init();

        fw_cfg_read(FW_CFG_SIGNATURE, buf, 4);
        buf[4] = '\0';

        printk("Configuration device id %s", buf);

        temp = fw_cfg_read_i32(FW_CFG_ID);
        machine_id = fw_cfg_read_i16(FW_CFG_MACHINE_ID);

        printk(" version %d machine id %d\n", temp, machine_id);

        if (temp != 1) {
            printk("Incompatible configuration device version, freezing\n");
            arch_halt();
        }

	openbios_init();
	modules_init();
#ifdef CONFIG_DRIVER_FW_CFG
        PUSH((ucell)fw_cfg_virt_base());
        fword("sparc32-probe-fw-cfg");
#endif
        ucell saved_self;
        ob_init_mmu();
        fword("sparc32-choose-tree");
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
        mem_size = fw_cfg_read_i32(FW_CFG_RAM_SIZE);
        fword("sparc32-set-machine");

        if (hwdef->iounit_base) {
            fword("sun4d-probe-bootbus");
        } else {
            PUSH(qemu_machine_type);
            fword("sparc32-probe-obio");
        }
        start_ticks();

        ob_smp_init(mem_size);
        fword("(nvconf-init)");
#endif
#ifdef CONFIG_DRIVER_SBUS
#ifdef CONFIG_DEBUG_CONSOLE_VIDEO
	fword("setup-video");
#endif
        PUSH(qemu_machine_type);
        fword(hwdef->iounit_base ? "sun4d-probe-sbus" : "sparc32-probe-sbus");
#endif
	device_end();
        PUSH(saved_self);
        feval("to my-self");

        PUSH(get_psr());
        fword("sparc32-make-cpus");

        /* The console as the old romvec interface describes it */
        fword("sparc-set-console");
        if (POP()) {
            obp_stdin = PROMDEV_KBD;
            obp_stdout = PROMDEV_SCREEN;
        } else {
            obp_stdin = PROMDEV_TTYA;
            obp_stdout = PROMDEV_TTYA;
        }

	/* Initialiase openprom romvec */
        romvec = init_openprom();

	kernel_size = fw_cfg_read_i32(FW_CFG_KERNEL_SIZE);
	if (kernel_size) {
		kernel_image = fw_cfg_read_i32(FW_CFG_KERNEL_ADDR);

		/* Map krnel memory a similar way to SILO */
		ofmem_map(PAGE_ALIGN(kernel_image), IMAGE_VIRT_ADDR, PAGE_ALIGN(kernel_size), -1);
	}

    kernel_cmdline = (const char *) fw_cfg_read_i32(FW_CFG_KERNEL_CMDLINE);
    if (kernel_cmdline) {
        cmdline = strdup(kernel_cmdline);
    } else {
        cmdline = strdup("");
    }
    obp_arg.argv[1] = cmdline;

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
    push_str(cmdline);
	fword("sparc32-set-options");
	
	bind_func("platform-boot", boot );
	bind_func("(arch-go)", setup_romvec );

        fword("sparc-set-uuid");
}

extern struct _console_ops arch_console_ops;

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
	escc_uart_init(hwdef->serial_base | (CONFIG_SERIAL_PORT? 0ULL: 4ULL),
                  CONFIG_SERIAL_SPEED);
#endif
#endif

        collect_sys_info(&sys_info);

#ifdef CONFIG_DEBUG_BOOT
	printk("initializing memory...");
#endif

	init_memory(OF_CODE_START - 8 * 1024 * 1024, 8 * 1024 * 1024);

#ifdef CONFIG_DEBUG_BOOT
	printk("done\n");
#endif

	return start_forth(arch_init);
}
