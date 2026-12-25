/*
 * Copyright (C) 2003-2026 Stefan Reinauer
 *
 * Minimal pre-Forth early serial output stub for x86.
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "kernel/kernel.h"
#include "drivers/drivers.h"
#include "openbios.h"
#include "libopenbios/console.h"
#include "libopenbios/coreboot_tables.h"
#include "libopenbios/sys_info.h"

#ifdef CONFIG_DEBUG_CONSOLE

#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
static uint16_t uart_port_base(int port)
{
	return (port == 2) ? 0x2f8 : 0x3f8;
}

#ifdef CONFIG_COREBOOT
/* The port that coreboot used, which is already set up */
static unsigned int cb_uart_read(const struct coreboot_info *cb, int reg)
{
	unsigned long addr = cb->serial_base + reg * (cb->serial_regwidth ? : 1);

	if (cb->serial_type != CB_SERIAL_TYPE_MEMORY_MAPPED)
		return inb(addr);
	if (cb->serial_regwidth == 4)
		return *(volatile uint32_t *)phys_to_virt(addr);
	return *(volatile uint8_t *)phys_to_virt(addr);
}

static void cb_uart_putchar(const struct coreboot_info *cb, unsigned char c)
{
	int i;

	if (c == '\n')
		cb_uart_putchar(cb, '\r');
	for (i = 0; i < 1000000 && !(cb_uart_read(cb, 5) & 0x20); i++)
		;
	if (cb->serial_type != CB_SERIAL_TYPE_MEMORY_MAPPED)
		outb(c, cb->serial_base);
	else if (cb->serial_regwidth == 4)
		*(volatile uint32_t *)phys_to_virt((unsigned long)cb->serial_base) = c;
	else
		*(volatile uint8_t *)phys_to_virt((unsigned long)cb->serial_base) = c;
}
#endif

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
#ifdef CONFIG_COREBOOT
	if (sys_info.cb.has_serial && sys_info.cb.serial_base) {
		cb_uart_putchar(&sys_info.cb, (unsigned char)(c & 0xff));
		return c;
	}
#endif
	uart_early_putchar(CONFIG_SERIAL_PORT, (unsigned char)(c & 0xff));
#endif
	return c;
}

struct _console_ops arch_console_ops = {
	.putchar = arch_putchar,
};

#endif /* CONFIG_DEBUG_CONSOLE */
