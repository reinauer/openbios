/*
 * Copyright (C) 2003, 2004 Stefan Reinauer
 *
 * Minimal pre-Forth early-boot debug console stubs.
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libopenbios/bindings.h"
#include "libopenbios/console.h"
#include "kernel/kernel.h"
#include "drivers/drivers.h"
#include "openbios.h"
#include "libc/vsprintf.h"
#include "libopenbios/sys_info.h"
#include "boot.h"

#ifdef CONFIG_DEBUG_CONSOLE

#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
static uint16_t uart_port_base(int port)
{
	return (port == 2) ? 0x2f8 : 0x3f8;
}

static int uart_early_charav(int port)
{
	return (inb(uart_port_base(port) + 5) & 0x01) != 0;
}

static char uart_early_getchar(int port)
{
	while (!uart_early_charav(port))
		;
	return (char)(inb(uart_port_base(port)) & 0x7f);
}

static void uart_early_putchar(int port, unsigned char c)
{
	uint16_t base = uart_port_base(port);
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

#ifdef CONFIG_DEBUG_CONSOLE_VGA
static const char kbd_normal[] = {
	0x0, 0x1b, '1', '2', '3', '4', '5', '6', '7', '8', '9', '0', '-',
	'=', '\b', '\t', 'q', 'w', 'e', 'r', 't', 'y', 'u', 'i', 'o',
	'p', '[', ']', 0xa, 0x0, 'a', 's', 'd', 'f', 'g', 'h', 'j',
	'k', 'l', ';', 0x27, 0x60, 0x0, 0x5c, 'z', 'x', 'c', 'v', 'b',
	'n', 'm', ',', '.', '/', 0x0, '*', 0x0, ' ', 0x0, 0x0, 0x0,
	0x0, 0x0, 0x0, 0x0, 0x0, 0x0, 0x0, 0x0, 0x0, 0x0, 0x0, 0x0,
	0x0, 0x0, 0x0, 0x0, 0x0, 0x0, 0x0, 0x0, 0x0, '0', 0x7f
};

static const char kbd_shifted[] = {
	0x0, 0x1b, '!', '@', '#', '$', '%', '^', '&', '*', '(', ')', '_',
	'+', '\b', '\t', 'Q', 'W', 'E', 'R', 'T', 'Y', 'U', 'I', 'O',
	'P', '{', '}', 0xa, 0x0, 'A', 'S', 'D', 'F', 'G', 'H', 'J',
	'K', 'L', ':', 0x22, '~', 0x0, '|', 'Z', 'X', 'C', 'V', 'B',
	'N', 'M', '<', '>', '?', 0x0, '*', 0x0, ' ', 0x0, 0x0, 0x0,
	0x0, 0x0, 0x0, 0x0, 0x0, 0x0, 0x0, 0x0, 0x0, 0x0, '7', '8',
	'9', 0x0, '4', '5', '6', 0x0, '1', '2', '3', '0', 0x7f
};

static int key_ext, key_lshift, key_rshift, key_caps;
static char last_key;

static char kbd_early_poll(void)
{
	unsigned int c;

	if (!(inb(0x64) & 1))
		return 0;

	c = inb(0x60);
	switch (c) {
	case 0xe0: key_ext = 1; return 0;
	case 0x2a: key_lshift = 1; return 0;
	case 0x36: key_rshift = 1; return 0;
	case 0xaa: key_lshift = 0; return 0;
	case 0xb6: key_rshift = 0; return 0;
	case 0x3a: key_caps = !key_caps; return 0;
	}

	if (key_ext) {
		key_ext = 0;
		return 0;
	}
	if ((c & 0x80) || c >= sizeof(kbd_normal))
		return 0;

	if (key_lshift || key_rshift)
		return key_caps ? kbd_normal[c] : kbd_shifted[c];
	return key_caps ? kbd_shifted[c] : kbd_normal[c];
}

static int kbd_early_dataready(void)
{
	if (last_key)
		return 1;
	last_key = kbd_early_poll();
	return last_key != 0;
}

static unsigned char kbd_early_readdata(void)
{
	char tmp;
	while (!kbd_early_dataready())
		;
	tmp = last_key;
	last_key = 0;
	return (unsigned char)tmp;
}
#endif

static int arch_putchar(int c)
{
#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
	uart_early_putchar(CONFIG_SERIAL_PORT, (unsigned char)(c & 0xff));
#endif
	return c;
}

static int arch_availchar(void)
{
#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
	if (uart_early_charav(CONFIG_SERIAL_PORT))
		return 1;
#endif
#ifdef CONFIG_DEBUG_CONSOLE_VGA
	if (kbd_early_dataready())
		return 1;
#endif
	return 0;
}

static int arch_getchar(void)
{
#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
	if (uart_early_charav(CONFIG_SERIAL_PORT))
		return uart_early_getchar(CONFIG_SERIAL_PORT);
#endif
#ifdef CONFIG_DEBUG_CONSOLE_VGA
	if (kbd_early_dataready())
		return kbd_early_readdata();
#endif
	return 0;
}

struct _console_ops arch_console_ops = {
	.putchar = arch_putchar,
	.availchar = arch_availchar,
	.getchar = arch_getchar
};

#endif /* CONFIG_DEBUG_CONSOLE */
