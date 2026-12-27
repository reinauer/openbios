/* Minimal PowerNV and Niagara reset boards. See COPYING. */
#include "config.h"
#include "asm/types.h"
#include "kernel/stack.h"
#include "libopenbios/arch.h"
#include "libopenbios/bindings.h"
#include "libopenbios/console.h"
#include "libopenbios/startup.h"
#include "libopenbios/sys_info.h"

#ifdef CONFIG_PPC64
#define UART 0x60300d00103f8UL
unsigned long isa_io_base = UART - 0x3f8;
#define RAM 0UL
#define RAM_SIZE (512UL << 20)
#else
#define UART 0x1f10000000UL
unsigned long isa_io_base = UART;
#define RAM 0x80000000UL
#define RAM_SIZE (256UL << 20)
#endif

static volatile unsigned char *const serial = (void *)UART;

static int transmit(int ch)
{
	while (!(serial[5] & 0x20))
		;
	serial[0] = ch;
	return ch;
}

static void uart_out(void) { transmit(POP()); }
static void uart_in(void) { PUSH((serial[5] & 1) ? serial[0] : -1); }

void board_early_console_init(void)
{
	init_console((struct _console_ops){ .putchar = transmit });
}

void board_init(struct sys_info *info)
{
	bind_func("(uart-out)", uart_out);
	bind_func("(uart-in)", uart_in);
	fword("set-memory-reg");
}

void board_memmap_init(struct sys_info *info)
{
	memmap_add(info, RAM, RAM_SIZE, MEMRANGE_RAM);
}

static unsigned long long msecs(void)
{
	unsigned long ticks;
#ifdef CONFIG_PPC64
	asm volatile("mftb %0" : "=r"(ticks));
	return ticks / 512000;
#else
	asm volatile("rd %%tick, %0" : "=r"(ticks));
	return (ticks & (~0UL >> 1)) / 100000;
#endif
}

void arch_halt(void) { for (;;) ; }
unsigned long board_find_dtb(void) { return 0; }
void arch_memory_init(struct sys_info *info, void *end) { }
void arch_start_program(uintptr_t address) { }
int arch_probe_read(uintptr_t addr, int size, ucell *val) { return -1; }
int arch_probe_write(uintptr_t addr, int size, ucell val) { return -1; }
const struct arch_hooks arch_hooks = { .msecs = msecs };
