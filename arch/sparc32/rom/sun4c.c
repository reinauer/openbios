/*
 * Start of a sun4c machine from the ROM: find the memory, unpack the firmware
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "rom.h"
#include "arch/sparc32/sun4c.h"
#include "rom-sizes.h"

#define BANK_SIZE	0x1000000
#define MIN_BANK	0x100000
#define UNPACK_AT	0x40000		/* behind the memory of this program */

extern const uint8_t _payload[];
void rom_enter(uint32_t entry, struct rom_info *info);
void rom_main(void);
void rom_trap(unsigned int trap, uint32_t pc);

volatile uint32_t rom_fault;
static uint16_t probs[LZMA_PROBS];
static unsigned int next_pmeg;

/* The first serial port */
#define UART_CONTROL	(S4C_UART + 4)
#define UART_DATA	(S4C_UART + 6)

static void put_char(int c)
{
	unsigned int n;

	if (c == '\n')
		put_char('\r');
	for (n = 0; n < 100000 && !(s4c_control_byte(UART_CONTROL) & 4); n++)
		;
	s4c_set_control_byte(UART_DATA, c);
}

static void put_string(const char *s)
{
	while (*s)
		put_char(*s++);
}

static void put_hex(uint32_t value)
{
	int shift;

	for (shift = 28; shift >= 0; shift -= 4)
		put_char("0123456789abcdef"[value >> shift & 15]);
}

static void uart_init(void)
{
	/* 9600 baud from a clock of 4.9152 MHz, 8 bits, no parity */
	static const uint8_t setup[] = {
		9, 0x80, 4, 0x44, 11, 0x50, 12, 14, 13, 0, 14, 3, 3, 0xc1,
		5, 0xea,
	};
	unsigned int i;
	volatile unsigned int wait;

	for (i = 0; i < sizeof(setup); i++) {
		s4c_set_control_byte(UART_CONTROL, setup[i]);
		for (wait = 0; wait < 20; wait++)
			;
	}
}

static void halt(const char *why)
{
	put_string(why);
	for (;;)
		;
}

void rom_trap(unsigned int trap, uint32_t pc)
{
	put_string("\nTrap ");
	put_hex(trap);
	put_string(" at ");
	put_hex(pc);
	halt("\n");
}

static void map(uint32_t va, uint32_t phys, uint32_t size)
{
	for (; size; size -= S4C_PAGE_SIZE, va += S4C_PAGE_SIZE, phys += S4C_PAGE_SIZE) {
		if (s4c_segment(va) == s4c_segment(0))
			s4c_set_segment(va, next_pmeg++);
		s4c_set_pte(va, S4C_PTE_KERNEL | phys >> S4C_PAGE_SHIFT);
	}
}

static volatile uint8_t *device(uint32_t phys)
{
	s4c_set_pte(S4C_START_TEST,
		    S4C_PTE_KERNEL | S4C_PTE_IO | (phys >> S4C_PAGE_SHIFT & S4C_PTE_FRAME));
	return (volatile uint8_t *)S4C_START_TEST;
}

/* After a reset, the timer may still be on from before it. Reading the limit
 * of a counter ends its interrupt. */
static void interrupts_off(void)
{
	volatile uint32_t *timer;

	*device(S4C_INT_ENABLE) = 0;
	timer = (volatile uint32_t *)device(S4C_TIMER);
	(void)timer[1];
	(void)timer[3];
}

/* A word in the last page of the first 256 KB from this address */
static volatile uint32_t *look(uint32_t phys)
{
	s4c_set_pte(S4C_START_TEST, S4C_PTE_KERNEL | (phys + S4C_SEG_SIZE - S4C_PAGE_SIZE) >> S4C_PAGE_SHIFT);
	return (volatile uint32_t *)S4C_START_TEST;
}

static int store(uint32_t phys, uint32_t value)
{
	rom_fault = 0;
	look(phys)[0] = value;
	/* Something else on the bus, so that it does not show the old value */
	look(phys)[1] = ~value;
	return look(phys)[0] == value && !rom_fault;
}

/* Smaller banks appear again and again in their 16 MB */
static uint32_t bank_size(uint32_t base)
{
	uint32_t size;

	if (!store(base, 0x55aa33cc) || !store(base, base ^ 0xa5000000))
		return 0;
	if (base && look(0)[0] != 0xa5000000)
		return 0;			/* it is the first one */
	for (size = MIN_BANK; size < BANK_SIZE; size <<= 1) {
		if (!store(base + size, size))
			break;
		if (look(base)[0] != (base ^ 0xa5000000))
			break;
	}
	store(base, base ^ 0xa5000000);		/* one of them was here */
	return size;
}

/* Memory has the wrong parity until something is written */
static void clear(uint32_t phys, uint32_t size)
{
	uint32_t page, *p, *end;

	for (page = phys; page < phys + size; page += S4C_PAGE_SIZE) {
		s4c_set_pte(S4C_START_TEST, S4C_PTE_KERNEL | page >> S4C_PAGE_SHIFT);
		p = (uint32_t *)S4C_START_TEST;
		for (end = p + S4C_PAGE_SIZE / 4; p < end; p += 4)
			p[0] = p[1] = p[2] = p[3] = 0;
	}
}

void rom_main(void)
{
	static struct rom_info info;
	const uint32_t *from;
	uint32_t *to, *end;
	uint32_t base, size, top = 0, image;
	unsigned int i;

	uart_init();
	put_string("\nOpenBIOS\n");

	/* The test uses this program's memory, but not the last page of it.
	 * Clear nothing before all banks are known. */
	next_pmeg = S4C_START_PMEGS;
	interrupts_off();
	info.magic = ROM_INFO_MAGIC;
	info.num_banks = 0;
	for (base = 0; base < ROM_MAX_BANKS * BANK_SIZE; base += BANK_SIZE) {
		size = bank_size(base);
		if (!size)
			continue;
		i = info.num_banks++;
		info.bank[i].base = base;
		info.bank[i].size = size;
		top = base + size;
	}
	if (!info.num_banks || info.bank[0].base)
		halt("No memory in the first bank\n");
	put_string("Memory:");
	for (i = 0; i < info.num_banks; i++) {
		put_char(' ');
		put_hex(info.bank[i].base);
		put_char('+');
		put_hex(info.bank[i].size);
		base = i ? info.bank[i].base : UNPACK_AT;
		clear(base, info.bank[i].base + info.bank[i].size - base);
	}
	put_string("\nUnpacking...");

	image = top - ROM_IMAGE_SPAN;
	map(S4C_IMAGE_VA, image, ROM_IMAGE_SPAN);
	map(UNPACK_AT, UNPACK_AT, (PAYLOAD_SIZE + S4C_PAGE_SIZE - 1) & -S4C_PAGE_SIZE);
	if (unlzma((uint8_t *)UNPACK_AT, PAYLOAD_SIZE, _payload, probs, LZMA_PROBS))
		halt(" the ROM is damaged\n");
	put_string(" done\n");

	from = (uint32_t *)UNPACK_AT;
	to = (uint32_t *)S4C_IMAGE_VA;
	for (end = to + IMAGE_SIZE / 4; to < end; )
		*to++ = *from++;
	info.dict = UNPACK_AT + IMAGE_SIZE;
	info.dict_size = PAYLOAD_SIZE - IMAGE_SIZE;
	rom_enter(S4C_IMAGE_VA, &info);
}
