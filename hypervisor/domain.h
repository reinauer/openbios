/* Private state of the OF Hype domain manager. See COPYING. */
#ifndef HYPE_DOMAIN_H
#define HYPE_DOMAIN_H
#include "hype.h"

#define MIB (1UL << 20)
#define MAX_MB 256
#define DOMAINS 4

enum state { FREE, STOPPED, RUNNING, FAULTED };

struct domain {
	struct hype_pages cpu;
	struct hype_disk disk;
	struct domain *peer, *owner;
	unsigned long budget;
	int service, pinned;
	uint64_t requests;
	uint8_t tx[PAGE_SIZE] __attribute__((aligned(PAGE_SIZE)));
	unsigned int pending;
	uint64_t sent;
#ifdef CONFIG_AMD64
	uint64_t leaves[MAX_MB / 2][512] __attribute__((aligned(PAGE_SIZE)));
#endif
	uint8_t *ram;
	unsigned long size;
	enum state state;
	uint64_t turns, dropped;
	const char *fault;
};

void hype_clear_range(uint8_t *ram, unsigned long bytes);
void hype_prepare(struct domain *d, unsigned int id);
void hype_view_init(const struct domain *slots, const char *backend_name);
void hype_dump(const struct domain *d, char *message, unsigned int length);
void hype_publish(void);
#endif
