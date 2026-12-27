/*
 * UEFI simple network protocol
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 *
 * Sends and receives frames with the read and write methods of the network
 * devices. There is a handle for each of them, but a device is only opened
 * when a program sends its first frame: GRUB initializes all of them even if
 * it does not use any, and to open a wireless card means to join a network.
 */

#include "config.h"
#include "libc/string.h"
#include "libopenbios/bindings.h"
#include "efi.h"

#define ETHER_HEADER	14
#define ETHER_MTU	1500
#define ETHER_TYPE	1		/* interface type */
#define MAC_SIZE	6
#define FRAME_SIZE	2048
#define MAX_SENT	16
#define MAX_MULTICAST	16

#define RECEIVE_UNICAST		0x01
#define RECEIVE_MULTICAST	0x02	/* those of the filter */
#define RECEIVE_BROADCAST	0x04
#define RECEIVE_ALL_MULTICAST	0x10
#define RECEIVE_DEFAULT		(RECEIVE_UNICAST | RECEIVE_BROADCAST)
#define RECEIVE_ALL		(RECEIVE_DEFAULT | RECEIVE_MULTICAST | \
				 RECEIVE_ALL_MULTICAST)

#define INTERRUPT_RECEIVE	0x01
#define INTERRUPT_TRANSMIT	0x02


const efi_guid_t efi_guid_network = {
	0xa19832b9, 0xac25, 0x11d3,
	{ 0x9a, 0x2d, 0x00, 0x90, 0x27, 0x3f, 0xc1, 0x4d }
};

enum { STATE_STOPPED, STATE_STARTED, STATE_INITIALIZED };

typedef struct {
	uint8_t addr[32];
} efi_mac_t;

typedef struct {
	uint32_t state;
	uint32_t hw_address_size;
	uint32_t media_header_size;
	uint32_t max_packet_size;
	uint32_t nvram_size;
	uint32_t nvram_access_size;
	uint32_t receive_filter_mask;
	uint32_t receive_filter;
	uint32_t max_multicast_filter;
	uint32_t multicast_filter_count;
	efi_mac_t multicast_filter[MAX_MULTICAST];
	efi_mac_t current_address;
	efi_mac_t broadcast_address;
	efi_mac_t permanent_address;
	uint8_t if_type;
	efi_bool_t mac_changeable;
	efi_bool_t multiple_tx;
	efi_bool_t media_present_supported;
	efi_bool_t media_present;
} efi_network_mode_t;

typedef struct efi_network {
	uint64_t revision;
	efi_status_t (EFIAPI *start)(struct efi_network *);
	efi_status_t (EFIAPI *stop)(struct efi_network *);
	efi_status_t (EFIAPI *initialize)(struct efi_network *, efi_uintn_t,
					  efi_uintn_t);
	efi_status_t (EFIAPI *reset)(struct efi_network *, efi_bool_t);
	efi_status_t (EFIAPI *shutdown)(struct efi_network *);
	efi_status_t (EFIAPI *receive_filters)(struct efi_network *, uint32_t,
					       uint32_t, efi_bool_t, efi_uintn_t,
					       const efi_mac_t *);
	efi_status_t (EFIAPI *station_address)(struct efi_network *, efi_bool_t,
					       const efi_mac_t *);
	efi_status_t (EFIAPI *statistics)(struct efi_network *, efi_bool_t,
					  efi_uintn_t *, void *);
	efi_status_t (EFIAPI *multicast_mac)(struct efi_network *, efi_bool_t,
					     const uint8_t *, efi_mac_t *);
	efi_status_t (EFIAPI *nvdata)(struct efi_network *, efi_bool_t,
				      efi_uintn_t, efi_uintn_t, void *);
	efi_status_t (EFIAPI *get_status)(struct efi_network *, uint32_t *,
					  void **);
	efi_status_t (EFIAPI *transmit)(struct efi_network *, efi_uintn_t,
					efi_uintn_t, void *, const efi_mac_t *,
					const efi_mac_t *, const uint16_t *);
	efi_status_t (EFIAPI *receive)(struct efi_network *, efi_uintn_t *,
				       efi_uintn_t *, void *, efi_mac_t *,
				       efi_mac_t *, uint16_t *);
	efi_event_t wait_for_packet;
	efi_network_mode_t *mode;
} efi_network_t;

struct nic {
	efi_network_t snp;		/* first, see to_nic() */
	efi_network_mode_t mode;
	efi_handle_t handle;
	struct nic *next;
	struct efi_net_info info;
	void *sent[MAX_SENT];		/* buffers to give back */
	int n_sent;
	long frame_len;			/* 0 if there is no frame */
	uint8_t frame[FRAME_SIZE];	/* received, not yet picked up */
};

