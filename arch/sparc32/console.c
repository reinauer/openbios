/*
 * Copyright (C) 2003, 2004 Stefan Reinauer
 *
 * Minimal pre-Forth early-boot debug console stubs.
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
#include "libopenbios/video.h"

#ifdef CONFIG_DEBUG_CONSOLE

#define ESCC_CLOCK         4915200
#define ESCC_CLOCK_DIVISOR 16
#define BPS_TO_BRG(bps, freq) ((((freq) + (bps)) / (2 * (bps))) - 2)

#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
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

static int escc_early_charav(void)
{
	return escc_serial_dev && ((escc_serial_dev[0] & 0x01) != 0);
}

static int escc_early_getchar(void)
{
	while (!escc_early_charav())
		;
	return escc_serial_dev[2] & 0x7f;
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
#endif

#ifdef CONFIG_DEBUG_CONSOLE_VIDEO
static volatile unsigned char *kbd_dev;
static int shiftstate;

static const unsigned char sunkbd_keycode[128] = {
	0, 0, 0, 0, 0, 0, 0, 0,  0, 0, 0, 0, 0, 0, 0, 0,
	0, 0, 0, 0, 0, 0, 0, 0,  0, 0, 0, 0, 0, 0,
	'1', '2', '3', '4', '5', '6', '7', '8', '9', '0', '-', '=', 0, 8,
	0, 0, 0, 0, 0, 0, 0, 0, 0, 9,
	'q', 'w', 'e', 'r', 't', 'y', 'u', 'i', 'o', 'p', '[', ']',
	0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
	'a', 's', 'd', 'f', 'g', 'h', 'j', 'k', 'l', ';', '\'', '\\', 13,
	0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
	'z', 'x', 'c', 'v', 'b', 'n', 'm', ',', '.', '/',
	0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
	' ',
};

static const unsigned char sunkbd_keycode_shifted[128] = {
	0, 0, 0, 0, 0, 0, 0, 0,  0, 0, 0, 0, 0, 0, 0, 0,
	0, 0, 0, 0, 0, 0, 0, 0,  0, 0, 0, 0, 0, 0,
	'!', '@', '#', '$', '%', '^', '&', '*', '(', ')', '_', '+', 0, 8,
	0, 0, 0, 0, 0, 0, 0, 0, 0, 9,
	'Q', 'W', 'E', 'R', 'T', 'Y', 'U', 'I', 'O', 'P', '{', '}',
	0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
	'A', 'S', 'D', 'F', 'G', 'H', 'J', 'K', 'L', ':', '"', '|', 13,
	0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
	'Z', 'X', 'C', 'V', 'B', 'N', 'M', '<', '>', '?',
	0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
	' ',
};

void kbd_init(uint64_t base)
{
	kbd_dev = (unsigned char *)ofmem_map_io(base, 2 * 4);
	kbd_dev += 4;
}

static int keyboard_dataready(void)
{
	return kbd_dev && ((kbd_dev[0] & 1) == 1);
}

static unsigned char keyboard_readdata(void)
{
	unsigned char ch;

	while (!keyboard_dataready())
		;

	do {
		ch = kbd_dev[2] & 0xff;
		if (ch == 99)
			shiftstate |= 1;
		else if (ch == 110)
			shiftstate |= 2;
		else if (ch == 227)
			shiftstate &= ~1;
		else if (ch == 238)
			shiftstate &= ~2;
	} while ((ch & 0x80) == 0x80 || ch == 238 || ch == 227);

	ch &= 0x7f;
	return shiftstate ? sunkbd_keycode_shifted[ch] : sunkbd_keycode[ch];
}
#endif

static int arch_putchar(int c)
{
#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
	escc_uart_putchar(c);
#endif
	return c;
}

static int arch_availchar(void)
{
#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
	if (escc_early_charav())
		return 1;
#endif
#ifdef CONFIG_DEBUG_CONSOLE_VIDEO
	if (keyboard_dataready())
		return 1;
#endif
	return 0;
}

static int arch_getchar(void)
{
#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
	if (escc_early_charav())
		return escc_early_getchar();
#endif
#ifdef CONFIG_DEBUG_CONSOLE_VIDEO
	if (keyboard_dataready())
		return keyboard_readdata();
#endif
	return 0;
}

struct _console_ops arch_console_ops = {
	.putchar = arch_putchar,
	.availchar = arch_availchar,
	.getchar = arch_getchar
};

#endif /* CONFIG_DEBUG_CONSOLE */
