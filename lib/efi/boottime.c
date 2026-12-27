/*
 * UEFI boot services: events, handles and protocols
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libc/string.h"
#include "libopenbios/bindings.h"
#include "efi.h"

const efi_guid_t efi_guid_loaded_image =
	{ 0x5b1b31a1, 0x9562, 0x11d2, { 0x8e, 0x3f, 0x00, 0xa0, 0xc9, 0x69, 0x72, 0x3b } };
const efi_guid_t efi_guid_loaded_image_device_path =
	{ 0xbc62157e, 0x3e33, 0x4fec, { 0x99, 0x20, 0x2d, 0x3b, 0x36, 0xd7, 0x50, 0xdf } };
const efi_guid_t efi_guid_device_path =
	{ 0x09576e91, 0x6d3f, 0x11d2, { 0x8e, 0x39, 0x00, 0xa0, 0xc9, 0x69, 0x72, 0x3b } };
const efi_guid_t efi_guid_text_input =
	{ 0x387477c1, 0x69c7, 0x11d2, { 0x8e, 0x39, 0x00, 0xa0, 0xc9, 0x69, 0x72, 0x3b } };
const efi_guid_t efi_guid_text_output =
	{ 0x387477c2, 0x69c7, 0x11d2, { 0x8e, 0x39, 0x00, 0xa0, 0xc9, 0x69, 0x72, 0x3b } };

const efi_guid_t efi_guid_disk_io =
	{ 0xce345171, 0xba0b, 0x11d2, { 0x8e, 0x4f, 0x00, 0xa0, 0xc9, 0x69, 0x72, 0x3b } };
const efi_guid_t efi_guid_block_io =
	{ 0x964e5b21, 0x6459, 0x11d2, { 0x8e, 0x39, 0x00, 0xa0, 0xc9, 0x69, 0x72, 0x3b } };
const efi_guid_t efi_guid_file_system =
	{ 0x964e5b22, 0x6459, 0x11d2, { 0x8e, 0x39, 0x00, 0xa0, 0xc9, 0x69, 0x72, 0x3b } };

/* Event groups */
static const efi_guid_t guid_exit_boot_services =
	{ 0x27abf055, 0xb1b8, 0x4c26, { 0x80, 0x48, 0x74, 0x8f, 0x37, 0xba, 0xa2, 0xdf } };
static const efi_guid_t guid_virtual_address_change =
	{ 0x13fa7698, 0xc831, 0x49c7, { 0x87, 0xea, 0x8f, 0x43, 0xfc, 0xc2, 0x51, 0x96 } };
static const efi_guid_t guid_before_exit_boot_services =
	{ 0x8be0e274, 0x3970, 0x4b44, { 0x80, 0xc5, 0x1a, 0xb9, 0x50, 0x2f, 0x3b, 0xfc } };

static const efi_guid_t guid_driver_binding =
	{ 0x18a031ab, 0xb443, 0x4d1a, { 0xa5, 0xc0, 0x0c, 0x09, 0x26, 0x1e, 0x9f, 0x71 } };

/* Configuration tables */
static const efi_guid_t guid_acpi10 =
	{ 0xeb9d2d30, 0x2d88, 0x11d3, { 0x9a, 0x16, 0x00, 0x90, 0x27, 0x3f, 0xc1, 0x4d } };
static const efi_guid_t guid_acpi20 =
	{ 0x8868e871, 0xe4f1, 0x11d3, { 0xbc, 0x22, 0x00, 0x80, 0xc7, 0x3c, 0x88, 0x81 } };
static const efi_guid_t guid_smbios =
	{ 0xeb9d2d31, 0x2d88, 0x11d3, { 0x9a, 0x16, 0x00, 0x90, 0x27, 0x3f, 0xc1, 0x4d } };
static const efi_guid_t guid_dtb =
	{ 0xb1b621d5, 0xf19c, 0x41a5, { 0x83, 0x0b, 0xd9, 0x15, 0x2c, 0x69, 0xaa, 0xe0 } };
static const efi_guid_t guid_smbios3 =
	{ 0xf2fd1544, 0x9794, 0x4a2c, { 0x99, 0x2e, 0xe5, 0xbb, 0xcf, 0x20, 0xe3, 0x94 } };

int efi_exited;

int efi_guid_equal(const efi_guid_t *a, const efi_guid_t *b)
{
	return memcmp(a, b, sizeof(*a)) == 0;
}

static efi_status_t EFIAPI efi_calculate_crc32(const void *data, efi_uintn_t size,
					       uint32_t *result)
{
	const uint8_t *p = data;
	uint32_t crc = ~0U;
	int i;

	if (!data || !size || !result)
		return EFI_INVALID_PARAMETER;
	while (size--) {
		crc ^= *p++;
		for (i = 0; i < 8; i++)
			crc = crc >> 1 ^ (crc & 1 ? 0xedb88320 : 0);
	}
	*result = ~crc;
	return EFI_SUCCESS;
}

void efi_update_crc(efi_table_hdr_t *hdr)
{
	uint32_t crc;

	hdr->crc32 = 0;
	efi_calculate_crc32(hdr, hdr->header_size, &crc);
	hdr->crc32 = crc;
}

/*
 * Events. There are no timer interrupts: timers are checked whenever a
 * program waits, stalls, checks an event or lowers its priority.
 */
struct efi_event {
	struct efi_event *next;
	uint32_t type;
	efi_tpl_t tpl;
	efi_notify_t notify;
	void *context;
	efi_guid_t group;
	int has_group;
	int signaled;
	int queued;		/* the notification function has to run */
	uint32_t timer;		/* enum efi_timer_delay */
	uint64_t due;		/* in ms */
	uint64_t period;
};

