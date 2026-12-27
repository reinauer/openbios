/* OF Hype console queues. See COPYING. */
#include "virtio.h"

int hype_putc(struct hype_uart *u, uint8_t ch)
{
	if (u->count == sizeof(u->output)) {
		u->full = 1;
		return 0;
	}
	if (ch != '\r') {
		u->output[u->count++] = ch;
		if (ch == '\n')
			u->column = 0;
		else if (u->column < sizeof(u->line))
			u->line[u->column++] = ch;
	}
	return 1;
}

/* Single-port console. Input stays on COM1 until driver negotiation. */
void hype_console_input(struct hype_pages *p)
{
	struct hype_uart *u = &p->uart;
	struct hype_device *dev = &p->hvc;
	struct hype_queue *q = &dev->q[0];
	struct hype_chain chain;

	while (u->head != u->tail && hype_next_chain(p, dev, q, &chain)) {
		unsigned int i, n = 0;

		for (i = 0; i < chain.count && u->head != u->tail; i++) {
			unsigned int j;

			if (!chain.segment[i].writable) {
				hype_broken(dev);
				return;
			}
			for (j = 0; j < chain.segment[i].length && u->head != u->tail; j++) {
				chain.segment[i].data[j] = u->input[u->head++];
				n++;
			}
		}
		hype_complete(p, dev, q, &chain, n);
	}
}

/* A single chain may span several host console drains. Keep the guest
 * paused until completion, with an offset into the unchanged chain. */
int hype_console_output(struct hype_pages *p, struct hype_chain *chain)
{
	unsigned int i, skip = p->tx_offset, total = 0;

	for (i = 0; i < chain->count; i++) {
		unsigned int len = chain->segment[i].length;

		if (chain->segment[i].writable || len > 65536 - total)
			return -1;
		total += len;
	}
	for (i = 0; i < chain->count; i++) {
		unsigned int len = chain->segment[i].length;

		if (skip >= len) {
			skip -= len;
			continue;
		}
		for (; skip < len; skip++) {
			if (!hype_putc(&p->uart, chain->segment[i].data[skip]))
				return 0;
			p->tx_offset++;
		}
		skip = 0;
	}
	p->tx_offset = 0;
	return 0;
}
