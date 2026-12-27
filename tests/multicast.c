/*
 * A UEFI program for the tests that receives multicasts
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 *
 * Asks for IPv6 routers with the first simple network protocol, once without
 * and twice with a filter for the address the answer goes to. Prints for each
 * whether there was an answer. The frame follows the machine code, which is
 * in image.py. See kernel.c for how to make it.
 */

typedef unsigned long long u64;
typedef unsigned int u32;
typedef unsigned short u16;
typedef unsigned char u8;

#ifdef __x86_64__
#define EFIAPI __attribute__((ms_abi))
#else
#define EFIAPI
#endif

typedef u64 (EFIAPI *fn1)(void *);
typedef u64 (EFIAPI *fn2)(void *, void *);
typedef u64 (EFIAPI *fn3)(void *, void *, void *);
typedef u64 (EFIAPI *fn_stall)(u64);
typedef u64 (EFIAPI *fn_init)(void *, u64, u64);
typedef u64 (EFIAPI *fn_filter)(void *, u32, u32, u8, u64, void *);
typedef u64 (EFIAPI *fn_send)(void *, u64, u64, void *, void *, void *, void *);
typedef u64 (EFIAPI *fn_receive)(void *, void *, u64 *, void *, void *, void *,
				 void *);

/* Offsets in the tables */
#define FIELD(p, offset) (*(void **)((char *)(p) + (offset)))
#define CON_OUT		64
#define BOOT_SERVICES	96
#define OUTPUT_STRING	8
#define STALL		248
#define LOCATE_PROTOCOL	320
#define START		8
#define INITIALIZE	24
#define SHUTDOWN	40
#define FILTERS		48
#define TRANSMIT	96
#define RECEIVE		104

#define FRAME_SIZE	70

/* What comes right after the code */
#ifdef __x86_64__
#define LOAD_END "lea 9f(%%rip), %0\n"
#else
#define LOAD_END "adr %0, 9f\n"
#endif
#define GET_END(p) \
	__asm__(LOAD_END ".subsection 1\n9:\n.subsection 0\n" : "=r"(p))

EFIAPI __attribute__((section(".text.start")))
u64 start(void *handle, void *st)
{
	void *con = FIELD(st, CON_OUT), *bs = FIELD(st, BOOT_SERVICES);
	volatile u64 guid[2];
	volatile u16 c[2];
	volatile u8 mac[32];
	u8 buf[1600];
	void *net, *frame;
	u64 size;
	int run, i;

	GET_END(frame);
	guid[0] = 0x11d3ac25a19832b9;
	guid[1] = 0x4dc13f2790002d9a;
	if (((fn3)FIELD(bs, LOCATE_PROTOCOL))((void *)guid, 0, &net))
		return 0;
	((fn1)FIELD(net, START))(net);
	((fn_init)FIELD(net, INITIALIZE))(net, 0, 0);
	for (i = 0; i < 32; i++)
		mac[i] = i < 2 ? 0x33 : i == 5;
	c[1] = 0;
	for (run = 0; run < 3; run++) {
		if (run == 1)		/* this address */
			((fn_filter)FIELD(net, FILTERS))(net, 2, 0, 0, 1,
							 (void *)mac);
		if (run == 2)		/* all of them */
			((fn_filter)FIELD(net, FILTERS))(net, 0x10, 2, 1, 0, 0);
		((fn_send)FIELD(net, TRANSMIT))(net, 0, FRAME_SIZE, frame, 0, 0,
						0);
		c[0] = '-';
		for (i = 0; i < 300; i++) {
			size = sizeof(buf);
			if (((fn_receive)FIELD(net, RECEIVE))(net, 0, &size,
							      buf, 0, 0, 0))
				((fn_stall)FIELD(bs, STALL))(1000);
			else if (buf[0] == 0x33 && buf[5] == 1 &&
				 buf[54] == 134)
				c[0] = '+';
		}
		((fn2)FIELD(con, OUTPUT_STRING))(con, (void *)c);
	}
	((fn1)FIELD(net, SHUTDOWN))(net);
	return 0;
}
