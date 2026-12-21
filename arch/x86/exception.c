#include "config.h"
#include "libopenbios/bindings.h"
#include "kernel/stack.h"
#include "asm/types.h"



/* program counter */
extern ucell            PC;

extern unsigned char    *dict;
extern cell             dicthead;
extern ucell            *last;



struct eregs {
	uint32_t eax, ecx, edx, ebx, esp, ebp, esi, edi;
	uint32_t vector;
	uint32_t error_code;
	uint32_t eip;
	uint32_t cs;
	uint32_t eflags;
};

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

extern int x86_probe_read(uint32_t addr, int size, uint32_t *val);
extern int x86_probe_write(uint32_t addr, int size, uint32_t val);
extern void x86_peek_recovery(void);

volatile int x86_peek_active = 0;
volatile int x86_peek_fault = 0;

void x86_arch_peek(void);
void x86_arch_peek(void)
{
	ucell size = POP();
	uint32_t addr = (uint32_t)POP();
	uint32_t val = 0;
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
	uint32_t addr = (uint32_t)POP();
	uint32_t val = (uint32_t)POP();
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

void x86_exception(struct eregs *info);
void x86_exception(struct eregs *info)
{
	if (x86_peek_active &&
	    (info->vector == 12 || info->vector == 13 || info->vector == 14 ||
	     info->vector == 17 || info->vector == 18)) {
		x86_peek_fault = 1;
		info->eip = (uint32_t)x86_peek_recovery;
		return;
	}
	if(info->vector <= 18) {
		printk("\nUnexpected Exception: %s",
				exception_names[info->vector]);
	} else {
		printk("\nUnexpected Exception: %d", info->vector);
	}

	printk(
		" @ %02x:%08lx - Halting\n"
		"Code: %d eflags: %08lx\n"
		"eax: %08lx ebx: %08lx ecx: %08lx edx: %08lx\n"
		"edi: %08lx esi: %08lx ebp: %08lx esp: %08lx\n",
		info->cs, (unsigned long)info->eip,
		info->error_code, (unsigned long)info->eflags,
		(unsigned long)info->eax, (unsigned long)info->ebx,
		(unsigned long)info->ecx, (unsigned long)info->edx,
		(unsigned long)info->edi, (unsigned long)info->esi,
		(unsigned long)info->ebp, (unsigned long)info->esp);

        printk("\ndict=0x%x here=0x%x(dict+0x%x) pc=0x%x(dict+0x%x)\n",
               (ucell)dict, (ucell)dict + dicthead, dicthead, PC, PC - (ucell) dict);
        printk("dstackcnt=%d rstackcnt=%d\n",
               dstackcnt, rstackcnt);

	rstackcnt=0;
	dstackcnt=0;

	PC=findword("outer-interpreter");

	info->eip=(uint32_t)&do_nothing;

/*
	for (;;)
		asm("hlt;");
		;
*/
}
