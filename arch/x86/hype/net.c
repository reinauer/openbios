/* An isolated two-port virtio-net link. See COPYING for license details. */
#include "virtio.h"
#include "libc/string.h"

#define HEADER 12 /* virtio_net_hdr_v1 */
#define FRAME_MAX 1518

static int deliver(struct hype_pages *peer, uint8_t *packet, unsigned int length)
{
	struct hype_chain rx;
	struct hype_device *dev;
	struct hype_queue *q;
	unsigned int i, off = 0;

	if (!peer || !peer->online)
		return 0;
	dev = &peer->net;
	q = &dev->q[0];
	if (!hype_next_chain(peer, dev, q, &rx))
		return 0;
	for (i = 0; i < rx.count && off < length; i++) {
		unsigned int len = rx.segment[i].length;

		if (!rx.segment[i].writable)
			break;
		if (len > length - off)
			len = length - off;
		memcpy(rx.segment[i].data, packet + off, len);
		off += len;
	}
	hype_complete(peer, dev, q, &rx, off == length ? length : 0);
	return off == length;
}

/* No host network, MAC filtering, offloads or merged receive buffers.
 * Linux chooses its own MAC when VIRTIO_NET_F_MAC is absent. */
int hype_transmit(struct hype_pages *p, struct hype_chain *chain)
{
	uint8_t packet[HEADER + FRAME_MAX];
	unsigned int i, off = 0;

	for (i = 0; i < chain->count; i++) {
		unsigned int len = chain->segment[i].length;

		if (chain->segment[i].writable)
			return -1;
		if (len > sizeof(packet) - off)
			goto drop;
		memcpy(packet + off, chain->segment[i].data, len);
		off += len;
	}
	if (off < HEADER + 14 || packet[0] || packet[1])
		goto drop;
	memset(packet, 0, HEADER);
	packet[10] = 1; /* num_buffers */
	if (!deliver(p->net_peer, packet, off))
		goto drop;
	p->packets++;
	return 0;
drop:
	p->drops++;
	return 0;
}
