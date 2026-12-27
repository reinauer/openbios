/* Minimal single-CPU legacy PC devices. See COPYING for license details. */
#include "hype.h"

static uint8_t iir(struct hype_uart *u)
{
	if ((u->ier & 1) && u->head != u->tail)
		return 4;
	if ((u->ier & 2) && u->tx_pending)
		return 2;
	return 1;
}

static uint8_t uart_read(struct hype_uart *u, int reg)
{
	switch (reg) {
	case 0: return u->head == u->tail ? 0 : u->input[u->head++];
	case 1: return u->ier;
	case 2: {
		uint8_t status = iir(u);
		if (status == 2)
			u->tx_pending = 0;
		return status;
	}
	case 3: return u->lcr;
	case 4: return u->mcr;
	case 5: return 0x60 | (u->head != u->tail);
	case 6:
		if (u->mcr & 16) /* loopback */
			return ((u->mcr & 2) << 3) | ((u->mcr & 1) << 5) |
			       ((u->mcr & 12) << 4);
		return 0xb0;
	default: return u->scratch;
	}
}

static enum hype_io uart_write(struct hype_uart *u, int reg, uint8_t ch)
{
	switch (reg) {
	case 0:
		if (!hype_putc(u, ch))
			return IO_WAIT;
		u->tx_pending = 1;
		break;
	case 1:
		if ((ch & 2) && !(u->ier & 2))
			u->tx_pending = 1;
		u->ier = ch & 15;
		break;
	case 3: u->lcr = ch; break;
	case 4: u->mcr = ch; break;
	case 7: u->scratch = ch; break;
	}
	return IO_DONE;
}

/* The 8254 runs at 1.193182 MHz. Channel 0 drives IRQ0 and channel 2
 * is used to calibrate the TSC through the speaker gate. */
static uint64_t elapsed(struct hype_pages *p, unsigned int n)
{
	uint64_t ticks = hype_ticks() - p->arch.pit[n].start;

	/* Divide first for long pauses while a domain is detached. */
	return ((ticks / p->arch.khz) * 1193182 +
		(ticks % p->arch.khz) * 1193182 / p->arch.khz) / 1000;
}

static uint16_t counter(struct hype_pages *p, unsigned int n)
{
	unsigned int period = p->arch.pit[n].reload ?: 65536;
	return period - elapsed(p, n) % period;
}

static uint8_t pit(struct hype_pages *p, int n, int read, uint8_t ch)
{
	if (n == 3) {
		n = ch >> 6;
		if (read || n == 3)
			return 0;
		if (ch & 0x30) {
			p->arch.pit[n].mode = (ch >> 1) & 7;
			p->arch.pit[n].writing = 0;
		}
		p->arch.pit[n].reading = 0;
		p->arch.pit[n].latch = counter(p, n);
	} else if (read) {
		p->arch.pit[n].reading ^= 1;
		if (p->arch.pit[n].reading)
			return p->arch.pit[n].latch;
		ch = p->arch.pit[n].latch >> 8;
		p->arch.pit[n].latch = counter(p, n);
		return ch;
	} else if (!p->arch.pit[n].writing) {
		p->arch.pit[n].reload = ch;
		p->arch.pit[n].writing = 1;
	} else {
		p->arch.pit[n].reload |= ch << 8;
		p->arch.pit[n].writing = 0;
		p->arch.pit[n].start = hype_ticks();
		p->arch.pit[n].latch = p->arch.pit[n].reload;
	}
	return 0;
}

static uint8_t pic(struct hype_pages *p, int port, int read, uint8_t ch)
{
	int n = port >= 0xa0;

	if (read)
		return (port & 1) ? p->arch.pic[n].mask : p->arch.pic[n].isr;
	if (!(port & 1)) {
		if (ch & 0x10) {
			p->arch.pic[n].step = 1;
			p->arch.pic[n].isr = 0;
		} else if (ch & 0x20) {
			p->arch.pic[n].isr = 0;
		}
	} else if (p->arch.pic[n].step) {
		if (p->arch.pic[n].step == 1)
			p->arch.pic[n].base = ch & 0xf8;
		p->arch.pic[n].step = (p->arch.pic[n].step + 1) & 3;
	} else {
		p->arch.pic[n].mask = ch;
	}
	return 0;
}

