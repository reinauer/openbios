/*
 * What an architecture provides to the common code
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#ifndef _H_LIBOPENBIOS_ARCH
#define _H_LIBOPENBIOS_ARCH

/*
 * Every architecture defines arch_hooks. A NULL hook means that the C code
 * has no such function; a Forth driver (PIT, CUDA, PMU, obio, ...) may still
 * provide the matching Forth word.
 *
 * power_off and reset return only if they failed.
 */
struct arch_hooks {
	unsigned long long (*msecs)(void);
	void (*power_off)(void);
	void (*reset)(void);
	void (*sync_icache)(char *start, char *stop);
};

extern const struct arch_hooks arch_hooks;

/*
 * Stop for good, with interrupts off, after an error that nothing can handle.
 * The processor waits, or at least runs an empty loop. Every architecture
 * that runs without an operating system has this.
 */
void arch_halt(void) __attribute__((noreturn));

/* Install the hooks behind get-msecs, power-off and reset-all */
void arch_bind_hooks(void);

#endif /* _H_LIBOPENBIOS_ARCH */
