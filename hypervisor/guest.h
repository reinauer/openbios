/* Native-endian mailbox inside the guest's private RAM. See COPYING. */
#define MAILBOX 0x8000
#define HYPE_FLUSH 10
#define HYPE_PANIC 11
#define HYPE_REG_READ 12
#define HYPE_REG_WRITE 13
#define HYPE_POLL_KEY 14
#define SERVICE_STORE 0x800000

void hype_bind_net(void);

struct mailbox {
	unsigned long id, size, op, arg, count;
	unsigned long command, peer, disk, service, net;
	unsigned char output[512];
};
