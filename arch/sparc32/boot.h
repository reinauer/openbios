/* tag: openbios loader prototypes for sparc32
 *
 * Copyright (C) 2004 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#define INITRD_VIRT_ADDR    0x60000000
#define IMAGE_VIRT_ADDR     0x4000

// boot.c
extern const char *bootpath;
extern void boot(void);
extern void setup_romvec(void);
extern void start_ticks(void);
extern void restart_ticks(void);

// vectors.S
extern char trap_table[];
extern unsigned long long get_ticks(void);
#ifdef CONFIG_SUN4C
extern int screen_lost(const char *text, int len);
#endif

// sys_info.c
extern unsigned int qemu_mem_size;
extern void collect_sys_info(struct sys_info *info);

// romvec.c
extern struct linux_arguments_v0 obp_arg;
extern const void *romvec;
extern char obp_stdin, obp_stdout;

// openbios.c
extern int qemu_machine_type;

// arch/sparc32/lib.c
struct linux_mlist_v0;
extern struct linux_mlist_v0 *ptphys;
extern struct linux_mlist_v0 *ptmap;
extern struct linux_mlist_v0 *ptavail;

void ob_init_mmu(void);
void sparc32_register_heap_slab(unsigned long va, phys_addr_t pa, unsigned long size);

// mmu-srmmu.c or mmu-sun4c.c
void init_mmu(void);
void mmu_bind_words(void);

// openbios.c or sun4c.c: false behind the last bank
int memory_bank(unsigned int n, uint32_t *base, uint32_t *size);

// common.c
void init_memory(ucell virt, ucell size);
void sparc32_bind_words(void);
int start_forth(void (*init)(void));

// mmu-sun4c.c
void init_dvma(void);
unsigned int mmu_contexts(void);
unsigned int mmu_pmegs(void);
#ifdef CONFIG_SUN4
uint32_t firmware_memory(void);
void dvma_keep(void);
void *dvma_enter(void *buffer);
void dvma_leave(void);

// romvec-sun4.c
void init_sun4_vector(void);
void sun4_boot_param(void);
#endif
