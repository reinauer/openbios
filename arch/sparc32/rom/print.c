/*
 * Messages of the code that starts from the ROM
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "rom.h"

void put_string(const char *s)
{
	while (*s)
		put_char(*s++);
}

void put_hex(uint32_t value)
{
	int shift;

	for (shift = 28; shift >= 0; shift -= 4)
		put_char("0123456789abcdef"[value >> shift & 15]);
}

void halt(const char *why)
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
