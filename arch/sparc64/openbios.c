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
#include "context.h"
#include "libopenbios/initprogram.h"
#include "drivers/drivers.h"
#include "kernel/kernel.h"
#include "libopenbios/sys_info.h"
#include "openbios.h"
#include "drivers/pci.h"
#include "asm/pci.h"
#include "boot.h"
#include "drivers/timer.h"
#define NO_QEMU_PROTOS
#include "arch/common/fw_cfg.h"
#include "arch/sparc64/ofmem_sparc64.h"
#include "libopenbios/heap.h"
#include "spitfire.h"
#include "pstate.h"
#include "cpustate.h"
#include "libc/vsprintf.h"

#define APB_SPECIAL_BASE     0x1fe00000000ULL

#define MEMORY_SIZE     (8*1024*1024)   /* 8M ram for hosted system */

/* Processors that wait in entry.S */
struct cpu_mailbox {
    volatile uint64_t magic, entry, arg, stack;
} cpu_mailbox[MAX_CPUS];

/* The entries for the heap, that each processor has to lock in its TLB */
unsigned long heap_tlb_virt, heap_tlb_data;

#define CPU_STACK_SIZE 0x8000

/* ( cpu entry arg -- started? ) */
static void
start_cpu(void)
{
    ucell arg = POP();
    ucell entry = POP();
    ucell cpu = POP();
    struct cpu_mailbox *box;
    int i;

    if (cpu == 0 || cpu >= MAX_CPUS) {
        PUSH(0);
        return;
    }
    box = &cpu_mailbox[cpu];
    if (!_fcstack_ptr[cpu]) {
        /* For its TLB misses, and until the program has its own */
        char *stack = malloc(CPU_STACK_SIZE);

        if (!stack) {
            PUSH(0);
            return;
        }
        stack = (char *)(((unsigned long)stack + CPU_STACK_SIZE) & ~15UL);
        box->stack = (unsigned long)stack;
        _fcstack_ptr[cpu] = stack - 2048;
    }
    box->entry = entry;
    box->arg = arg;
    asm volatile("membar #StoreStore" : : : "memory");
    box->magic = CPU_MAILBOX_MAGIC;

    /* One that is not there, or runs already, does not answer */
    for (i = 0; i < 300 && box->magic; i++)
        mdelay(1);
    if (box->magic) {
        box->magic = 0;
        PUSH(0);
    } else {
        PUSH(-1);
    }
}

/*
  ( addr -- ? )
*/

static void
set_trap_table(void)
{
    unsigned long addr;
    volatile struct context *ctx = __context;

    addr = POP();

    /* Update %tba to be updated on exit */
    ctx->tba = (uint64_t)addr;
}

/* The host bridges, by their PCI ID. The I/O ports are those of the bus with
 * the devices of the board. */
static const struct host_bridge {
    unsigned int id;
    unsigned long io_base;
    const char *power;
} host_bridges[] = {
    { 0xa000, 0x1fe02000000ULL, "/pci/pci@1,1/ebus/power" },    /* sabre */
    { 0x8000, 0x1fe02010000ULL, "/pci@1f,4000/ebus/power" },    /* psycho */
    { 0x8001, 0x7ffef000000ULL, "/pci@8,700000/ebus/power" },   /* schizo */
    { 0xa801, 0x7fe01000000ULL, "/pci@1e,600000/ebus/power" },  /* tomatillo */
}, *host_bridge = host_bridges;

/* Reset control register is defined in 17.2.7.3 of US IIi User Manual. The
 * bridges of UltraSPARC III have none: there the CPU starts again at the
 * vector for a software reset. */
static void
sparc64_reset_all(void)
{
    unsigned long addr = 0x1fe0000f020ULL;
    unsigned long val = 1 << 29;

    if (host_bridge->id == 0x8001 || host_bridge->id == 0xa801) {
        asm volatile("sir 0");
        return;
    }
    asm("stxa %0, [%1] 0x15\n\t"
        : : "r" (val), "r" (addr) : "memory");
}

/* Power off */
static void
sparc64_power_off(void)
{
    /* Locate address of ebus power device */
    phandle_t ph;
    uint32_t addr;
    volatile uint32_t *p;
    int len;

    ph = find_dev(host_bridge->power);
    if (ph) {
        addr = get_int_property(ph, "address", &len);

        if (len) {
            /* Set bit 24 to invoke power off */
            p = cell2pointer(addr);
            *p = 0x1000000;
        }
    }
}

/* PCI Target Address Space Register (see UltraSPARC IIi User's Manual
  section 19.3.0.4) */
