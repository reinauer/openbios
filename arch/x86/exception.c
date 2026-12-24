#include "config.h"
#include "libopenbios/bindings.h"
#include "kernel/stack.h"
#include "asm/types.h"
#include "../../kernel/vtf_image.h"



#ifdef CONFIG_AMD64
struct eregs {
	uint64_t r15, r14, r13, r12, r11, r10, r9, r8;
	uint64_t rdi, rsi, rbp, rbx, rdx, rcx, rax;
	uint64_t vector;
	uint64_t error_code;
	uint64_t pc;
	uint64_t cs;
	uint64_t rflags;
	uint64_t rsp;
	uint64_t ss;
};
#else
struct eregs {
	uint32_t eax, ecx, edx, ebx, esp, ebp, esi, edi;
	uint32_t vector;
	uint32_t error_code;
	uint32_t pc;
	uint32_t cs;
	uint32_t eflags;
};
#endif

static const char * const exception_names[]= {
	"division by zero",
	"single step",
	"NMI",
	"breakpoint",
	"interrupt overflow",
	"bound range exceeded",
	"invalid opcode",
	"device unavailable",
	"double fault",
	"FPU segment overrun",
	"invalid TSS",
	"segment not present",
	"stack exception",
	"general protection fault",
	"page fault",
	"reserved",
	"floating point exception",
	"alignment check",
	"machine check exception",
};

void do_nothing(void);
void do_nothing(void)
{
	printk("Doing nothing\n");
}

extern int x86_probe_read(ucell addr, int size, ucell *val);
extern int x86_probe_write(ucell addr, int size, ucell val);
extern void x86_peek_recovery(void);

volatile int x86_peek_active = 0;
volatile int x86_peek_fault = 0;

void x86_arch_peek(void);
void x86_arch_peek(void)
{
	ucell size = POP();
	ucell addr = POP();
	ucell val = 0;
	int err;

	x86_peek_fault = 0;
	x86_peek_active = 1;
	__asm__ __volatile__("" ::: "memory");
	err = x86_probe_read(addr, size, &val);
	x86_peek_active = 0;

	if (err || x86_peek_fault) {
		PUSH(0);
	} else {
		PUSH(val);
		PUSH(-1);
	}
}

void x86_arch_poke(void);
void x86_arch_poke(void)
{
	ucell size = POP();
	ucell addr = POP();
	ucell val = POP();
	int err;

	x86_peek_fault = 0;
	x86_peek_active = 1;
	__asm__ __volatile__("" ::: "memory");
	err = x86_probe_write(addr, size, val);
	x86_peek_active = 0;

	if (err || x86_peek_fault) {
		PUSH(0);
	} else {
		PUSH(-1);
	}
}

#ifdef CONFIG_AMD64
static unsigned long read_cr2(void)
{
	unsigned long val;

	__asm__ __volatile__("mov %%cr2, %0" : "=r"(val));
	return val;
}
#endif

static void dump_registers(const struct eregs *info)
{
#ifdef CONFIG_AMD64
	printk(" @ %02lx:%016lx - Halting\n"
		"Code: %ld rflags: %08lx cr2: %016lx\n"
		"rax: %016lx rbx: %016lx rcx: %016lx\n"
		"rdx: %016lx rsi: %016lx rdi: %016lx\n"
		"rbp: %016lx rsp: %016lx r8:  %016lx\n"
		"r9:  %016lx r10: %016lx r11: %016lx\n"
		"r12: %016lx r13: %016lx r14: %016lx\n"
		"r15: %016lx\n",
		info->cs, info->pc, info->error_code, info->rflags, read_cr2(),
		info->rax, info->rbx, info->rcx,
		info->rdx, info->rsi, info->rdi,
		info->rbp, info->rsp, info->r8,
		info->r9, info->r10, info->r11,
		info->r12, info->r13, info->r14, info->r15);
#else
	printk(
		" @ %02x:%08lx - Halting\n"
		"Code: %d eflags: %08lx\n"
		"eax: %08lx ebx: %08lx ecx: %08lx edx: %08lx\n"
		"edi: %08lx esi: %08lx ebp: %08lx esp: %08lx\n",
		info->cs, (unsigned long)info->pc,
		info->error_code, (unsigned long)info->eflags,
		(unsigned long)info->eax, (unsigned long)info->ebx,
		(unsigned long)info->ecx, (unsigned long)info->edx,
		(unsigned long)info->edi, (unsigned long)info->esi,
		(unsigned long)info->ebp, (unsigned long)info->esp);
#endif
}

void x86_exception(struct eregs *info);
void x86_exception(struct eregs *info)
{
	if (x86_peek_active &&
	    (info->vector == 12 || info->vector == 13 || info->vector == 14 ||
	     info->vector == 17 || info->vector == 18)) {
		x86_peek_fault = 1;
		info->pc = (ucell)x86_peek_recovery;
		return;
	}
	if(info->vector <= 18) {
		printk("\nUnexpected Exception: %s",
				exception_names[info->vector]);
	} else {
		printk("\nUnexpected Exception: %d", (int)info->vector);
	}

	dump_registers(info);

	vtf_dump_state(0, (uintptr_t)info->pc, 0);
        printk("dstackcnt=%d rstackcnt=%d\n",
               dstackcnt, rstackcnt);

	rstackcnt=0;
	dstackcnt=0;

	PC=findword("outer-interpreter");

	info->pc=(ucell)&do_nothing;

/*
	for (;;)
		asm("hlt;");
		;
*/
}
