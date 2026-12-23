/*
 * Minimal pre-Forth early serial output stubs for PowerPC.
 *
 * Copyright (C) 2005-2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "asm/io.h"
#include "libopenbios/console.h"
#include "drivers/drivers.h"

#ifdef CONFIG_DEBUG_CONSOLE

#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
static volatile unsigned char *escc_serial_dev;

void escc_set_early_base(uintptr_t addr)
{
	escc_serial_dev = (volatile unsigned char *)addr;
}

static void escc_early_putchar(unsigned char c)
{
	if (!escc_serial_dev)
		return;
	if (c == '\n')
		escc_early_putchar('\r');
	while (!(escc_serial_dev[0] & 0x04))
		;
	escc_serial_dev[16] = c;
}

static uint16_t uart_port_base(int port)
{
	return (port == 2) ? 0x2f8 : 0x3f8;
}

static void prep_uart_putchar(int port, unsigned char c)
{
	uint16_t base = uart_port_base(port);
	if (c == '\n')
		prep_uart_putchar(port, '\r');
	while (!(inb(base + 5) & 0x20))
		;
	outb(c, base);
}
#endif

static int mac_putchar(int c)
{
#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
	escc_early_putchar((unsigned char)(c & 0xff));
#endif
	return c;
}

struct _console_ops mac_console_ops = {
	.putchar = mac_putchar,
};

static int prep_putchar(int c)
{
#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
	prep_uart_putchar(CONFIG_SERIAL_PORT, (unsigned char)(c & 0xff));
#endif
	return c;
}

struct _console_ops prep_console_ops = {
	.putchar = prep_putchar,
};

#endif /* CONFIG_DEBUG_CONSOLE */