#define PBM_PCI_TARGET_AS              0x2028
#define PBM_PCI_TARGET_AS_CD_ENABLE    0x40

static void
sparc64_set_tas_register(unsigned long val)
{
    unsigned long addr = APB_SPECIAL_BASE + PBM_PCI_TARGET_AS;

    asm("stxa %0, [%1] 0x15\n\t"
        : : "r" (val), "r" (addr) : "memory");
}

/* PCI Bus I/O space */
unsigned long isa_io_base = APB_SPECIAL_BASE + 0x2000000ULL;

/* This is the configuration space of sabre and psycho. A board with another
 * bridge has its PCI ID there, too. */
static void
find_host_bridge(void)
{
    unsigned int id = in_le32((unsigned *)(APB_SPECIAL_BASE + 0x1000000ULL));
    unsigned int i;

    for (i = 0; i < sizeof(host_bridges) / sizeof(host_bridges[0]); i++) {
        if (id == (host_bridges[i].id << 16 | 0x108e))
            host_bridge = &host_bridges[i];
    }
    isa_io_base = host_bridge->io_base;
}

/* Move a block through a 16 bit port. ( port buf bytes -- ) */
static void
sparc64_port_insw(void)
{
    ucell n = POP() / 2;
    uint8_t *buf = cell2pointer(POP());
    volatile uint16_t *port = (uint16_t *)(POP() + isa_io_base);

    for (; n; n--, buf += 2) {
        uint16_t val = in_be16(port);

        buf[0] = val >> 8;
        buf[1] = val;
    }
}

static void
sparc64_port_outsw(void)
{
    ucell n = POP() / 2;
    const uint8_t *buf = cell2pointer(POP());
    volatile uint16_t *port = (uint16_t *)(POP() + isa_io_base);

    for (; n; n--, buf += 2)
        out_be16(port, buf[0] << 8 | buf[1]);
}

/* space?@ and space?! words */
static uint8_t
sparc64_asi_loadb(uint8_t asi, unsigned long address)
{
    uint8_t asi_save;
    uint8_t ret = 0;
    
    __asm__ __volatile__("rd %%asi, %0" : "=r" (asi_save));
    __asm__ __volatile__("wr %0, 0, %%asi" : : "r" (asi));
    
    __asm__ __volatile__("lduba [%1] %%asi, %0"
        : "=r" (ret)
        : "r" (address));
    
    __asm__ __volatile__("wr %0, 0, %%asi" : : "r" (asi_save));
    
    return ret;
}

/* spacec@ */
static void
spacec_read(void)
{
    uint8_t ret;
    
    uint8_t asi = POP();
    ucell address = POP();
    
    ret = sparc64_asi_loadb(asi, address);
    
    PUSH(ret);
}

static uint16_t
sparc64_asi_loadw(uint8_t asi, unsigned long address)
{
    uint8_t asi_save;
    uint16_t ret;
    
    __asm__ __volatile__("rd %%asi, %0" : "=r" (asi_save));
    __asm__ __volatile__("wr %0, 0, %%asi" : : "r" (asi));
    
    __asm__ __volatile__("lduha [%1] %%asi, %0"
        : "=r" (ret)
        : "r" (address));
    
    __asm__ __volatile__("wr %0, 0, %%asi" : : "r" (asi_save));
    
    return ret;
}

/* spacew@ */
static void
spacew_read(void)
{
    uint16_t ret;
    
    uint8_t asi = POP();
    ucell address = POP();
    
    ret = sparc64_asi_loadw(asi, address);
    
    PUSH(ret);
}

static uint32_t
sparc64_asi_loadl(uint8_t asi, unsigned long address)
{
    uint8_t asi_save;
    uint32_t ret;
    
    __asm__ __volatile__("rd %%asi, %0" : "=r" (asi_save));
    __asm__ __volatile__("wr %0, 0, %%asi" : : "r" (asi));

    __asm__ __volatile__("lduwa [%1] %%asi, %0"
        : "=r" (ret)
        : "r" (address));
    
    __asm__ __volatile__("wr %0, 0, %%asi" : : "r" (asi_save));
    
    return ret;
}

/* spacel@ */
static void
spacel_read(void)
{
    uint32_t ret;
    
    uint8_t asi = POP();
    ucell address = POP();
    
    ret = sparc64_asi_loadl(asi, address);
    
    PUSH(ret);
}

