/* Internal monitor interfaces. See COPYING. */
#ifndef HYPE_INTERNAL_H
#define HYPE_INTERNAL_H
#include "domain.h"
#include "kernel/stack.h"
#include "kernel/kernel.h"
#include "libopenbios/bindings.h"
#include "libopenbios/sys_info.h"
#include "libc/string.h"
#include "libc/vsprintf.h"

const char *hype_create(ucell size, struct domain **result);
struct domain *hype_lookup(ucell id);
const char *do_link_network(struct domain *a, struct domain *b);
const char *do_serve_disk(struct domain *server, struct domain *client);
void hype_start(struct domain *d);
void hype_stop(struct domain *d);
void hype_cold_reset(struct domain *d);
void hype_destroy(struct domain *d);
const char *hype_step(struct domain *d);
extern struct domain domains[DOMAINS];
extern const struct hype_backend *backend;
extern uintptr_t pool, limit;
extern int in_run;
ucell hype_manage(struct domain *caller);
uint8_t *hype_allocate(unsigned long size);
void reserve_pool(void);
void hype_background(struct domain *foreground);
void hype_idle(void);
const char *do_link_domains(struct domain *a, struct domain *b);
void link_domains(void);
void hype_disconnect(struct domain *d);
void unlink_domain(void);
void channel_call(struct domain *d);
#define HYPE_SERVICE_SIZE 0x1000000
#define SERVICE_BUFFER 0x100000
const char *hype_pin_service(void);
const char *hype_service_run(struct domain *d, uint64_t offset, uint32_t length,
			     int write);
void hype_revoke_page(struct hype_pages *p, uint8_t *empty);
#endif
