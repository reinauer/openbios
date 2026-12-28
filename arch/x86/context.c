/* tag: x86  context switching
 *
 * 2003-10 by SONE Takeshi
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "kernel/kernel.h"
#include "segment.h"
#include "context.h"
#include "libopenbios/bindings.h"
#include "libopenbios/initprogram.h"
#include "libopenbios/sys_info.h"
#include "boot.h"
#include "openbios.h"
#include "relocate.h"

#define MAIN_STACK_SIZE 16384
#define IMAGE_STACK_SIZE 4096

#define debug printk

/* An entry of .rel.dyn. The addend is at the address that it is about. */
struct rel {
    uint32_t offset;
    uint32_t info;
};

#define R_386_RELATIVE 8

extern char _image_base, _bss, _ebss, _estack;
extern const struct rel _rel[], _erel[];

/* entry.S */
void i386_restart(void *stack, void *function, void *exit, void *arg)
    __attribute__((noreturn));

void apply_relocations(unsigned long base);
static void start_main(void); /* forward decl. */
static void start_relocated(struct context *boot);

/*
 * Main context structure
 * It is placed at the bottom of our stack, and loaded by assembly routine
 * to start us up.
 */
static struct context main_ctx __attribute__((section (".initctx"))) = {
    .gdt_base = (uint32_t) gdt,
    .gdt_limit = GDT_LIMIT,
    .cs = FLAT_CS,
    .ds = FLAT_DS,
    .es = FLAT_DS,
    .fs = FLAT_DS,
    .gs = FLAT_DS,
    .ss = FLAT_DS,
    .esp = (uint32_t) ESP_LOC(&main_ctx),
    .eip = (uint32_t) start_main,
    .return_addr = (uint32_t) __exit_context,
};

/* This is used by assembly routine to load/store the context which
 * it is to switch/switched.  */
struct context * volatile __context = &main_ctx;

/* Client program context */
static struct context *client_ctx;

/* Stack for loaded ELF image */
static uint8_t image_stack[IMAGE_STACK_SIZE];

/* Startup context */
static struct context *boot_ctx;

/* Pick up parameters given by bootloader to us */
static void get_boot_info(void)
{
    memset(&sys_info, 0, sizeof(sys_info));
    sys_info.boot_type = boot_ctx->eax;
    sys_info.boot_data = boot_ctx->ebx;
    sys_info.boot_arg = boot_ctx->param[0];
}

/* Correct the addresses in a copy of the image that starts at base. The gdb
 * script stops here to find out where the image moves to. */
void __attribute__((noinline)) apply_relocations(unsigned long base)
{
    unsigned long delta = base - (unsigned long)&_image_base;
    const struct rel *r;

    /* What is before _start is not in the copy */
    for (r = _rel; r < _erel; r++)
	if ((r->info & 0xff) == R_386_RELATIVE &&
	    r->offset >= (unsigned long)&_start)
	    *(uint32_t *)(r->offset + delta) += delta;
}

/* Continue in the copy of the image. Returns only if there is no room. */
static void relocate(void)
{
    unsigned long start = (unsigned long)&_start;
    unsigned long size = (unsigned long)&_end - start;
    unsigned long delta;

    delta = relocate_target(&sys_info, start, size);
    if (!delta)
	return;
    delta -= start;

    memcpy(&_start + delta, &_start, size);
    memset(&_bss + delta, 0, &_ebss - &_bss);
    apply_relocations((unsigned long)&_image_base + delta);

    i386_restart(&_estack + delta, (char *)start_relocated + delta,
		 (char *)__exit_context + delta, boot_ctx);
}

/*
 * Main starter
 * This is the C function that runs first.
 */
static void start_main(void)
{
    boot_ctx = __context;

    /* The console is not set up yet, so this is silent */
    get_boot_info();
    collect_sys_info(&sys_info);
    relocate();

    start_relocated(boot_ctx);
}

/* Runs at the final address. Returns to __exit_context. */
static void start_relocated(struct context *boot)
{
    struct {
	uint16_t limit;
	uint32_t base;
    } __attribute__((packed)) gdtr = { GDT_LIMIT, (uint32_t)gdt };
    int retval;

    /* The old copy of the table will be overwritten */
    __asm__ __volatile__("lgdt %0" : : "m"(gdtr));

    boot_ctx = boot;
    get_boot_info();
    init_exceptions();

    /* Set up client context */
    client_ctx = init_context(image_stack, sizeof image_stack, 1);
    __context = client_ctx;

    /* Start the real fun */
    retval = openbios();

    /* Pass return value to startup context. Bootloader may see it. */
    boot_ctx->eax = retval;

    /* Returning from here should jump to __exit_context */
    __context = boot_ctx;
}

/* Setup a new context using the given stack.
 */
struct context *
init_context(uint8_t *stack, uint32_t stack_size, int num_params)
{
    struct context *ctx;

    ctx = (struct context *)
	(stack + stack_size - (sizeof(*ctx) + num_params*sizeof(uint32_t)));
    memset(ctx, 0, sizeof(*ctx));

    return ctx;
}

/* init-program */
int
arch_init_program(void)
{
    struct context *ctx;
    ucell type, entry, param;

    ctx = client_ctx = init_context(image_stack, sizeof image_stack, 1);
    __context = ctx;

    /* Fill in reasonable default for flat memory model */
    ctx->gdt_base = (uint32_t)gdt;
    ctx->gdt_limit = GDT_LIMIT;
    ctx->cs = FLAT_CS;
    ctx->ds = FLAT_DS;
    ctx->es = FLAT_DS;
    ctx->fs = FLAT_DS;
    ctx->gs = FLAT_DS;
    ctx->ss = FLAT_DS;
    ctx->esp = (uint32_t)ESP_LOC(ctx);
    ctx->return_addr = (uint32_t)__exit_context;
    
    /* Set param */
    feval("load-state >ls.param @");
    param = POP();
    ctx->param[0] = param;

    /* Only elf-boot type has a param */
    feval("load-state >ls.file-type @");
    type = POP();
    if (type == 0) {
        ctx->eax = 0xe1fb007;
        ctx->ebx = param;
    }

    /* Set entry point */
    feval("load-state >ls.entry @");
    entry = POP();
    ctx->eip = entry;

    return 0;
}

/* Switch to another context. */
struct context *switch_to(struct context *ctx)
{
    struct context *save, *ret;

    debug("switching to new context:\n");
    save = __context;
    __context = ctx;
    asm ("pushl %cs; call __switch_context");
    ret = __context;
    __context = save;
    return ret;
}

/* Start ELF Boot or Linux bzImage client */
unsigned int start_elf(void)
{
    volatile struct context *ctx = __context;
    ucell type;

    feval("load-state >ls.file-type @");
    type = POP();
    if (type == 14) /* bzimage */
        return x86_bzimage_go();

    /* Keep the state the program left for .registers */
    ctx = switch_to((struct context *)ctx);
    __context = (struct context *)ctx;
    return ctx->eax;
}