static struct nic *nics;

static struct nic *to_nic(efi_network_t *snp)
{
	return (struct nic *)snp;
}

/* Is the network interface in the state that a call needs? */
static efi_status_t check(struct nic *nic, uint32_t state)
{
	if (!nic)
		return EFI_INVALID_PARAMETER;
	if (efi_exited)
		return EFI_UNSUPPORTED;
	if (nic->mode.state == state)
		return EFI_SUCCESS;
	return nic->mode.state == STATE_STOPPED ? EFI_NOT_STARTED
						: EFI_DEVICE_ERROR;
}

static efi_status_t EFIAPI net_start(efi_network_t *this)
{
	struct nic *nic = to_nic(this);

	if (!nic)
		return EFI_INVALID_PARAMETER;
	if (nic->mode.state != STATE_STOPPED)
		return EFI_ALREADY_STARTED;
	nic->mode.state = STATE_STARTED;
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI net_stop(efi_network_t *this)
{
	efi_status_t status = check(to_nic(this), STATE_STARTED);

	if (status == EFI_SUCCESS)
		to_nic(this)->mode.state = STATE_STOPPED;
	return status;
}

static efi_status_t EFIAPI net_initialize(efi_network_t *this,
					  efi_uintn_t extra_rx,
					  efi_uintn_t extra_tx)
{
	struct nic *nic = to_nic(this);
	efi_status_t status = check(nic, STATE_STARTED);

	if (status != EFI_SUCCESS)
		return status;
	nic->n_sent = 0;
	nic->frame_len = 0;
	nic->mode.receive_filter = RECEIVE_DEFAULT;
	nic->mode.multicast_filter_count = 0;
	nic->mode.state = STATE_INITIALIZED;
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI net_reset(efi_network_t *this, efi_bool_t extended)
{
	return check(to_nic(this), STATE_INITIALIZED);
}

/* The device stays open, as programs shut it down and start it again. It
 * would take a wireless card seconds to join its network again. */
static efi_status_t EFIAPI net_shutdown(efi_network_t *this)
{
	struct nic *nic = to_nic(this);
	efi_status_t status = check(nic, STATE_INITIALIZED);

	if (status != EFI_SUCCESS)
		return status;
	nic->n_sent = 0;
	nic->frame_len = 0;
	nic->mode.receive_filter = 0;
	nic->mode.state = STATE_STARTED;
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI net_receive_filters(efi_network_t *this,
					       uint32_t enable, uint32_t disable,
					       efi_bool_t reset_multicast,
					       efi_uintn_t count,
					       const efi_mac_t *filter)
{
	struct nic *nic = to_nic(this);
	efi_status_t status = check(nic, STATE_INITIALIZED);

	if (status != EFI_SUCCESS)
		return status;
	if ((enable & ~RECEIVE_ALL) ||
	    (!reset_multicast && count && (count > MAX_MULTICAST || !filter)))
		return EFI_INVALID_PARAMETER;
	nic->mode.receive_filter = (nic->mode.receive_filter | enable) & ~disable;
	if (reset_multicast) {
		nic->mode.multicast_filter_count = 0;
	} else if (count) {
		memcpy(nic->mode.multicast_filter, filter, count * sizeof(*filter));
		nic->mode.multicast_filter_count = count;
	}
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI net_station_address(efi_network_t *this,
					       efi_bool_t reset,
					       const efi_mac_t *address)
{
	struct nic *nic = to_nic(this);
	efi_status_t status = check(nic, STATE_INITIALIZED);

	if (status != EFI_SUCCESS)
		return status;
	if (reset)
		return EFI_SUCCESS;
	if (!address)
		return EFI_INVALID_PARAMETER;
	return memcmp(address, &nic->mode.permanent_address, MAC_SIZE) ?
		EFI_UNSUPPORTED : EFI_SUCCESS;
}

static efi_status_t EFIAPI net_statistics(efi_network_t *this, efi_bool_t reset,
					  efi_uintn_t *size, void *table)
{
	efi_status_t status = check(to_nic(this), STATE_INITIALIZED);

	return status == EFI_SUCCESS ? EFI_UNSUPPORTED : status;
}

/* RFC 1112 and RFC 2464 */
static efi_status_t EFIAPI net_multicast_mac(efi_network_t *this,
					     efi_bool_t ipv6, const uint8_t *ip,
					     efi_mac_t *mac)
{
	efi_status_t status = check(to_nic(this), STATE_INITIALIZED);

	if (status != EFI_SUCCESS)
		return status;
	if (!ip || !mac)
		return EFI_INVALID_PARAMETER;
	memset(mac, 0, sizeof(*mac));
	if (ipv6) {
		mac->addr[0] = mac->addr[1] = 0x33;
		memcpy(mac->addr + 2, ip + 12, 4);
	} else {
		mac->addr[0] = 0x01;
		mac->addr[2] = 0x5e;
		mac->addr[3] = ip[1] & 0x7f;
		mac->addr[4] = ip[2];
		mac->addr[5] = ip[3];
	}
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI net_nvdata(efi_network_t *this, efi_bool_t read,
				      efi_uintn_t offset, efi_uintn_t size,
				      void *buf)
{
	efi_status_t status = check(to_nic(this), STATE_INITIALIZED);

	return status == EFI_SUCCESS ? EFI_UNSUPPORTED : status;
}

/* The devices give us all multicasts */
static int wanted(const struct nic *nic, const uint8_t *frame)
{
	uint32_t i;

	if (!memcmp(frame, &nic->mode.current_address, MAC_SIZE))
		return nic->mode.receive_filter & RECEIVE_UNICAST;
	if (!memcmp(frame, &nic->mode.broadcast_address, MAC_SIZE))
		return nic->mode.receive_filter & RECEIVE_BROADCAST;
	if (!(frame[0] & 1))
		return 0;
	if (nic->mode.receive_filter & RECEIVE_ALL_MULTICAST)
		return 1;
	if (nic->mode.receive_filter & RECEIVE_MULTICAST)
		for (i = 0; i < nic->mode.multicast_filter_count; i++)
			if (!memcmp(frame, &nic->mode.multicast_filter[i], MAC_SIZE))
				return 1;
	return 0;
}

/* Is there a frame for the program? */
static int poll_frame(struct nic *nic)
{
	long len;

	if (!nic->info.net)
		return 0;
	while (!nic->frame_len) {
		len = efi_net_read(nic->info.net, nic->frame, sizeof(nic->frame));
		if (len <= 0)
			return 0;
		if (len >= ETHER_HEADER && wanted(nic, nic->frame))
			nic->frame_len = len;
	}
	return 1;
}

static efi_status_t EFIAPI net_get_status(efi_network_t *this,
					  uint32_t *interrupt, void **buffer)
{
	struct nic *nic = to_nic(this);
	efi_status_t status = check(nic, STATE_INITIALIZED);

	if (status != EFI_SUCCESS)
		return status;
	if (!interrupt && !buffer)
		return EFI_INVALID_PARAMETER;
	if (interrupt)
		*interrupt = (poll_frame(nic) ? INTERRUPT_RECEIVE : 0) |
			     (nic->n_sent ? INTERRUPT_TRANSMIT : 0);
	if (buffer) {
		*buffer = NULL;
		if (nic->n_sent) {
			*buffer = nic->sent[0];
			nic->n_sent--;
			memmove(nic->sent, nic->sent + 1,
				nic->n_sent * sizeof(nic->sent[0]));
		}
	}
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI net_transmit(efi_network_t *this,
					efi_uintn_t header_size,
					efi_uintn_t size, void *buf,
					const efi_mac_t *src,
					const efi_mac_t *dst,
					const uint16_t *protocol)
{
	struct nic *nic = to_nic(this);
	efi_status_t status = check(nic, STATE_INITIALIZED);
	uint8_t *header = buf;

	if (status != EFI_SUCCESS)
		return status;
	if (!buf || size > ETHER_HEADER + ETHER_MTU ||
	    (header_size && (header_size != ETHER_HEADER || !dst || !protocol)))
		return EFI_INVALID_PARAMETER;
	if (size < ETHER_HEADER)
		return EFI_BUFFER_TOO_SMALL;
	if (nic->n_sent == MAX_SENT)
		return EFI_NOT_READY;
	if (!nic->info.net && !efi_net_open(&nic->info))
		return EFI_DEVICE_ERROR;

	if (header_size) {
		memcpy(header, dst, MAC_SIZE);
		memcpy(header + MAC_SIZE, src ? src : &nic->mode.current_address,
		       MAC_SIZE);
		header[12] = *protocol >> 8;
		header[13] = *protocol;
	}
	if (efi_net_write(nic->info.net, buf, size))
		return EFI_DEVICE_ERROR;
	nic->sent[nic->n_sent++] = buf;
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI net_receive(efi_network_t *this,
				       efi_uintn_t *header_size,
				       efi_uintn_t *size, void *buf,
				       efi_mac_t *src, efi_mac_t *dst,
				       uint16_t *protocol)
{
	struct nic *nic = to_nic(this);
	efi_status_t status = check(nic, STATE_INITIALIZED);
	efi_uintn_t room;

	if (status != EFI_SUCCESS)
		return status;
	if (!size || !buf)
		return EFI_INVALID_PARAMETER;
	if (!poll_frame(nic))
		return EFI_NOT_READY;
	room = *size;
	*size = nic->frame_len;
	if (room < *size)
		return EFI_BUFFER_TOO_SMALL;

	memcpy(buf, nic->frame, nic->frame_len);
	nic->frame_len = 0;
	if (header_size)
		*header_size = ETHER_HEADER;
	if (dst) {
		memset(dst, 0, sizeof(*dst));
		memcpy(dst, nic->frame, MAC_SIZE);
	}
	if (src) {
		memset(src, 0, sizeof(*src));
		memcpy(src, nic->frame + MAC_SIZE, MAC_SIZE);
	}
	if (protocol)
		*protocol = nic->frame[12] << 8 | nic->frame[13];
	return EFI_SUCCESS;
}

static void EFIAPI net_wait_for_packet(efi_event_t event, void *context)
{
	struct nic *nic = context;

	if (check(nic, STATE_INITIALIZED) == EFI_SUCCESS && poll_frame(nic))
		efi_bs.signal_event(event);
}

static const efi_network_t methods = {
	.revision = 0x00010000,
	.start = net_start,
	.stop = net_stop,
	.initialize = net_initialize,
	.reset = net_reset,
	.shutdown = net_shutdown,
	.receive_filters = net_receive_filters,
	.station_address = net_station_address,
	.statistics = net_statistics,
	.multicast_mac = net_multicast_mac,
	.nvdata = net_nvdata,
	.get_status = net_get_status,
	.transmit = net_transmit,
	.receive = net_receive,
};

/* The firmware may use the devices again, after the last program is done */
void efi_network_close(void)
{
	struct nic *nic;

	for (nic = nics; nic; nic = nic->next) {
		if (nic->info.net)
			efi_net_close(&nic->info);
		nic->mode.state = STATE_STOPPED;
	}
}

static int add_nic(const struct efi_net_info *info, uint32_t number)
{
	/* Device path nodes: this GUID and a number, and the address */
	struct {
		efi_guid_t guid;
		uint32_t number;
	} __attribute__((packed)) node = {
		{ 0x5b0c7e93, 0x1f4d, 0x4a26,
		  { 0xb8, 0x02, 0xd6, 0x3e, 0x97, 0x4a, 0x15, 0xcf } }, number
	};
	struct {
		efi_mac_t mac;
		uint8_t if_type;
	} __attribute__((packed)) mac = { .if_type = ETHER_TYPE };
	struct nic *nic = efi_alloc(sizeof(*nic));
	efi_device_path_t *path, *device;

	if (!nic)
		return 0;
	nic->snp = methods;
	nic->snp.mode = &nic->mode;
	nic->info = *info;
	nic->mode.hw_address_size = MAC_SIZE;
	nic->mode.media_header_size = ETHER_HEADER;
	nic->mode.max_packet_size = ETHER_MTU;
	nic->mode.receive_filter_mask = RECEIVE_ALL;
	nic->mode.max_multicast_filter = MAX_MULTICAST;
	nic->mode.if_type = ETHER_TYPE;
	nic->mode.multiple_tx = 1;
	memset(&nic->mode.broadcast_address, 0xff, MAC_SIZE);
	memcpy(&nic->mode.permanent_address, info->mac, MAC_SIZE);
	memcpy(&nic->mode.current_address, info->mac, MAC_SIZE);
	memcpy(&mac.mac, info->mac, MAC_SIZE);

	device = efi_append_node(NULL, EFI_DP_HARDWARE, EFI_DP_VENDOR, &node,
				 sizeof(node));
	if (!device)
		return 0;
	path = efi_append_node(device, EFI_DP_MESSAGING, EFI_DP_MAC, &mac,
			       sizeof(mac));
	efi_free(device);
	if (!path)
		return 0;
	efi_bs.create_event(EVT_NOTIFY_WAIT, EFI_TPL_NOTIFY, net_wait_for_packet,
			    nic, &nic->snp.wait_for_packet);
	nic->next = nics;
	nics = nic;
	efi_bs.install_multiple(&nic->handle, &efi_guid_device_path, path,
				&efi_guid_network, &nic->snp, NULL);
	return 1;
}

/* The path of the network device, or NULL if it is none */
const efi_device_path_t *efi_net_path(unsigned long device)
{
	struct nic *nic;

	for (nic = nics; nic; nic = nic->next)
		if (nic->info.device == device)
			return efi_get_protocol(nic->handle,
						&efi_guid_device_path);
	return NULL;
}

void efi_network_init(void)
{
	struct efi_net_info info = { 0 };
	uint32_t number = 0;

	while (efi_next_net(&info))
		if (!add_nic(&info, number++))
			return;
}
