/* Common guest-side Forth calls. See COPYING. */
#include "hype.h"
#include "client.h"
#include "kernel/stack.h"
#include "libopenbios/bindings.h"
#include "libc/string.h"

static ucell channel(ucell op, ucell arg)
{
	return hype_request(op, arg, 0, 0);
}

static void control(enum hype_command op)
{
	ucell second = op >= CTL_CHANNEL ? POP() : 0;

	ucell arg = POP();

	PUSH(hype_request(HYPE_CONTROL, arg, op, second));
}

static void ctl_create(void) { control(CTL_CREATE); }
static void ctl_state(void) { control(CTL_STATE); }
static void ctl_start(void) { control(CTL_START); }
static void ctl_stop(void) { control(CTL_STOP); }
static void ctl_reset(void) { control(CTL_RESET); }
static void ctl_destroy(void) { control(CTL_DESTROY); }
static void ctl_boot(void) { control(CTL_BOOT); }
static void ctl_channel(void) { control(CTL_CHANNEL); }
static void ctl_network(void) { control(CTL_NETWORK); }
static void ctl_disk(void) { control(CTL_DISK); }

static void channel_peer(void)
{
	PUSH(channel(HYPE_PEER, 0));
}

static void send_message(void)
{
	ucell len = POP();
	void *addr = cell2pointer(POP());

	if (!len || len > PAGE_SIZE || !channel(HYPE_CAN_SEND, 0)) {
		PUSH(0);
		return;
	}
	memcpy((void *)HYPE_TX, addr, len);
	PUSH(-channel(HYPE_POST, len));
}

static void receive(ucell op)
{
	static uint8_t data[PAGE_SIZE];
	ucell len = channel(op, 0);

	if (len && len <= sizeof(data)) {
		memcpy(data, (void *)HYPE_RX, len);
		if (!channel(HYPE_ACK, 0))
			len = 0;
	} else {
		len = 0;
	}
	PUSH(pointer2cell(data));
	PUSH(len);
}

static void receive_message(void)
{
	receive(HYPE_POLL);
}

static void wait_message(void)
{
	receive(HYPE_WAIT);
}

void hype_bind_client(void)
{
	bind_func("ctl-create", ctl_create);
	bind_func("ctl-state", ctl_state);
	bind_func("ctl-start", ctl_start);
	bind_func("ctl-stop", ctl_stop);
	bind_func("ctl-reset", ctl_reset);
	bind_func("ctl-destroy", ctl_destroy);
	bind_func("ctl-boot", ctl_boot);
	bind_func("ctl-channel", ctl_channel);
	bind_func("ctl-network", ctl_network);
	bind_func("ctl-disk", ctl_disk);
	bind_func("channel-peer", channel_peer);
	bind_func("send-message", send_message);
	bind_func("receive-message", receive_message);
	bind_func("wait-message", wait_message);
}
