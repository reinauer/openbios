/* Native-endian mailbox inside the guest's private RAM. See COPYING. */
#define MAILBOX 0x8000
#define HYPE_FLUSH 10
#define HYPE_PANIC 11

struct mailbox {
	unsigned long id, size, op, arg, count;
	unsigned long command, peer;
	unsigned char output[512];
};