static struct efi_event *events;
static efi_tpl_t tpl = EFI_TPL_APPLICATION;

static int valid_event(efi_event_t event)
{
	struct efi_event *e;

	for (e = events; e; e = e->next)
		if (e == event)
			return 1;
	return 0;
}

static void signal_one(struct efi_event *e)
{
	if (e->signaled)
		return;
	e->signaled = 1;
	if (e->type & EVT_NOTIFY_SIGNAL)
		e->queued = 1;
}

/* Run the notification functions that have a higher priority than ours */
static void dispatch(void)
{
	efi_tpl_t old = tpl;

	for (;;) {
		struct efi_event *e, *best = NULL;

		for (e = events; e; e = e->next)
			if (e->queued && e->tpl > old && (!best || e->tpl > best->tpl))
				best = e;
		if (!best)
			break;
		best->queued = 0;
		if (best->type & EVT_NOTIFY_SIGNAL)
			best->signaled = 0;
		tpl = best->tpl;
		best->notify(best, best->context);
		tpl = old;
	}
}

static void signal_guid(const efi_guid_t *group)
{
	struct efi_event *e;

	for (e = events; e; e = e->next)
		if (e->has_group && efi_guid_equal(&e->group, group))
			signal_one(e);
}

static void poll_events(void)
{
	struct efi_event *e;
	uint64_t now;

	if (!efi_exited && tpl < EFI_TPL_HIGH_LEVEL) {
		now = efi_msecs();
		for (e = events; e; e = e->next) {
			if (e->timer == EFI_TIMER_CANCEL || now < e->due)
				continue;
			if (e->timer == EFI_TIMER_PERIODIC)
				e->due = now + e->period;
			else
				e->timer = EFI_TIMER_CANCEL;
			signal_one(e);
		}
	}
	dispatch();
}

static efi_tpl_t EFIAPI efi_raise_tpl(efi_tpl_t new)
{
	efi_tpl_t old = tpl;

	tpl = new;
	return old;
}

static void EFIAPI efi_restore_tpl(efi_tpl_t old)
{
	tpl = old;
	poll_events();
}

