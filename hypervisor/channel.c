/* OF Hype channel. See COPYING. */
#include "internal.h"

static uint8_t disconnected[PAGE_SIZE] __attribute__((aligned(PAGE_SIZE)));

const char *do_link_domains(struct domain *a, struct domain *b)
{
	if (!backend || !backend->revoke_page)
		return "Channels unavailable";
	if (!a || !b || a == b)
		return "Need two distinct domains";
	if (a->peer || b->peer)
		return "Channel already connected";
	if (a->service || b->service || a->state != STOPPED || b->state != STOPPED ||
	    a->cpu.initialized || b->cpu.initialized)
		return "Link before first start or after reset";
	a->peer = b;
	b->peer = a;
	return NULL;
}

void link_domains(void)
{
	struct domain *second = hype_lookup(POP());
	const char *error = do_link_domains(hype_lookup(POP()), second);

	push_str(error ?: "Channel connected");
}

static void wake(struct domain *d)
{
	if (d->cpu.waiting) {
		d->cpu.arg = d->pending;
		d->cpu.waiting = 0;
	}
}

/* No vCPU is running here. Each backend invalidates its second-stage
 * translations on reentry. A surviving peer sees zeros, even if it
 * was interrupted in the middle of reading a message. */
void hype_disconnect(struct domain *d)
{
	struct domain *peer = d->peer;

	if (!peer)
		return;
	d->peer = NULL;
	d->pending = 0;
	if (d->cpu.initialized)
		backend->revoke_page(&d->cpu, disconnected);
	memset(d->tx, 0, sizeof(d->tx));
	wake(d);
	hype_disconnect(peer);
}

void unlink_domain(void)
{
	struct domain *d = hype_lookup(POP());

	if (!d || !d->peer)
		return push_str("No channel");
	hype_disconnect(d);
	push_str("Channel disconnected");
}

/* The sender chooses only the length. The backend maps or copies
 * the page to the configured peer. */
void channel_call(struct domain *d)
{
	struct hype_pages *p = &d->cpu;
	struct domain *peer = d->peer;
	uint64_t len = p->arg;

	p->channel_call = 0;
	p->preempted = 1;
	p->arg = 0;
	if (!peer)
		return;
	switch (p->op) {
	case HYPE_PEER:
		p->arg = peer - domains + 1;
		break;
	case HYPE_CAN_SEND:
		p->arg = !peer->pending;
		break;
	case HYPE_POST:
		if (len && len <= PAGE_SIZE && !peer->pending) {
			if (backend->copy_message)
				backend->copy_message(d, peer, len);
			peer->pending = len;
			d->sent++;
			wake(peer);
			p->arg = 1;
		}
		break;
	case HYPE_POLL:
	case HYPE_WAIT:
		p->arg = d->pending;
		p->waiting = !d->pending && p->op == HYPE_WAIT;
		break;
	case HYPE_ACK:
		d->pending = 0;
		p->arg = 1;
		break;
	}
}
