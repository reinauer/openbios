/* Bounded split virtqueues shared by OF Hype devices. See COPYING. */
#ifndef HYPE_VIRTIO_H
#define HYPE_VIRTIO_H
#include "../hype.h"
#include "libc/byteorder.h"

struct hype_chain;
int hype_broken(struct hype_device *dev);
int hype_console_output(struct hype_pages *p, struct hype_chain *chain);

#define QUEUE_MAX 64
/* A Linux block segment must hold at least one native page.
 * Keep the bounce buffer within the host disk's 64 KiB limit. */
#ifdef CONFIG_SPARC64
#define SEG_SIZE 8192
#else
#define SEG_SIZE PAGE_SIZE
#endif
#define SEG_MAX (65536 / SEG_SIZE)
#define VIRTQ_WRITE 2

/* Host snapshot. The guest is stopped until completion. */
struct hype_chain {
	struct {
		uint8_t *data;
		uint32_t length;
		int writable;
	} segment[QUEUE_MAX];
	unsigned int count, head;
};

int hype_next_chain(struct hype_pages *p, struct hype_device *dev,
		    struct hype_queue *q, struct hype_chain *chain);
void hype_complete(struct hype_pages *p, struct hype_device *dev,
		   struct hype_queue *q, struct hype_chain *chain, unsigned int bytes);
int hype_block(struct hype_pages *p, struct hype_chain *chain);
int hype_transmit(struct hype_pages *p, struct hype_chain *chain);
#endif
