/* OF Hype host interface. See COPYING. */
#ifndef OF_HYPE_H
#define OF_HYPE_H
#include "config.h"
#include "asm/types.h"

#define PAGE_SIZE 4096
#define HYPE_SERVICE_SIZE 0x1000000
#define SERVICE_BUFFER 0x100000
#include "calls.h"
#ifdef CONFIG_AMD64
#include "hype-arch.h"
#define HYPE_RX 0x10001000
#define HYPE_TX 0x10002000
#else
#include "native.h"
#define HYPE_RX 0xa000
#define HYPE_TX 0xb000
#endif

enum hype_command {
	CTL_CREATE = 1, CTL_STATE, CTL_START, CTL_STOP, CTL_RESET,
	CTL_DESTROY, CTL_BOOT, CTL_CHANNEL, CTL_NETWORK, CTL_DISK
};

/* The backing handle survives a cold reset. The transport does not. */
struct domain;
struct hype_disk {
	struct domain *server;
	int remote;
	uint8_t *image;
	unsigned long handle;
	uint64_t sectors;
};

struct hype_queue {
	uint64_t desc, avail, used;
	uint32_t size, ready;
	uint16_t last, done;
};

struct hype_device {
	struct hype_queue q[2];
	uint32_t select, status, interrupt;
	uint32_t device_sel, driver_sel, features[2];
};

struct hype_pages {
	struct hype_arch arch;
	uint64_t reason, info, exits, slices;
	uint64_t op, arg, command, peer_id;
	int boot, reply;
	int initialized, halted, preempted, channel_call, waiting;
	uint8_t *ram;
	uint64_t size;
	struct hype_disk *disk;
	struct hype_device block, net, hvc, *kick;
	struct hype_pages *net_peer;
	uint64_t packets, drops;
	int online, ethernet, use_hvc;
	unsigned int tx_offset;
	struct hype_uart {
		uint8_t lcr, ier, mcr, scratch, tx_pending;
		uint8_t input[256], head, tail;
		unsigned int count, column, full;
		char line[128];
		char output[4096];
	} uart;
};

struct hype_backend {
	const char *name;
	const uint8_t *code, *end;
	const char *(*probe)(void);
	const char *(*run)(struct hype_pages *pages);
	int (*pending_irq)(struct hype_pages *);
	const char *(*pin_service)(void);
	const char *(*service_run)(struct domain *, uint64_t, uint32_t, int);
	void (*copy_message)(struct domain *, struct domain *, unsigned int);
	void (*revoke_page)(struct hype_pages *, uint8_t *);
};

int hype_disk_request(struct hype_disk *disk, uint64_t sector, void *buf,
		      uint32_t length, int write);
void hype_domains_init(const struct hype_backend *backend);
void *hype_ram(struct hype_pages *p, uint64_t addr, uint64_t length);
uint32_t hype_virtio_reg(struct hype_pages *p, struct hype_device *dev,
			   unsigned int offset, int write, uint32_t value);
int hype_putc(struct hype_uart *u, uint8_t ch);
void hype_console_input(struct hype_pages *p);
void hype_virtio_service(struct hype_pages *p);
int hype_pending_irq(struct hype_pages *p);
const char *hype_run(const struct hype_backend *backend, struct hype_pages *p);

void hype_init(void);
void hype_register(const struct hype_backend *b, const char *(*test)(void));
#endif