static uint64_t
sparc64_asi_loadx(uint8_t asi, unsigned long address)
{
    uint8_t asi_save;
    uint64_t ret = 0;
    
    __asm__ __volatile__("rd %%asi, %0" : "=r" (asi_save));
    __asm__ __volatile__("wr %0, 0, %%asi" : : "r" (asi));
    
    __asm__ __volatile__("ldxa [%1] %%asi, %0"
        : "=r" (ret)
        : "r" (address));
    
    __asm__ __volatile__("wr %0, 0, %%asi" : : "r" (asi_save));
    
    return ret;
}

/* spacex@ */
static void
spacex_read(void)
{
    uint64_t ret;
    
    uint8_t asi = POP();
    ucell address = POP();
    
    ret = sparc64_asi_loadx(asi, address);
    
    PUSH(ret);
}

/* spacec! ( byte addr asi -- ) */
static void
spacec_write(void)
{
    uint8_t asi = POP();
    ucell address = POP();
    uint8_t val = (uint8_t)POP();
    uint8_t asi_save;

    __asm__ __volatile__("rd %%asi, %0" : "=r" (asi_save));
    __asm__ __volatile__("wr %0, 0, %%asi" : : "r" (asi));
    __asm__ __volatile__("stba %0, [%1] %%asi" : : "r" (val), "r" (address));
    __asm__ __volatile__("wr %0, 0, %%asi" : : "r" (asi_save));
}

/* spacew! ( word addr asi -- ) */
static void
spacew_write(void)
{
    uint8_t asi = POP();
    ucell address = POP();
    uint16_t val = (uint16_t)POP();
    uint8_t asi_save;

    __asm__ __volatile__("rd %%asi, %0" : "=r" (asi_save));
    __asm__ __volatile__("wr %0, 0, %%asi" : : "r" (asi));
    __asm__ __volatile__("stha %0, [%1] %%asi" : : "r" (val), "r" (address));
    __asm__ __volatile__("wr %0, 0, %%asi" : : "r" (asi_save));
}

/* spacel! ( quad addr asi -- ) */
static void
spacel_write(void)
{
    uint8_t asi = POP();
    ucell address = POP();
    uint32_t val = (uint32_t)POP();
    uint8_t asi_save;

    __asm__ __volatile__("rd %%asi, %0" : "=r" (asi_save));
    __asm__ __volatile__("wr %0, 0, %%asi" : : "r" (asi));
    __asm__ __volatile__("stwa %0, [%1] %%asi" : : "r" (val), "r" (address));
    __asm__ __volatile__("wr %0, 0, %%asi" : : "r" (asi_save));
}

static void sparc64_boot_config_init(void)
{
    char *obio_cmdline;
    uint32_t size = 0;
    char buf[256];
    uint32_t temp;
    uint16_t machine_id;
    unsigned long ver;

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

    kernel_size = fw_cfg_read_i32(FW_CFG_KERNEL_SIZE);
    if (kernel_size) {
        kernel_image = fw_cfg_read_i64(FW_CFG_KERNEL_ADDR);

        /* Map kernel memory the same as SILO */
        ofmem_map(PAGE_ALIGN(kernel_image) - 0x4000, IMAGE_VIRT_ADDR, PAGE_ALIGN(kernel_size), -1);
    }

    size = fw_cfg_read_i32(FW_CFG_CMDLINE_SIZE);
    if (size) {
	obio_cmdline = (char *)malloc(size + 1);
        fw_cfg_read(FW_CFG_CMDLINE_DATA, obio_cmdline, size);
	obio_cmdline[size] = '\0';
    } else {
	obio_cmdline = strdup("");    
    }

    initrd_size = fw_cfg_read_i32(FW_CFG_INITRD_SIZE);
    if (initrd_size) {
        initrd_image = fw_cfg_read_i32(FW_CFG_INITRD_ADDR);

        /* Map initrd memory the same as SILO  */
        ofmem_map(PAGE_ALIGN(initrd_image), INITRD_VIRT_ADDR, PAGE_ALIGN(initrd_size), -1);
    }

    if (kernel_size)
        printk("kernel phys %llx virt %x size 0x%llx\n", kernel_image, IMAGE_VIRT_ADDR + 0x4000, kernel_size);
    if (initrd_size)
        printk("initrd phys %llx virt %x size 0x%llx\n", initrd_image, INITRD_VIRT_ADDR, initrd_size);
    if (size)
        printk("kernel cmdline %s\n", obio_cmdline);

    asm("rdpr %%ver, %0\n"
        : "=r"(ver) :);
    bind_func("(sparc64-start-cpu)", start_cpu);
    feval("['] (sparc64-start-cpu) to (cpu-go)");
    if (host_bridge->id == 0x8001 || host_bridge->id == 0xa801)
        feval("true to safari?");
    PUSH(ver);
    fword("sparc64-make-cpus");

    push_str("/openprom/client-services");
    fword("find-device");
    bind_func("SUNW,set-trap-table", set_trap_table);
    feval("['] sparc64-start-cpu to (start-cpu)");

    fword("sparc64-set-root");

    ob_mmu_init();

    push_str(obio_cmdline);
    fword("sparc64-set-options");
    free(obio_cmdline);

    fword("sparc-set-console");
    POP();
}