/* At most one interrupt in service. Coalesce ticks while detached. */
static int next_irq(struct hype_pages *p, int consume)
{
	uint64_t period, delta;
	int irq;

	if (p->arch.pic[0].isr)
		return -1;
	period = (p->arch.pit[0].reload ?: 65536) * 1000UL * p->arch.khz / 1193182;
	delta = hype_ticks() - p->arch.pit[0].start;
	if (!(p->arch.pic[0].mask & 1) && p->arch.pit[0].start && period && delta >= period) {
		irq = 0;
		/* Preserve the phase across late exits and coalesce missed edges. */
		if (consume) {
			if (p->arch.pit[0].mode)
				p->arch.pit[0].start += delta - delta % period;
			else
				p->arch.pit[0].start = 0;
		}
	} else if (!(p->arch.pic[0].mask & 16) && iir(&p->uart) != 1) {
		irq = 4;
	} else if (!(p->arch.pic[0].mask & (1 << HYPE_DISK_IRQ)) && p->block.interrupt) {
		irq = HYPE_DISK_IRQ;
	} else if (!(p->arch.pic[0].mask & (1 << HYPE_NET_IRQ)) && p->net.interrupt) {
		irq = HYPE_NET_IRQ;
	} else if (!(p->arch.pic[0].mask & (1 << HYPE_HVC_IRQ)) && p->hvc.interrupt) {
		irq = HYPE_HVC_IRQ;
	} else {
		return -1;
	}
	if (consume)
		p->arch.pic[0].isr = 1 << irq;
	return p->arch.pic[0].base + irq;
}

int hype_pending_irq(struct hype_pages *p)
{
	return next_irq(p, 0) >= 0;
}

int hype_irq(struct hype_pages *p)
{
	return next_irq(p, 1);
}

enum hype_io hype_io(struct hype_pages *p, uint16_t port, int read)
{
	struct hype_uart *u = &p->uart;
	uint8_t ch = p->arch.regs.rax;

	if (port >= 0x3f8 && port <= 0x3ff) {
		int reg = port - 0x3f8;

		if (reg < 2 && (u->lcr & 0x80))
			ch = !reg;
		else if (read)
			ch = uart_read(u, reg);
		else
			return uart_write(u, reg, ch);
	} else if (port == 0x20 || port == 0x21 || port == 0xa0 || port == 0xa1) {
		ch = pic(p, port, read, ch);
	} else if (!p->arch.legacy) {
		return IO_ERROR;
	} else if (port == 0x70 && !read) {
		p->arch.cmos = ch & 0x7f;
	} else if (port == 0x71) {
		switch (p->arch.cmos) {
		case 7: case 8: ch = 1; break;
		case 9: ch = 0x26; break;
		case 11: ch = 2; break;
		default: ch = 0;
		}
	} else if (port >= 0x40 && port <= 0x43) {
		ch = pit(p, port - 0x40, read, ch);
	} else if (port == 0x61) {
		if (!read)
			p->arch.speaker = ch & 3;
		ch = p->arch.speaker | ((elapsed(p, 2) >= (p->arch.pit[2].reload ?: 65536)) << 5);
	} else {
		/* Unpopulated ISA ports float high. Never pass through I/O. */
		ch = 0xff;
	}
	if (read)
		p->arch.regs.rax = (p->arch.regs.rax & ~0xffUL) | ch;
	return IO_DONE;
}

/* Expose a single processor without another virtualization layer. */
void hype_cpuid(struct hype_pages *p)
{
	struct hype_regs *r = &p->arch.regs;
	uint32_t a = r->rax, b, c = r->rcx, d;

	asm volatile("cpuid" : "+a"(a), "=b"(b), "+c"(c), "=d"(d));
	switch ((uint32_t)r->rax) {
	case 1:
		/* Only advertise extensions that fit the x87/SSE save area.
		 * Hide VMX, local APIC, MTRRs, PAT and multithreading. */
		c &= 0x40d82203;
		b = (b & 0xffff) | (1U << 16);
		d &= ~((1U << 28) | (1U << 9) | (1U << 12) | (1U << 16));
		break;
	case 7:
		b &= r->rcx ? 0 : 1U << 18; /* RDSEED */
		a = c = d = 0;
		break;
	case 0x15:
		/* Use the measured TSC, not the emulator CPU model's clock. */
		a = b = 1;
		c = p->arch.khz * 1000;
		d = 0;
		break;
	case 0x16:
		a = b = p->arch.khz / 1000;
		c = d = 0;
		break;
	case 0xa: /* no performance counters */
	case 0xb:
	case 0xd:
	case 0x1f:
		a = b = c = d = 0;
		break;
	case 0x80000001:
		c &= 1;
		d &= ~((1U << 27) | (1U << 9) | (1U << 12) | (1U << 16));
		break;
	case 0x8000000a:
		a = b = c = d = 0;
		break;
	}
	r->rax = a;
	r->rbx = b;
	r->rcx = c;
	r->rdx = d;
}
