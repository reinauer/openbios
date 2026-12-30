/*
 * Copyright (C) 2003-2026 Stefan Reinauer
 *
 * Minimal pre-Forth early serial output stub for SPARC32.
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "kernel/kernel.h"
#include "drivers/drivers.h"
#include "openbios.h"
#include "libopenbios/console.h"
#include "libopenbios/ofmem.h"

#ifdef CONFIG_DEBUG_CONSOLE

#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
#ifdef CONFIG_MRCOFFEE
/* The starter in the ROM has set up this 16550 */
static volatile unsigned char *uart;

void js1_uart_init(void)
{
	uart = (unsigned char *)ofmem_map_io(0x713002f8, 8);
}

static void serial_putchar(int c)
{
	if (!uart)
		return;
	if (c == '\n')
		serial_putchar('\r');
	while (!(uart[5] & 0x20))
		;
	uart[0] = c;
}
#else
#define ESCC_CLOCK         4915200
#define ESCC_CLOCK_DIVISOR 16
#define BPS_TO_BRG(bps, freq) ((((freq) + (bps)) / (2 * (bps))) - 2)

static volatile unsigned char *escc_serial_dev;

static void escc_early_init_line(volatile unsigned char *port, unsigned long baud)
{
	unsigned long brg = BPS_TO_BRG(baud, ESCC_CLOCK / ESCC_CLOCK_DIVISOR);

	port[0] = 9;
	port[0] = 0x80; /* SW_CHAN_RESET_A */
	port[0] = 4;
	port[0] = 0x44; /* SB1 | X16CLK */
	port[0] = 12;
	port[0] = brg & 0xff;
	port[0] = 13;
	port[0] = (brg >> 8) & 0xff;
	port[0] = 14;
	port[0] = 0x03; /* BRSRC | BRENAB */
	port[0] = 3;
	port[0] = 0xc1; /* RxENAB | Rx8 */
	port[0] = 5;
	port[0] = 0xea; /* RTS | TxENAB | Tx8 | DTR */
}

int escc_uart_init(phys_addr_t port, unsigned long speed)
{
	escc_serial_dev = (unsigned char *)ofmem_map_io(port & ~7ULL, 8);
	escc_serial_dev += port & 7ULL;
	escc_early_init_line(escc_serial_dev, speed);
	return -1;
}

void escc_uart_putchar(int c)
{
	if (!escc_serial_dev)
		return;
	if (c == '\n')
		escc_uart_putchar('\r');
	while (!(escc_serial_dev[0] & 0x04))
		;
	escc_serial_dev[2] = (unsigned char)(c & 0xff);
}
#define serial_putchar escc_uart_putchar
#endif
#endif

static int arch_putchar(int c)
{
#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
	serial_putchar(c);
#endif
	return c;
}

struct _console_ops arch_console_ops = {
	.putchar = arch_putchar,
};

#endif /* CONFIG_DEBUG_CONSOLE */