void setup_timers(void)
{
}

void udelay(unsigned int usecs)
{
    volatile int i;

    for (i = 0; i < usecs * 100; i++);
}

void ndelay(unsigned int nsecs)
{
    udelay((nsecs + 999) / 1000);
}

void mdelay(unsigned int msecs)
{
    udelay(msecs * 1000);
}

static void init_memory(void)
{
    phys_addr_t phys;
    ucell virt;

    /* Claim a 4M-aligned locked-TTE reserved slab from OFMEM for the unified C/Forth heap */
    phys = ofmem_claim_phys(-1, MEMORY_SIZE, PAGE_SIZE_4M);
    if (!phys)
        printk("panic: not enough physical memory on host system.\n");

    virt = ofmem_claim_virt(-1, MEMORY_SIZE, PAGE_SIZE_4M);
    if (!virt)
        printk("panic: not enough virtual memory on host system.\n");

    ofmem_map(phys, virt, MEMORY_SIZE,
              ofmem_arch_default_translation_mode(phys) | SPITFIRE_TTE_LOCKED);

    heap_tlb_virt = virt;
    heap_tlb_data = SPITFIRE_TTE_VALID | 6ULL << 60 /* 4 MiB */ | phys |
        ofmem_arch_default_translation_mode(phys) | SPITFIRE_TTE_LOCKED;

    sparc64_register_heap_slab(virt, phys, MEMORY_SIZE);
    heap_add_region(cell2pointer(virt), MEMORY_SIZE);
}

/* ( size -- virt ) */
static void
dma_alloc(void)
{
    ucell size = POP();
    ucell addr;
    int ret;

    /* OpenBIOS doesn't enable the sun4u IOMMU so we can fall back to
     * using ofmem_posix_memalign */
    ret = ofmem_posix_memalign((void *)&addr, PAGE_SIZE, size);

    if (ret) {
        PUSH(0);
    } else {
        PUSH(addr);
    }
}

/* ( virt size cacheable? -- devaddr ) */
static void
dma_map_in(void)
{
    ucell mode;
    phys_addr_t phys;

    POP();
    POP();
    ucell virt = POP();

    phys = ofmem_translate(virt, &mode);
    PUSH((phys != (phys_addr_t)-1) ? (ucell)phys : virt);
}

/* ( virt devaddr size -- ) */
static void
dma_sync(void)
{
    POP();
    POP();
    POP();
    __asm__ __volatile__("membar #Sync" ::: "memory");
}

extern volatile uint64_t *obp_ticks_pointer;
extern void sparc64_arch_peek(void);
extern void sparc64_arch_poke(void);

static unsigned long long
sparc64_get_msecs(void)
{
    uint64_t pstate, pil, tick, ticks_ms, obp_ms = 0;

    asm volatile("rdpr %%pstate, %0" : "=r"(pstate));
    asm volatile("rdpr %%pil, %0" : "=r"(pil));
    asm volatile("rd %%tick, %0" : "=r"(tick));
    tick &= 0x7fffffffffffffffULL;
    ticks_ms = (tick * 1000ULL) / 100000000ULL;

    if (obp_ticks_pointer)
        obp_ms = *obp_ticks_pointer;

    if (obp_ms != 0 && (pstate & PSTATE_IE) && pil < 14) {
        return obp_ms > ticks_ms ? obp_ms : ticks_ms;
    }
    return ticks_ms;
}

const struct arch_hooks arch_hooks = {
    .msecs = sparc64_get_msecs,
    .power_off = sparc64_power_off,
    .reset = sparc64_reset_all,
};

static void
sparc64_pci_map_io(void)
{
    ucell size = POP();
    ucell hi = POP();
    ucell lo = POP();
    phys_addr_t phys = (phys_addr_t)lo;
    phys_addr_t off = phys & (PAGE_SIZE - 1);
    ucell aligned = PAGE_ALIGN(off + size);
    ucell virt;

    (void)hi;
    phys &= ~(PAGE_SIZE - 1);
    ofmem_claim_phys(phys, aligned, 0);
    virt = ofmem_claim_virt(-1, aligned, aligned);
    if (virt == (ucell)-1) {
        PUSH(-1);
        return;
    }
    ofmem_map(phys, virt, aligned, ofmem_arch_io_translation_mode(phys));
    PUSH(virt + off);
}