static efi_status_t EFIAPI efi_create_event_ex(uint32_t type, efi_tpl_t notify_tpl,
					       efi_notify_t notify, const void *context,
					       const efi_guid_t *group,
					       efi_event_t *event)
{
	struct efi_event *e;
	uint32_t kind = type & (EVT_NOTIFY_WAIT | EVT_NOTIFY_SIGNAL);

	if (!event || kind == (EVT_NOTIFY_WAIT | EVT_NOTIFY_SIGNAL))
		return EFI_INVALID_PARAMETER;
	if (kind && (!notify || notify_tpl <= EFI_TPL_APPLICATION ||
		     notify_tpl >= EFI_TPL_HIGH_LEVEL))
		return EFI_INVALID_PARAMETER;
	if (type == EVT_SIGNAL_EXIT_BOOT_SERVICES ||
	    type == EVT_SIGNAL_VIRTUAL_ADDRESS_CHANGE) {
		if (group)
			return EFI_INVALID_PARAMETER;
		group = type == EVT_SIGNAL_EXIT_BOOT_SERVICES ?
			&guid_exit_boot_services : &guid_virtual_address_change;
	}

	e = efi_alloc(sizeof(*e));
	if (!e)
		return EFI_OUT_OF_RESOURCES;
	e->type = type;
	if (kind) {
		e->tpl = notify_tpl;
		e->notify = notify;
		e->context = (void *)context;
	}
	if (group) {
		e->group = *group;
		e->has_group = 1;
	}
	e->next = events;
	events = e;
	*event = e;
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI efi_create_event(uint32_t type, efi_tpl_t notify_tpl,
					    efi_notify_t notify, void *context,
					    efi_event_t *event)
{
	return efi_create_event_ex(type, notify_tpl, notify, context, NULL, event);
}

static efi_status_t EFIAPI efi_set_timer(efi_event_t event, uint32_t delay,
					 uint64_t time)
{
	/* Units of 100 ns, rounded up. 0 means the next timer tick. */
	uint64_t ms = time / 10000 + (time % 10000 != 0);

	if (!valid_event(event) || !(event->type & EVT_TIMER) ||
	    delay > EFI_TIMER_RELATIVE)
		return EFI_INVALID_PARAMETER;
	event->timer = delay;
	event->period = ms ? ms : 1;
	if (delay != EFI_TIMER_CANCEL)
		event->due = efi_msecs() + ms;
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI efi_signal_event(efi_event_t event)
{
	if (!valid_event(event))
		return EFI_INVALID_PARAMETER;
	if (event->has_group)
		signal_guid(&event->group);
	else
		signal_one(event);
	dispatch();
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI efi_close_event(efi_event_t event)
{
	struct efi_event **p;

	for (p = &events; *p; p = &(*p)->next) {
		if (*p == event) {
			*p = event->next;
			efi_free(event);
			return EFI_SUCCESS;
		}
	}
	return EFI_INVALID_PARAMETER;
}

static efi_status_t EFIAPI efi_check_event(efi_event_t event)
{
	if (!valid_event(event) || (event->type & EVT_NOTIFY_SIGNAL))
		return EFI_INVALID_PARAMETER;
	poll_events();
	if (!event->signaled && (event->type & EVT_NOTIFY_WAIT)) {
		event->queued = 1;
		dispatch();
	}
	if (!event->signaled)
		return EFI_NOT_READY;
	event->signaled = 0;
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI efi_wait_for_event(efi_uintn_t count, efi_event_t *list,
					      efi_uintn_t *index)
{
	efi_status_t status;
	efi_uintn_t i;

	if (!count || !list || !index)
		return EFI_INVALID_PARAMETER;
	if (tpl != EFI_TPL_APPLICATION)
		return EFI_UNSUPPORTED;
	for (;;) {
		for (i = 0; i < count; i++) {
			status = efi_check_event(list[i]);
			if (status != EFI_NOT_READY) {
				*index = i;
				return status;
			}
		}
	}
}

static efi_status_t EFIAPI efi_stall(efi_uintn_t usecs)
{
	/* One more, because the current millisecond is partly over */
	uint64_t end = efi_msecs() + (usecs + 999) / 1000 + 1;

	do
		poll_events();
	while (efi_msecs() < end);
	return EFI_SUCCESS;
}

/*
 * Handles and protocols
 */
struct open_entry {
	struct open_entry *next;
	efi_open_info_t info;
};

struct protocol {
	struct protocol *next;
	efi_guid_t guid;
	void *interface;
	struct open_entry *opens;
	uint64_t serial;	/* order of installation */
};

struct efi_object {
	struct efi_object *next;
	struct protocol *protocols;
};

struct protocol_notify {
	struct protocol_notify *next;
	efi_guid_t guid;
	efi_event_t event;
	uint64_t seen;		/* serial of the last one reported */
};

static struct efi_object *handles;
static struct protocol_notify *notifies;
static uint64_t protocol_serial;

int efi_valid_handle(efi_handle_t handle)
{
	struct efi_object *h;

	for (h = handles; h; h = h->next)
		if (h == handle)
			return 1;
	return 0;
}

static struct protocol *find_protocol(efi_handle_t handle, const efi_guid_t *guid)
{
	struct protocol *p;

	for (p = handle->protocols; p; p = p->next)
		if (efi_guid_equal(&p->guid, guid))
			return p;
	return NULL;
}

void *efi_get_protocol(efi_handle_t handle, const efi_guid_t *guid)
{
	struct protocol *p;

	if (!efi_valid_handle(handle))
		return NULL;
	p = find_protocol(handle, guid);
	return p ? p->interface : NULL;
}

static void protocol_added(struct protocol *p)
{
	struct protocol_notify *n;

	p->serial = ++protocol_serial;
	for (n = notifies; n; n = n->next)
		if (efi_guid_equal(&n->guid, &p->guid) && valid_event(n->event))
			signal_one(n->event);
}

static efi_status_t EFIAPI efi_install_protocol(efi_handle_t *handle,
						const efi_guid_t *guid,
						uint32_t type, void *interface)
{
	struct efi_object *h;
	struct protocol *p, **tail;

	if (!handle || !guid || type != 0)
		return EFI_INVALID_PARAMETER;
	if (*handle && (!efi_valid_handle(*handle) || find_protocol(*handle, guid)))
		return EFI_INVALID_PARAMETER;

	p = efi_alloc(sizeof(*p));
	if (!p)
		return EFI_OUT_OF_RESOURCES;
	p->guid = *guid;
	p->interface = interface;

	if (!*handle) {
		struct efi_object **last;

		h = efi_alloc(sizeof(*h));
		if (!h) {
			efi_free(p);
			return EFI_OUT_OF_RESOURCES;
		}
		for (last = &handles; *last; last = &(*last)->next)
			;
		*last = h;
		*handle = h;
	}
	for (tail = &(*handle)->protocols; *tail; tail = &(*tail)->next)
		;
	*tail = p;
	protocol_added(p);
	dispatch();
	return EFI_SUCCESS;
}

/* The entry of a driver that has opened this protocol */
static struct open_entry *driver_of(efi_handle_t handle, const efi_guid_t *guid,
				    void *interface)
{
	struct protocol *p = efi_valid_handle(handle) ?
			     find_protocol(handle, guid) : NULL;
	struct open_entry *o;

	if (!p || p->interface != interface)
		return NULL;
	for (o = p->opens; o; o = o->next)
		if (o->info.attributes & EFI_OPEN_BY_DRIVER)
			return o;
	return NULL;
}

static efi_status_t EFIAPI efi_uninstall_protocol(efi_handle_t handle,
						  const efi_guid_t *guid,
						  void *interface)
{
	struct efi_object **h;
	struct protocol **pp, *p;
	struct open_entry *o;

	if (!guid || !efi_valid_handle(handle))
		return EFI_INVALID_PARAMETER;
	/* Drivers that use it have to stop first */
	while ((o = driver_of(handle, guid, interface)))
		if (efi_bs.disconnect_controller(o->info.controller_handle,
						 o->info.agent_handle, NULL) !=
		    EFI_SUCCESS || o == driver_of(handle, guid, interface))
			return EFI_ACCESS_DENIED;
	if (!efi_valid_handle(handle))
		return EFI_NOT_FOUND;
	for (pp = &handle->protocols; *pp; pp = &(*pp)->next)
		if (efi_guid_equal(&(*pp)->guid, guid) && (*pp)->interface == interface)
			break;
	p = *pp;
	if (!p)
		return EFI_NOT_FOUND;
	for (o = p->opens; o; o = o->next)
		if (o->info.attributes & (EFI_OPEN_BY_DRIVER | EFI_OPEN_EXCLUSIVE))
			return EFI_ACCESS_DENIED;

	while ((o = p->opens)) {
		p->opens = o->next;
		efi_free(o);
	}
	*pp = p->next;
	efi_free(p);

	/* A handle without protocols does not exist */
	if (!handle->protocols) {
		for (h = &handles; *h != handle; h = &(*h)->next)
			;
		*h = handle->next;
		efi_free(handle);
	}
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI efi_reinstall_protocol(efi_handle_t handle,
						  const efi_guid_t *guid,
						  void *old, void *new)
{
	struct protocol *p;

	if (!guid || !efi_valid_handle(handle))
		return EFI_INVALID_PARAMETER;
	p = find_protocol(handle, guid);
	if (!p || p->interface != old)
		return EFI_NOT_FOUND;
	p->interface = new;
	protocol_added(p);
	dispatch();
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI efi_open_protocol(efi_handle_t handle,
					     const efi_guid_t *guid, void **interface,
					     efi_handle_t agent,
					     efi_handle_t controller,
					     uint32_t attributes)
{
	struct protocol *p;
	struct open_entry *o;

	if (!guid || !efi_valid_handle(handle) ||
	    (!interface && attributes != EFI_OPEN_TEST_PROTOCOL))
		return EFI_INVALID_PARAMETER;

	switch (attributes) {
	case EFI_OPEN_BY_HANDLE_PROTOCOL:
	case EFI_OPEN_GET_PROTOCOL:
	case EFI_OPEN_TEST_PROTOCOL:
		break;
	case EFI_OPEN_BY_CHILD_CONTROLLER:
		if (handle == controller)
			return EFI_INVALID_PARAMETER;
		/* fall through */
	case EFI_OPEN_BY_DRIVER:
	case EFI_OPEN_BY_DRIVER | EFI_OPEN_EXCLUSIVE:
		if (!efi_valid_handle(controller))
			return EFI_INVALID_PARAMETER;
		/* fall through */
	case EFI_OPEN_EXCLUSIVE:
		if (!efi_valid_handle(agent))
			return EFI_INVALID_PARAMETER;
		break;
	default:
		return EFI_INVALID_PARAMETER;
	}

	p = find_protocol(handle, guid);
	if (!p) {
		if (interface)
			*interface = NULL;
		return EFI_UNSUPPORTED;
	}

	if (attributes & (EFI_OPEN_BY_DRIVER | EFI_OPEN_EXCLUSIVE)) {
		for (o = p->opens; o; o = o->next) {
			if (!(o->info.attributes &
			      (EFI_OPEN_BY_DRIVER | EFI_OPEN_EXCLUSIVE)))
				continue;
			if ((attributes & EFI_OPEN_BY_DRIVER) &&
			    o->info.attributes == attributes &&
			    o->info.agent_handle == agent &&
			    o->info.controller_handle == controller) {
				if (interface)
					*interface = p->interface;
				return EFI_ALREADY_STARTED;
			}
			return EFI_ACCESS_DENIED;
		}
	}

	if (agent) {
		for (o = p->opens; o; o = o->next)
			if (o->info.agent_handle == agent &&
			    o->info.controller_handle == controller &&
			    o->info.attributes == attributes)
				break;
		if (!o) {
			o = efi_alloc(sizeof(*o));
			if (!o)
				return EFI_OUT_OF_RESOURCES;
			o->info.agent_handle = agent;
			o->info.controller_handle = controller;
			o->info.attributes = attributes;
			o->next = p->opens;
			p->opens = o;
		}
		o->info.open_count++;
	}
	if (interface && attributes != EFI_OPEN_TEST_PROTOCOL)
		*interface = p->interface;
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI efi_close_protocol(efi_handle_t handle,
					      const efi_guid_t *guid,
					      efi_handle_t agent,
					      efi_handle_t controller)
{
	struct protocol *p;
	struct open_entry **pp, *o;
	efi_status_t status = EFI_NOT_FOUND;

	if (!guid || !efi_valid_handle(handle) || !efi_valid_handle(agent) ||
	    (controller && !efi_valid_handle(controller)))
		return EFI_INVALID_PARAMETER;
	p = find_protocol(handle, guid);
	if (!p)
		return EFI_NOT_FOUND;
	for (pp = &p->opens; (o = *pp); ) {
		if (o->info.agent_handle == agent &&
		    o->info.controller_handle == controller) {
			*pp = o->next;
			efi_free(o);
			status = EFI_SUCCESS;
		} else {
			pp = &o->next;
		}
	}
	return status;
}

static efi_status_t EFIAPI efi_open_protocol_information(efi_handle_t handle,
							 const efi_guid_t *guid,
							 efi_open_info_t **buffer,
							 efi_uintn_t *count)
{
	struct protocol *p;
	struct open_entry *o;
	efi_uintn_t n = 0;

	if (!guid || !buffer || !count || !efi_valid_handle(handle))
		return EFI_INVALID_PARAMETER;
	p = find_protocol(handle, guid);
	if (!p)
		return EFI_NOT_FOUND;
	for (o = p->opens; o; o = o->next)
		n++;
	*buffer = efi_alloc(n * sizeof(**buffer));
	if (!*buffer)
		return EFI_OUT_OF_RESOURCES;
	*count = n;
	for (n = 0, o = p->opens; o; o = o->next)
		(*buffer)[n++] = o->info;
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI efi_handle_protocol(efi_handle_t handle,
					       const efi_guid_t *guid,
					       void **interface)
{
	return efi_open_protocol(handle, guid, interface, NULL, NULL,
				 EFI_OPEN_BY_HANDLE_PROTOCOL);
}

static efi_status_t EFIAPI efi_protocols_per_handle(efi_handle_t handle,
						    efi_guid_t ***buffer,
						    efi_uintn_t *count)
{
	struct protocol *p;
	efi_uintn_t n = 0;

	if (!buffer || !count || !efi_valid_handle(handle))
		return EFI_INVALID_PARAMETER;
	for (p = handle->protocols; p; p = p->next)
		n++;
	*buffer = efi_alloc(n * sizeof(**buffer));
	if (!*buffer)
		return EFI_OUT_OF_RESOURCES;
	*count = n;
	for (n = 0, p = handle->protocols; p; p = p->next)
		(*buffer)[n++] = &p->guid;
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI efi_register_protocol_notify(const efi_guid_t *guid,
							efi_event_t event,
							void **registration)
{
	struct protocol_notify *n;

	if (!guid || !registration || !valid_event(event))
		return EFI_INVALID_PARAMETER;
	n = efi_alloc(sizeof(*n));
	if (!n)
		return EFI_OUT_OF_RESOURCES;
	n->guid = *guid;
	n->event = event;
	n->seen = protocol_serial;
	n->next = notifies;
	notifies = n;
	*registration = n;
	return EFI_SUCCESS;
}

/* The oldest protocol that was installed since the last call */
static struct efi_object *next_notified(struct protocol_notify *n,
					struct protocol **protocol)
{
	struct efi_object *h, *found = NULL;
	struct protocol *p;

	for (h = handles; h; h = h->next) {
		p = find_protocol(h, &n->guid);
		if (p && p->serial > n->seen &&
		    (!found || p->serial < (*protocol)->serial)) {
			found = h;
			*protocol = p;
		}
	}
	return found;
}

static struct protocol_notify *find_notify(void *key)
{
	struct protocol_notify *n;

	for (n = notifies; n; n = n->next)
		if (n == key)
			return n;
	return NULL;
}

static efi_status_t EFIAPI efi_locate_handle(uint32_t how, const efi_guid_t *guid,
					     void *key, efi_uintn_t *size,
					     efi_handle_t *buffer)
{
	struct protocol_notify *n = NULL;
	struct protocol *p = NULL;
	struct efi_object *h, *only = NULL;
	efi_uintn_t need = 0, have;

	if (!size || how > EFI_BY_PROTOCOL ||
	    (how == EFI_BY_PROTOCOL && !guid))
		return EFI_INVALID_PARAMETER;
	if (how == EFI_BY_REGISTER_NOTIFY) {
		n = find_notify(key);
		if (!n)
			return EFI_INVALID_PARAMETER;
		only = next_notified(n, &p);
		if (!only)
			return EFI_NOT_FOUND;
	}
	have = *size;
	for (h = handles; h; h = h->next) {
		if ((how == EFI_BY_REGISTER_NOTIFY && h != only) ||
		    (how == EFI_BY_PROTOCOL && !find_protocol(h, guid)))
			continue;
		need += sizeof(h);
		if (buffer && need <= have)
			buffer[need / sizeof(h) - 1] = h;
	}
	if (!need)
		return EFI_NOT_FOUND;
	*size = need;
	if (need > have)
		return EFI_BUFFER_TOO_SMALL;
	if (!buffer)
		return EFI_INVALID_PARAMETER;
	if (n)
		n->seen = p->serial;
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI efi_locate_handle_buffer(uint32_t how,
						    const efi_guid_t *guid,
						    void *key, efi_uintn_t *count,
						    efi_handle_t **buffer)
{
	efi_uintn_t size = 0;
	efi_status_t status;

	if (!count || !buffer)
		return EFI_INVALID_PARAMETER;
	*count = 0;
	*buffer = NULL;
	status = efi_locate_handle(how, guid, key, &size, NULL);
	if (status != EFI_BUFFER_TOO_SMALL)
		return status;
	*buffer = efi_alloc(size);
	if (!*buffer)
		return EFI_OUT_OF_RESOURCES;
	*count = size / sizeof(efi_handle_t);
	return efi_locate_handle(how, guid, key, &size, *buffer);
}

static efi_status_t EFIAPI efi_locate_protocol(const efi_guid_t *guid, void *key,
					       void **interface)
{
	struct protocol_notify *n;
	struct protocol *p = NULL;
	struct efi_object *h;

	if (!guid || !interface)
		return EFI_INVALID_PARAMETER;
	*interface = NULL;
	if (key) {
		n = find_notify(key);
		if (!n || !next_notified(n, &p))
			return EFI_NOT_FOUND;
		n->seen = p->serial;
		*interface = p->interface;
		return EFI_SUCCESS;
	}
	for (h = handles; h; h = h->next) {
		p = find_protocol(h, guid);
		if (p) {
			*interface = p->interface;
			return EFI_SUCCESS;
		}
	}
	return EFI_NOT_FOUND;
}

/* Length without the end node, 0 if the path is malformed */
efi_uintn_t efi_device_path_size(const efi_device_path_t *dp)
{
	const uint8_t *start = (const uint8_t *)dp;

	while (dp->type != EFI_DP_END) {
		if (EFI_DP_LENGTH(dp) < sizeof(*dp))
			return 0;
		dp = (const void *)((const uint8_t *)dp + EFI_DP_LENGTH(dp));
	}
	return (const uint8_t *)dp - start;
}

efi_device_path_t *efi_append_node(const efi_device_path_t *dp, uint8_t type,
				   uint8_t subtype, const void *data,
				   efi_uintn_t size)
{
	efi_uintn_t old = dp ? efi_device_path_size(dp) : 0;
	uint8_t *new = efi_alloc(old + size + 2 * sizeof(*dp));
	efi_device_path_t *node = (efi_device_path_t *)(new + old);

	if (!new)
		return NULL;
	memcpy(new, dp, old);
	node->type = type;
	node->subtype = subtype;
	node->length[0] = size + sizeof(*node);
	node->length[1] = (size + sizeof(*node)) >> 8;
	memcpy(node + 1, data, size);
	node = (efi_device_path_t *)((uint8_t *)(node + 1) + size);
	node->type = EFI_DP_END;
	node->subtype = EFI_DP_END_ENTIRE;
	node->length[0] = sizeof(*node);
	return (efi_device_path_t *)new;
}

static efi_status_t EFIAPI efi_locate_device_path(const efi_guid_t *guid,
						  efi_device_path_t **path,
						  efi_handle_t *device)
{
	struct efi_object *h, *best = NULL;
	efi_uintn_t best_size = 0, size, path_size;

	if (!guid || !path || !*path)
		return EFI_INVALID_PARAMETER;
	path_size = efi_device_path_size(*path);
	for (h = handles; h; h = h->next) {
		struct protocol *p = find_protocol(h, &efi_guid_device_path);

		if (!p || !p->interface || !find_protocol(h, guid))
			continue;
		size = efi_device_path_size(p->interface);
		if (size > path_size || memcmp(p->interface, *path, size))
			continue;
		if (!best || size > best_size) {
			best = h;
			best_size = size;
		}
	}
	if (!best)
		return EFI_NOT_FOUND;
	if (!device)
		return EFI_INVALID_PARAMETER;
	*device = best;
	*path = (efi_device_path_t *)((uint8_t *)*path + best_size);
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI efi_uninstall_multiple(efi_handle_t handle, ...)
{
	EFI_VA_LIST args;
	efi_status_t status = EFI_SUCCESS;
	efi_guid_t *guid;

	EFI_VA_START(args, handle);
	while (status == EFI_SUCCESS && (guid = __builtin_va_arg(args, efi_guid_t *)))
		status = efi_uninstall_protocol(handle, guid,
						__builtin_va_arg(args, void *));
	EFI_VA_END(args);
	return status == EFI_SUCCESS ? status : EFI_INVALID_PARAMETER;
}

static efi_status_t EFIAPI efi_install_multiple(efi_handle_t *handle, ...)
{
	EFI_VA_LIST args;
	efi_status_t status = EFI_SUCCESS;
	efi_handle_t old;
	efi_guid_t *guid;
	int n = 0;

	if (!handle)
		return EFI_INVALID_PARAMETER;
	old = *handle;
	EFI_VA_START(args, handle);
	while ((guid = __builtin_va_arg(args, efi_guid_t *))) {
		status = efi_install_protocol(handle, guid, 0,
					      __builtin_va_arg(args, void *));
		if (status != EFI_SUCCESS)
			break;
		n++;
	}
	EFI_VA_END(args);
	if (status == EFI_SUCCESS)
		return status;

	/* All or nothing */
	EFI_VA_START(args, handle);
	while (n--) {
		guid = __builtin_va_arg(args, efi_guid_t *);
		efi_uninstall_protocol(*handle, guid, __builtin_va_arg(args, void *));
	}
	EFI_VA_END(args);
	*handle = old;
	return status;
}

/*
 * Drivers. The firmware has none, all of its devices are present already.
 * Programs such as iPXE bring their own.
 */
typedef struct efi_driver_binding {
	efi_status_t (EFIAPI *supported)(struct efi_driver_binding *,
					 efi_handle_t, efi_device_path_t *);
	efi_status_t (EFIAPI *start)(struct efi_driver_binding *,
				     efi_handle_t, efi_device_path_t *);
	efi_status_t (EFIAPI *stop)(struct efi_driver_binding *, efi_handle_t,
				    efi_uintn_t, efi_handle_t *);
	uint32_t version;
	efi_handle_t image_handle;
	efi_handle_t handle;
} efi_driver_binding_t;

struct handle_list {
	efi_handle_t *handles;
	efi_uintn_t count;
	int failed;
};

static void add_handle(struct handle_list *list, efi_handle_t handle)
{
	efi_handle_t *new;
	efi_uintn_t i;

	for (i = 0; i < list->count; i++)
		if (list->handles[i] == handle)
			return;
	new = efi_alloc((list->count + 1) * sizeof(*new));
	if (!new) {
		list->failed = 1;
		return;
	}
	if (list->handles) {
		memcpy(new, list->handles, list->count * sizeof(*new));
		efi_free(list->handles);
	}
	new[list->count++] = handle;
	list->handles = new;
}

static void free_handles(struct handle_list *list)
{
	if (list->handles)
		efi_free(list->handles);
}

static efi_driver_binding_t *binding_of(efi_handle_t handle)
{
	struct protocol *p = efi_valid_handle(handle) ?
			     find_protocol(handle, &guid_driver_binding) : NULL;

	return p ? p->interface : NULL;
}

/* Those the caller prefers, then the others from the highest version down */
static void list_drivers(struct handle_list *list, efi_handle_t *preferred)
{
	efi_driver_binding_t *b;
	struct efi_object *h, *best;
	uint32_t version;
	efi_uintn_t i;

	for (; preferred && *preferred; preferred++)
		if (binding_of(*preferred))
			add_handle(list, *preferred);
	do {
		best = NULL;
		version = 0;
		for (h = handles; h; h = h->next) {
			b = binding_of(h);
			if (!b || (best && b->version <= version))
				continue;
			for (i = 0; i < list->count; i++)
				if (list->handles[i] == h)
					break;
			if (i < list->count)
				continue;
			best = h;
			version = b->version;
		}
		if (best)
			add_handle(list, best);
	} while (best && !list->failed);
}

/* The handles that DRIVER has made for parts of the controller */
static void list_children(struct handle_list *list, efi_handle_t controller,
			  efi_handle_t driver)
{
	struct protocol *p;
	struct open_entry *o;

	for (p = controller->protocols; p; p = p->next)
		for (o = p->opens; o; o = o->next)
			if (o->info.attributes == EFI_OPEN_BY_CHILD_CONTROLLER &&
			    (!driver || o->info.agent_handle == driver))
				add_handle(list, o->info.controller_handle);
}

static efi_status_t EFIAPI efi_connect_controller(efi_handle_t controller,
						  efi_handle_t *drivers,
						  efi_device_path_t *remaining,
						  efi_bool_t recursive)
{
	struct handle_list list = { 0 }, children = { 0 };
	efi_status_t status = EFI_NOT_FOUND;
	efi_driver_binding_t *b;
	efi_uintn_t i;

	if (!efi_valid_handle(controller))
		return EFI_INVALID_PARAMETER;
	list_drivers(&list, drivers);
	/* A driver can add what one before it was missing, so start over */
	for (i = 0; !list.failed && i < list.count; i++) {
		b = binding_of(list.handles[i]);
		if (!b || b->supported(b, controller, remaining) != EFI_SUCCESS)
			continue;
		list.handles[i] = NULL;
		if (b->start(b, controller, remaining) == EFI_SUCCESS) {
			status = EFI_SUCCESS;
			i = -1;
		}
		if (!efi_valid_handle(controller))
			break;
	}
	if (remaining && remaining->type == EFI_DP_END)
		status = EFI_SUCCESS;
	if (recursive && efi_valid_handle(controller)) {
		list_children(&children, controller, NULL);
		for (i = 0; i < children.count; i++)
			efi_connect_controller(children.handles[i], NULL, NULL, 1);
	}
	if (list.failed || children.failed)
		status = EFI_OUT_OF_RESOURCES;
	free_handles(&list);
	free_handles(&children);
	return status;
}

/* Stop a driver for a controller, or only for one of its children */
static efi_status_t stop_driver(efi_handle_t controller, efi_handle_t driver,
				efi_handle_t child)
{
	efi_driver_binding_t *b = binding_of(driver);
	struct handle_list children = { 0 };
	efi_status_t status = EFI_SUCCESS;
	efi_uintn_t i, count;

	if (!b)
		return EFI_DEVICE_ERROR;
	list_children(&children, controller, driver);
	count = children.count;
	if (children.failed) {
		status = EFI_OUT_OF_RESOURCES;
	} else if (child) {
		for (i = 0; i < count && children.handles[i] != child; i++)
			;
		if (i == count)
			status = EFI_NOT_FOUND;
		else
			status = b->stop(b, controller, 1, &child);
	} else if (count) {
		status = b->stop(b, controller, count, children.handles);
	}
	free_handles(&children);
	if (status == EFI_SUCCESS && (!child || count == 1))
		status = b->stop(b, controller, 0, NULL);
	return status;
}

static efi_status_t EFIAPI efi_disconnect_controller(efi_handle_t controller,
						     efi_handle_t driver,
						     efi_handle_t child)
{
	struct handle_list drivers = { 0 };
	struct protocol *p;
	struct open_entry *o;
	efi_status_t status;
	efi_uintn_t i;
	int stopped = 0;

	if (!efi_valid_handle(controller) ||
	    (driver && !efi_valid_handle(driver)) ||
	    (child && !efi_valid_handle(child)))
		return EFI_INVALID_PARAMETER;
	for (p = controller->protocols; p; p = p->next)
		for (o = p->opens; o; o = o->next)
			if ((o->info.attributes & EFI_OPEN_BY_DRIVER) &&
			    o->info.controller_handle == controller &&
			    (!driver || o->info.agent_handle == driver))
				add_handle(&drivers, o->info.agent_handle);
	status = drivers.failed ? EFI_OUT_OF_RESOURCES : EFI_SUCCESS;
	for (i = 0; i < drivers.count && efi_valid_handle(controller); i++) {
		efi_status_t one = stop_driver(controller, drivers.handles[i],
					       child);

		if (one == EFI_SUCCESS)
			stopped = 1;
		else if (one != EFI_NOT_FOUND)
			status = EFI_DEVICE_ERROR;
	}
	free_handles(&drivers);
	return stopped ? EFI_SUCCESS : status;
}

/*
 * Everything else
 */
static efi_status_t EFIAPI efi_install_config_table(const efi_guid_t *guid,
						    void *table)
{
	efi_config_table_t *config_tables = efi_rt->config_tables;
	efi_uintn_t n = efi_st.number_of_table_entries;
	efi_uintn_t i;

	if (!guid)
		return EFI_INVALID_PARAMETER;
	for (i = 0; i < n; i++)
		if (efi_guid_equal(&config_tables[i].guid, guid))
			break;
	if (table) {
		if (i == EFI_MAX_CONFIG_TABLES)
			return EFI_OUT_OF_RESOURCES;
		config_tables[i].guid = *guid;
		config_tables[i].table = table;
		if (i == n)
			n++;
	} else {
		if (i == n)
			return EFI_NOT_FOUND;
		n--;
		memmove(&config_tables[i], &config_tables[i + 1],
			(n - i) * sizeof(config_tables[0]));
	}
	efi_st.number_of_table_entries = n;
	efi_update_crc(&efi_st.hdr);
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI efi_exit_boot_services(efi_handle_t handle,
						  efi_uintn_t key)
{
	struct efi_event *e;

	efi_measure_exit(EFI_EXIT_CALLED);
	if (key != efi_memory_map_key()) {
		efi_measure_exit(EFI_EXIT_FAILED);
		return EFI_INVALID_PARAMETER;
	}

	/* Timers stop first */
	for (e = events; e; e = e->next)
		e->timer = EFI_TIMER_CANCEL;
	signal_guid(&guid_before_exit_boot_services);
	dispatch();
	/* The handlers may have changed the memory map */
	if (key != efi_memory_map_key()) {
		efi_measure_exit(EFI_EXIT_FAILED);
		return EFI_INVALID_PARAMETER;
	}
	signal_guid(&guid_exit_boot_services);
	dispatch();
	efi_measure_exit(EFI_EXIT_DONE);
	efi_rt->lock_variables();
	efi_quiesce();
	arch_efi_wakeup(0);

	/* No calls into Forth from here on */
	efi_exited = 1;
	efi_rt->at_runtime = 1;
	efi_st.con_in_handle = NULL;
	efi_st.con_in = NULL;
	efi_st.con_out_handle = NULL;
	efi_st.con_out = NULL;
	efi_st.std_err_handle = NULL;
	efi_st.std_err = NULL;
	efi_st.boot_services = NULL;
	efi_update_crc(&efi_st.hdr);
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI efi_get_next_monotonic_count(uint64_t *count)
{
	static uint64_t counter;

	if (!count)
		return EFI_INVALID_PARAMETER;
	*count = ++counter;
	return EFI_SUCCESS;
}

/* No watchdog, a program that hangs is not reset */
static efi_status_t EFIAPI efi_set_watchdog_timer(efi_uintn_t timeout, uint64_t code,
						  efi_uintn_t size, efi_char16_t *data)
{
	return timeout ? EFI_UNSUPPORTED : EFI_SUCCESS;
}

static void EFIAPI efi_copy_mem(void *dst, const void *src, efi_uintn_t size)
{
	memmove(dst, src, size);
}

static void EFIAPI efi_set_mem(void *buf, efi_uintn_t size, uint8_t value)
{
	memset(buf, value, size);
}

efi_boot_services_t efi_bs = {
	.hdr = {
		.signature = EFI_BOOT_SERVICES_SIGNATURE,
		.revision = EFI_REVISION,
		.header_size = sizeof(efi_bs),
	},
	.raise_tpl = efi_raise_tpl,
	.restore_tpl = efi_restore_tpl,
	.allocate_pages = efi_allocate_pages,
	.free_pages = efi_free_pages,
	.get_memory_map = efi_get_memory_map,
	.allocate_pool = efi_allocate_pool,
	.free_pool = efi_free_pool,
	.create_event = efi_create_event,
	.set_timer = efi_set_timer,
	.wait_for_event = efi_wait_for_event,
	.signal_event = efi_signal_event,
	.close_event = efi_close_event,
	.check_event = efi_check_event,
	.install_protocol = efi_install_protocol,
	.reinstall_protocol = efi_reinstall_protocol,
	.uninstall_protocol = efi_uninstall_protocol,
	.handle_protocol = efi_handle_protocol,
	.register_protocol_notify = efi_register_protocol_notify,
	.locate_handle = efi_locate_handle,
	.locate_device_path = efi_locate_device_path,
	.install_config_table = efi_install_config_table,
	.load_image = efi_load_image,
	.start_image = efi_start_image,
	.exit = efi_exit,
	.unload_image = efi_unload_image,
	.exit_boot_services = efi_exit_boot_services,
	.get_next_monotonic_count = efi_get_next_monotonic_count,
	.stall = efi_stall,
	.set_watchdog_timer = efi_set_watchdog_timer,
	.connect_controller = efi_connect_controller,
	.disconnect_controller = efi_disconnect_controller,
	.open_protocol = efi_open_protocol,
	.close_protocol = efi_close_protocol,
	.open_protocol_information = efi_open_protocol_information,
	.protocols_per_handle = efi_protocols_per_handle,
	.locate_handle_buffer = efi_locate_handle_buffer,
	.locate_protocol = efi_locate_protocol,
	.install_multiple = efi_install_multiple,
	.uninstall_multiple = efi_uninstall_multiple,
	.calculate_crc32 = efi_calculate_crc32,
	.copy_mem = efi_copy_mem,
	.set_mem = efi_set_mem,
	.create_event_ex = efi_create_event_ex,
};

static void install_table(const efi_guid_t *guid, const void *table)
{
	if (table)
		efi_install_config_table(guid, (void *)table);
}

/* An operating system that gets both the ACPI tables and the device tree would
 * have to choose. It gets the device tree if there is no ACPI, or if it cannot
 * do without. */
void efi_use_dtb(int on)
{
	const struct efi_platform *p = &efi_rt->platform;
	const uint8_t *rsdp = p->acpi;
	/* Byte 15 is the revision */
	const efi_guid_t *guid = rsdp && rsdp[15] >= 2 ?
		&guid_acpi20 : &guid_acpi10;

	if (!p->dtb)
		on = 0;
	else if (!rsdp)
		on = 1;
	efi_install_config_table(guid, on ? NULL : (void *)rsdp);
	efi_install_config_table(&guid_dtb, on ? (void *)p->dtb : NULL);
}

void efi_boottime_init(void)
{
	const struct efi_platform *p = &efi_rt->platform;
	efi_runtime_services_t *rt = efi_st.runtime_services;

	efi_st.boot_services = &efi_bs;
	efi_update_crc(&efi_bs.hdr);
	efi_update_crc(&rt->hdr);
	efi_update_crc(&efi_st.hdr);

	efi_use_dtb(0);
	install_table(&guid_smbios, p->smbios);
	install_table(&guid_smbios3, p->smbios3);
}
