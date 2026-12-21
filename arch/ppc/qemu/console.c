/*
 *      <console.c>
 *
 *      Minimal pre-Forth early-boot debug console stubs
 *
 *   Copyright (C) 2005 Stefan Reinauer
 *
 *   This program is free software; you can redistribute it and/or
 *   modify it under the terms of the GNU General Public License
 *   as published by the Free Software Foundation
 *
 */

#include "config.h"
#include "asm/io.h"
#include "libopenbios/bindings.h"
#include "libopenbios/console.h"
#include "drivers/drivers.h"

#ifdef CONFIG_DEBUG_CONSOLE

#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
static volatile unsigned char *escc_serial_dev;

void escc_set_early_base(uintptr_t addr)
{
	escc_serial_dev = (volatile unsigned char *)addr;
}

static int escc_early_charav(void)
{
	if (!escc_serial_dev)
		return 0;
	return (escc_serial_dev[0] & 0x01) != 0;
}

static int escc_early_getchar(void)
{
	while (!escc_early_charav())
		;
	return escc_serial_dev[16] & 0x7f;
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

static int prep_uart_charav(int port)
{
	return (inb(uart_port_base(port) + 5) & 0x01) != 0;
}

static int prep_uart_getchar(int port)
{
	while (!prep_uart_charav(port))
		;
	return inb(uart_port_base(port)) & 0x7f;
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

static int mac_availchar(void)
{
#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
	return escc_early_charav();
#else
	return 0;
#endif
}

static int mac_getchar(void)
{
#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
	if (escc_early_charav())
		return escc_early_getchar();
#endif
	return 0;
}

struct _console_ops mac_console_ops = {
	.putchar = mac_putchar,
	.availchar = mac_availchar,
	.getchar = mac_getchar
};

static int prep_putchar(int c)
{
#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
	prep_uart_putchar(CONFIG_SERIAL_PORT, (unsigned char)(c & 0xff));
#endif
	return c;
}

static int prep_availchar(void)
{
#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
	return prep_uart_charav(CONFIG_SERIAL_PORT);
#else
	return 0;
#endif
}

static int prep_getchar(void)
{
#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
	if (prep_uart_charav(CONFIG_SERIAL_PORT))
		return prep_uart_getchar(CONFIG_SERIAL_PORT);
#endif
	return 0;
}

struct _console_ops prep_console_ops = {
	.putchar = prep_putchar,
	.availchar = prep_availchar,
	.getchar = prep_getchar
};

#endif	// CONFIG_DEBUG_CONSOLE
