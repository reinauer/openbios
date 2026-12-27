/* OF Hype control. See COPYING. */
#include "internal.h"

/* Called after leaving the requesting VM. Never enter another VM here.
 * Only a host grant creates authority. Neither guest IDs nor properties
 * confer access, and no operation grants a host device. */
ucell hype_manage(struct domain *caller)
{
	struct hype_pages *p = &caller->cpu;
	struct domain *d, *peer;
	unsigned int i;
	ucell left = caller->budget;

	if (!left)
		return 0;
	if (p->command == CTL_CREATE) {
		for (i = 0; i < DOMAINS; i++)
			if (domains[i].owner == caller)
				left -= domains[i].size;
		if (p->arg > left / MIB || hype_create(p->arg * MIB, &d))
			return 0;
		d->owner = caller;
		return d - domains + 1;
	}
	d = hype_lookup(p->arg);
	if (!d || d->owner != caller)
		return 0;
	switch (p->command) {
	case CTL_STATE:
		return d->state;
	case CTL_BOOT:
#ifndef CONFIG_AMD64
		return 0;
#else
		if (d->service || d->cpu.initialized || d->size < 64 * MIB ||
		    !sys_info.module_size || sys_info.module_size > 8 * MIB)
			return 0;
		__attribute__((fallthrough));
#endif
	case CTL_START:
		if (d->state != STOPPED)
			return 0;
		hype_start(d);
		if (p->command == CTL_BOOT)
			d->cpu.boot = 1;
		if (!d->cpu.initialized)
			d->cpu.preempted = 1;
		break;
	case CTL_STOP:
		if (d->state != RUNNING)
			return 0;
		hype_stop(d);
		break;
	case CTL_RESET:
		hype_cold_reset(d);
		break;
	case CTL_DESTROY:
		if (d->state == RUNNING)
			return 0;
		hype_destroy(d);
		break;
	case CTL_CHANNEL:
	case CTL_NETWORK:
	case CTL_DISK:
		peer = hype_lookup(p->peer_id);
		if (!peer || peer->owner != caller)
			return 0;
		if (p->command == CTL_CHANNEL)
			return !do_link_domains(d, peer);
		if (p->command == CTL_NETWORK)
			return !do_link_network(d, peer);
		return !do_serve_disk(d, peer);
	default:
		return 0;
	}
	return 1;
}
