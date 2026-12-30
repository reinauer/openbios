/*
 * Start of a sun4m machine from the ROM: find the memory, unpack the firmware
 *
 * The memory controller is in the CPU and has woken up the memory chips. Left
 * are the size of the banks, and a refresh rate that fits to the clock.
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "autoconf.h"
#include "rom.h"
#include "asm/asi.h"

#define PAGE_SIZE	0x1000
#define PAGE_MASK	(-PAGE_SIZE)
#include "arch/sparc32/pgtsrmmu.h"
#include "sun4m.h"
#include "rom-sizes.h"

#define BANK_SIZE	0x2000000
#define MIN_BANK	0x100000
#define TEST_AT		0x3fff0		/* in each bank, not in this program */
#define UNPACK_AT	0x40000		/* behind the memory of this program */

#define MAX_MHZ		250

#ifdef CONFIG_SMALL_FORTH
#define MIN_MEMORY	0x800000
#else
#define MIN_MEMORY	0x1000000
#endif

#define IMAGE_VA	0xffd00000
#define TABLES_SIZE	0x2000		/* arch/sparc32/entry.S, too */

extern const uint8_t _payload[];
extern uint8_t _ram_end[];
void set_pcr(uint32_t value);
void spin(unsigned int blocks);
void rom_enter(uint32_t entry, struct rom_info *info, uint32_t contexts,
	       uint32_t pcr);
void rom_main(void);

static uint16_t probs[LZMA_PROBS];
static struct rom_info info;

#ifdef CONFIG_MRCOFFEE

/* A 16550 with a clock of 1.8432 MHz */
#define UART		((volatile uint8_t *)0x713002f8)

void put_char(int c)
{
	unsigned int n;

	if (c == '\n')
		put_char('\r');
	for (n = 0; n < 100000 && !(UART[5] & 0x20); n++)
		;
	UART[0] = c;
}

static void uart_init(void)
{
	UART[1] = 0;
	UART[3] = 0x80;
	UART[0] = 115200 / 9600;
	UART[1] = 0;
	UART[3] = 3;			/* 8 bits, no parity */
	UART[2] = 7;
	UART[4] = 3;
}

#else

/* The first channel of the second Z8530, with a clock of 4.9152 MHz */
#define UART_CONTROL	(*(volatile uint8_t *)0x71100004)
#define UART_DATA	(*(volatile uint8_t *)0x71100006)

void put_char(int c)
{
	unsigned int n;

	if (c == '\n')
		put_char('\r');
	for (n = 0; n < 100000 && !(UART_CONTROL & 4); n++)
		;
	UART_DATA = c;
}

static void uart_init(void)
{
	/* 9600 baud, 8 bits, no parity */
	static const uint8_t setup[] = {
		9, 0x80, 4, 0x44, 11, 0x50, 12, 14, 13, 0, 14, 3, 3, 0xc1,
		5, 0xea,
	};
	unsigned int i;
	volatile unsigned int wait;

	for (i = 0; i < sizeof(setup); i++) {
		UART_CONTROL = setup[i];
		for (wait = 0; wait < 20; wait++)
			;
	}
}

#endif

static void put_number(uint32_t n)
{
	if (n > 9)
		put_number(n / 10);
	put_char('0' + n % 10);
}

static void clear_caches(void)
{
	uint32_t line;

	for (line = 0; line < ICACHE_SIZE; line += ICACHE_LINE)
		__asm__ __volatile__("sta %%g0, [%0] %1" : :
				     "r" (line), "i" (ASI_M_TXTC_TAG));
	for (line = 0; line < DCACHE_SIZE; line += DCACHE_LINE)
		__asm__ __volatile__("sta %%g0, [%0] %1" : :
				     "r" (line), "i" (ASI_M_DATAC_TAG));
}

/* How many cycles per microsecond? Needs the instruction cache. Returns 0 if
 * the counter does not work, or for an emulator. */
static uint32_t measure_clock(void)
{
	const uint32_t blocks = 2048;
	volatile uint32_t *counter = (volatile uint32_t *)COUNTER;
	uint32_t start, end;

	spin(4);			/* into the cache */
	start = *counter & 0x7fffffff;
	spin(blocks);
	end = *counter & 0x7fffffff;
	if (end <= start) {		/* it may have started again */
		start = *counter & 0x7fffffff;
		spin(blocks);
		end = *counter & 0x7fffffff;
	}
	end = (end >> 9) - (start >> 9);
	if (end - 1 >= 100000)
		return 0;
	end = blocks * SPIN_CYCLES * 2 / end;
	return end <= MAX_MHZ ? end : 0;
}

/*
 * The refresh rate is a number of cycles. If the clock is slower than what
 * the entry is for, the memory forgets. The other way round it only gets
 * slower. The value 1 means no refresh, and 5 is for special chips.
 */
static uint32_t refresh_rate(uint32_t mhz)
{
	static const struct {
		uint8_t mhz, value;
	} rates[] = {
		{ 128, 7 }, { 103, 6 }, { 85, 4 }, { 62, 3 }, { 50, 2 },
	};
	unsigned int i;

	for (i = 0; i < sizeof(rates) / sizeof(rates[0]); i++) {
		if (mhz >= rates[i].mhz)
			return rates[i].value;
	}
	return 0;
}

