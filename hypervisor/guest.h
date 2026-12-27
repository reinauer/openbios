/* Native-endian mailbox inside the guest's private RAM. See COPYING. */
#define MAILBOX 0x8000
#define HYPE_FLUSH 10
#define HYPE_PANIC 11
#define HYPE_REG_READ 12
#define HYPE_REG_WRITE 13
#define SERVICE_STORE 0x800000


struct mailbox {
	unsigned long id, size, op, arg, count;
	unsigned long command, peer, disk, service;
	unsigned char output[512];
};
