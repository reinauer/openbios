/* Trusted OpenBIOS guest on a paravirtual serial port. See COPYING. */
#include "config.h"
#include "asm/types.h"
#include "kernel/kernel.h"
#include "libc/string.h"
#include "kernel/stack.h"
#include "libopenbios/arch.h"
#include "libopenbios/console.h"
#include "libopenbios/heap.h"
#include "libopenbios/initprogram.h"
#include "libopenbios/openbios.h"
#include "libopenbios/startup.h"
#include "libopenbios/sys_info.h"
#include "hype.h"
#include "client.h"
#include "guest.h"
#include "hype-dict.h"

extern void guest_yield(void);
static volatile struct mailbox *const box = (void *)MAILBOX;
static int input = -1;
unsigned long isa_io_base, virt_offset;
struct context * volatile __context;
const struct arch_hooks arch_hooks;

static void yield(unsigned long op)
{
	box->op = op;
	guest_yield();
}

ucell hype_request(ucell op, ucell arg, ucell command, ucell peer)
{
	box->command = command;
	box->peer = peer;
	box->arg = arg;
	yield(op);
	return box->arg;
}

/* Service mode runs before the interpreter or allocator starts. */
static void serve(void)
{
	for (;;) {
		unsigned long offset = box->command, length = box->arg;
		void *store = (void *)(SERVICE_STORE + offset);

		if (length > 65536 || offset > HYPE_SERVICE_SIZE - length)
			arch_halt();
		if (box->op)
			memcpy(store, (void *)SERVICE_BUFFER, length);
		else
			memcpy((void *)SERVICE_BUFFER, store, length);
		box->arg = 0;
		yield(HYPE_DISK_DONE);
	}
}

static void reg_read(void)
{
	ucell reg = POP();

	PUSH(hype_request(HYPE_REG_READ, 0, reg, 0));
}

static void reg_write(void)
{
	ucell reg = POP();
	ucell value = POP();

	hype_request(HYPE_REG_WRITE, value, reg, 0);
}

static int transmit(int ch)
{
	if (box->count == sizeof(box->output))
		yield(HYPE_FLUSH);
	box->output[box->count++] = ch;
	return ch;
}

static void uart_out(void) { transmit(POP()); }
static void uart_in(void) { PUSH(input); input = -1; }
static void detach(void) { yield(HYPE_DETACH); }

static void wait_key(void)
{
	yield(HYPE_WAIT_KEY);
	input = box->arg;
}

void arch_halt(void)
{
	for (;;)
		yield(HYPE_PANIC);
}

int arch_init_program(void) { return 0; }
unsigned int start_elf(void) { return 0; }

static void guest_init(void)
{
	static const char model[] = "OF Hype guest";
	phandle_t root;

	openbios_init();
	modules_init();
	hype_bind_client();
	bind_func("(uart-out)", uart_out);
	bind_func("(uart-in)", uart_in);
	bind_func("(wait-key)", wait_key);
	bind_func("detach", detach);
	root = find_dev("/");
	set_property(root, "banner-name", model, sizeof(model));
	set_int_property(root, "domain-id", box->id);
	PUSH(box->id);
	feval("to guest-id");
	fword("set-memory-reg");
	if (box->disk) {
		bind_func("(hype-reg@)", reg_read);
		bind_func("(hype-reg!)", reg_write);
		fword("guest-disk");
	}
	if (box->net) {
		fword("guest-net");
		hype_bind_net();
	}
	device_end();
}

int openbios(void)
{
	if (box->service)
		serve();
	init_console((struct _console_ops){ .putchar = transmit });
	heap_add_region((void *)0x1000000, 12UL << 20);
	memmap_add(&sys_info, 0, box->size, MEMRANGE_RAM);
	memmap_add(&sys_info, 0, 28UL << 20, MEMRANGE_FIRMWARE);
	PC = load_dictionary((const char *)guest_dict, guest_dict_len);
	if (!PC)
		arch_halt();
	forth_init();
	heap_bind_forth();
	PUSH_xt(bind_noname_func(guest_init));
	fword("PREPOST-initializer");
	enterforth((xt_t)PC);
	arch_halt();
}
