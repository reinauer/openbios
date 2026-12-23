/*
 * Copyright (C) 2003-2026 Stefan Reinauer
 *
 * Minimal pre-Forth early serial output stub for AMD64.
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "kernel/kernel.h"
#include "drivers/drivers.h"
#include "openbios.h"
#include "libopenbios/console.h"

#ifdef CONFIG_DEBUG_CONSOLE

#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
static uint16_t uart_port_base(int port)
{
	return (port == 2) ? 0x2f8 : 0x3f8;
}

static void uart_early_putchar(int port, unsigned char c)
{
	uint16_t base = uart_port_base(port);
	if (!port)
		return;
	if (c == '\n')
		uart_early_putchar(port, '\r');
	while (!(inb(base + 5) & 0x20))
		;
	outb(c, base);
}

int uart_init(int port, unsigned long speed)
{
	uint16_t base = uart_port_base(port);
	int i, baudconst;

	if (!port)
		return -1;

	switch (speed) {
	case 115200: baudconst = 1; break;
	case 57600:  baudconst = 2; break;
	case 38400:  baudconst = 3; break;
	case 19200:  baudconst = 6; break;
	case 9600:
	default:     baudconst = 12; break;
	}

	outb(0x87, base + 3);
	outb(0x00, base + 1);
	outb(baudconst, base + 0);
	outb(0x07, base + 3);
	outb(0x0f, base + 4);

	for (i = 10; i > 0; i--) {
		if (inb(base + 5) == 0)
			break;
		inb(base + 0);
	}
	return -1;
}
#endif

static int arch_putchar(int c)
{
#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
	uart_early_putchar(CONFIG_SERIAL_PORT, (unsigned char)(c & 0xff));
#endif
	return c;
}

struct _console_ops arch_console_ops = {
	.putchar = arch_putchar,
};

#endif /* CONFIG_DEBUG_CONSOLE */