static volatile uint32_t *look(uint32_t phys)
{
	return (volatile uint32_t *)(phys + TEST_AT);
}

/* Where there is no memory, reading does not fail */
static int store(uint32_t phys, uint32_t value)
{
	look(phys)[0] = value;
	/* Something else on the bus, so that it does not show the old value */
	look(phys)[1] = ~value;
	return look(phys)[0] == value && look(phys)[1] == ~value;
}

/* Smaller banks appear again and again in their 32 MB */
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
	uint32_t *p = (uint32_t *)phys, *end = (uint32_t *)(phys + size);

	for (; p < end; p += 8) {
		p[0] = p[1] = p[2] = p[3] = 0;
		p[4] = p[5] = p[6] = p[7] = 0;
	}
}

/*
 * Page tables with the image, and with the first 16 MB where they are. The
 * firmware soon makes its own.
 */
static void make_tables(uint32_t tables, uint32_t image)
{
	uint32_t *contexts = (uint32_t *)tables;
	uint32_t *l1 = contexts + 0x400 / 4;
	uint32_t *l2 = contexts + 0x800 / 4;
	uint32_t *l3 = contexts + 0xa00 / 4;
	unsigned int i;

	clear(tables, TABLES_SIZE);
	contexts[0] = (uint32_t)l1 >> 4 | SRMMU_ET_PTD;
	l1[0] = SRMMU_CACHE | SRMMU_PRIV | SRMMU_ET_PTE;
	l1[IMAGE_VA >> SRMMU_PGDIR_SHIFT] = (uint32_t)l2 >> 4 | SRMMU_ET_PTD;
	l2 += IMAGE_VA >> SRMMU_PMD_SHIFT & (SRMMU_PTRS_PER_PMD - 1);
	for (i = 0; i < IMAGE_SPAN / PAGE_SIZE; i += SRMMU_PTRS_PER_PTE)
		*l2++ = (uint32_t)(l3 + i) >> 4 | SRMMU_ET_PTD;
	for (i = 0; i < IMAGE_SPAN / PAGE_SIZE; i++)
		l3[i] = (image + i * PAGE_SIZE) >> 4 | SRMMU_CACHE |
			SRMMU_PRIV | SRMMU_ET_PTE;
}

void rom_main(void)
{
	uint32_t base, size, top = 0, total = 0, pcr;
	const uint32_t *from;
	uint32_t *to, *end;
	unsigned int i;

	uart_init();
	put_string("\nOpenBIOS\n");

	pcr = srmmu_get_mmureg();
	set_pcr(pcr | PCR_AC | PCR_IE);
	info.mhz = measure_clock();
	pcr |= refresh_rate(info.mhz) << PCR_RC_SHIFT;
	set_pcr(pcr | PCR_AC | PCR_IE);
	if (info.mhz) {
		put_string("CPU: ");
		put_number(info.mhz);
		put_string(" MHz\n");
	}

	*(volatile uint32_t *)SBUS_ARBITER = SBUS_ALL;

	/* The data cache would hide what the memory does */
	info.magic = ROM_INFO_MAGIC;
	for (base = 0; base < ROM_MAX_BANKS * BANK_SIZE; base += BANK_SIZE) {
		size = bank_size(base);
		if (!size)
			continue;
		i = info.num_banks++;
		info.bank[i].base = base;
		info.bank[i].size = size;
		top = base + size;
		total += size;
	}
	if (!info.num_banks || info.bank[0].base)
		halt("No memory in the first bank\n");
	set_pcr(pcr | PCR_AC | PCR_IE | PCR_DE);

	/* Before and behind this program, too: with the other parity there is
	 * an error when a kernel enables the check */
	clear(0, RAM_START);
	clear((uint32_t)_ram_end, UNPACK_AT - (uint32_t)_ram_end);

	put_string("Memory:");
	for (i = 0; i < info.num_banks; i++) {
		put_char(' ');
		put_hex(info.bank[i].base);
		put_char('+');
		put_hex(info.bank[i].size);
		base = i ? info.bank[i].base : UNPACK_AT;
		clear(base, info.bank[i].base + info.bank[i].size - base);
	}
	if (total < MIN_MEMORY)
		halt("\nThis is not enough memory\n");
	put_string("\nUnpacking...");

	if (unlzma((uint8_t *)UNPACK_AT, PAYLOAD_SIZE, _payload, probs, LZMA_PROBS))
		halt(" the ROM is damaged\n");
	put_string(" done\n");

	base = top - TABLES_SIZE - IMAGE_SPAN;
	from = (uint32_t *)UNPACK_AT;
	to = (uint32_t *)base;
	for (end = to + IMAGE_SIZE / 4; to < end; )
		*to++ = *from++;
	info.dict = UNPACK_AT + IMAGE_SIZE;
	info.dict_size = PAYLOAD_SIZE - IMAGE_SIZE;
	make_tables(top - TABLES_SIZE, base);

	set_pcr(pcr);
	clear_caches();
	rom_enter(IMAGE_VA, &info, top - TABLES_SIZE,
		  pcr | PCR_EN | PCR_IE | PCR_DE);
}