/* ( virt size -- ) */
static void
sparc64_pci_unmap_io(void)
{
    ucell size = POP();
    ucell virt = POP();
    ucell off = virt & (PAGE_SIZE - 1);
    ucell mode;
    phys_addr_t phys;

    virt -= off;
    phys = ofmem_translate(virt, &mode);
    /* The configuration space is always mapped, at its own address */
    if (phys == (phys_addr_t)-1 || phys == virt)
        return;
    size = PAGE_ALIGN(off + size);
    ofmem_unmap(virt, size);
    ofmem_release_virt(virt, size);
}

static void
sparc64_ofmem_map_io(void)
{
    ucell size = POP();
    ucell hi = POP();
    ucell lo = POP();
    phys_addr_t phys = (phys_addr_t)lo;

    (void)hi;
    PUSH(ofmem_map_io(phys, size));
}

static void
sparc64_pci_init(void)
{
    device_end();
    bind_func("(pci-map-io)", sparc64_pci_map_io);
    bind_func("(pci-unmap-io)", sparc64_pci_unmap_io);
    bind_func("(ofmem-map-io)", sparc64_ofmem_map_io);
    PUSH(host_bridge->id);
    fword("sparc64-probe-pci");
    push_str(":f");
    fword("sun-cdrom-alias");
}

static void
arch_init( void )
{
	openbios_init();
	modules_init();
#ifdef CONFIG_DRIVER_FW_CFG
        PUSH(CONFIG_FW_CFG_ADDR);
        fword("sparc64-probe-fw-cfg");
#endif

    bind_func("sparc64-dma-alloc", dma_alloc);
    feval("['] sparc64-dma-alloc to (dma-alloc)");
    bind_func("sparc64-dma-map-in", dma_map_in);
    feval("['] sparc64-dma-map-in to (dma-map-in)");
    bind_func("sparc64-dma-sync", dma_sync);
    feval("['] sparc64-dma-sync to (dma-sync)");

        /* Bind to space?@ / space?! functions before PCI probe */
        bind_func("spacec@", spacec_read);
        bind_func("spacew@", spacew_read);
        bind_func("spacel@", spacel_read);
        bind_func("spacex@", spacex_read);
        bind_func("spacec!", spacec_write);
        bind_func("spacew!", spacew_write);
        bind_func("spacel!", spacel_write);
        bind_func("(port-insw)", sparc64_port_insw);
        bind_func("(port-outsw)", sparc64_port_outsw);

        /* Point to the Forth obp-ticks variable before PCI probe so ms works */
        fword("obp-ticks");
        obp_ticks_pointer = cell2pointer(POP());
        arch_bind_hooks();

#ifdef CONFIG_DRIVER_PCI
        sparc64_pci_init();

        /* Set TAS register to match the virtual-dma properties
           set during sabre configure */
        if (host_bridge->id == 0xa000)
            sparc64_set_tas_register(PBM_PCI_TARGET_AS_CD_ENABLE);
#endif
        fword("(nvconf-init)");
        sparc64_boot_config_init();
        device_end();

        /* Bind fault-trapping peek/poke */
        bind_func("(sparc64-peek)", sparc64_arch_peek);
        bind_func("(sparc64-poke)", sparc64_arch_poke);
        feval("['] (sparc64-peek) to (arch-peek) ['] (sparc64-poke) to (arch-poke)");
        feval("['] (arch-peek-dispatch) to (peek) ['] (arch-poke-dispatch) to (poke)");

	bind_func("platform-boot", boot );
}

extern struct _console_ops arch_console_ops;

int openbios(void)
{
        find_host_bridge();

#ifdef CONFIG_DEBUG_CONSOLE
        init_console(arch_console_ops);
#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
	uart_init(CONFIG_SERIAL_PORT, CONFIG_SERIAL_SPEED);
#endif
        printk("OpenBIOS for Sparc64\n");
#endif

        ofmem_init();

        collect_sys_info(&sys_info);

#ifdef CONFIG_DEBUG_BOOT
	printk("initializing memory...");
#endif

	init_memory();

#ifdef CONFIG_DEBUG_BOOT
	printk("done\n");
#endif

	PC = load_dictionary((const char *)sys_info.dict_start,
			     (ucell)((uintptr_t)sys_info.dict_end -
				     (uintptr_t)sys_info.dict_start));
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
        printk("falling off...\n");
	return 0;
}
