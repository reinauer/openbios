/* OF Hype scheduler. See COPYING. */
#include "internal.h"

/* The interpreter calls this between foreground slices or while
 * waiting for keyboard input. Never run a domain recursively from a
 * firmware disk method. Only one vCPU is live at any instant. */
void hype_background(struct domain *foreground)
{
	static unsigned int next;
	unsigned int i;

	if (in_run)
		return;
	for (i = 0; i < DOMAINS; i++) {
		struct domain *d = &domains[next];
		struct hype_pages *p = &d->cpu;
		struct hype_uart *u = &p->uart;

		next = (next + 1) % DOMAINS;
		if (d == foreground || d->service || d->state != RUNNING || p->waiting ||
		    (!p->preempted && !u->full) ||
		    (p->halted && !hype_pending_irq(p)))
			continue;
		if (u->full) {
			/* A detached writer must never block on the host console. */
			unsigned int half = sizeof(u->output) / 2;

			memcpy(u->output, u->output + half, half);
			u->count = half;
			u->full = 0;
			d->dropped += half;
		}
		d->turns++;
		hype_step(d);
		break;
	}
}

void hype_idle(void)
{
	hype_background(NULL);
}
