/*
 * Bind the architecture hooks to their Forth words
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "kernel/stack.h"
#include "libopenbios/arch.h"
#include "libopenbios/bindings.h"

/* ( -- msecs ) */
static void forth_msecs(void)
{
	PUSH((ucell)arch_hooks.msecs());
}

static void forth_power_off(void)
{
	arch_hooks.power_off();
}

static void forth_reset(void)
{
	arch_hooks.reset();
}

void arch_bind_hooks(void)
{
	if (arch_hooks.msecs) {
		bind_func("(arch-msecs)", forth_msecs);
		feval("['] (arch-msecs) to (get-msecs)");
	}
	if (arch_hooks.power_off) {
		bind_func("(arch-power-off)", forth_power_off);
		feval("['] (arch-power-off) to power-off");
	}
	if (arch_hooks.reset) {
		bind_func("(arch-reset-all)", forth_reset);
		feval("['] (arch-reset-all) to reset-all");
	}
}
