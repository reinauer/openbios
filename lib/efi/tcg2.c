/*
 * TPM 2.0 for UEFI programs, and measurements of what is started
 *
 * Written from the TCG EFI Protocol Specification and the TCG PC Client
 * Platform Firmware Profile.
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libc/string.h"
#include "libopenbios/bindings.h"
#include "libopenbios/sha512.h"
#include "libopenbios/wifi.h"
#include "efi.h"

#define ALG_SHA1	0x0004
#define ALG_SHA256	0x000b
#define ALG_SHA384	0x000c
#define ALG_SHA512	0x000d

#define TPM_SESSIONS	0x8002
#define TPM_NO_SESSIONS	0x8001
#define TPM_GET_CAPABILITY	0x17a
#define TPM_PCR_EXTEND		0x182
#define TPM_CAP_PCRS		5
#define TPM_CAP_PROPERTIES	6
#define TPM_PT_MANUFACTURER	0x105
#define TPM_PASSWORD		0x40000009

#define MAX_COMMAND	4096
#define MAX_PCR		23
#define PCR_SECURE_BOOT	7

/* Events */
#define EV_NO_ACTION		3
#define EV_SEPARATOR		4
#define EV_EFI_VARIABLE_DRIVER_CONFIG	0x80000001
#define EV_EFI_BOOT_APPLICATION	0x80000003
#define EV_EFI_BOOT_DRIVER	0x80000004
#define EV_EFI_RUNTIME_DRIVER	0x80000005
#define EV_EFI_ACTION		0x80000007
#define EV_EFI_VARIABLE_AUTHORITY	0x800000e0

#define LOG_FORMAT_TCG2		2
#define LOG_SIZE		0x10000
#define FINAL_SIZE		0x4000

#define FLAG_EXTEND_ONLY	1
#define FLAG_PE_COFF		0x10

struct capability {
	uint8_t size;
	uint8_t structure_version[2];
	uint8_t protocol_version[2];
	uint32_t hash_algorithms;
	uint32_t log_formats;
	uint8_t present;
	uint16_t max_command;
	uint16_t max_response;
	uint32_t manufacturer;
	/* Since version 1.1 */
	uint32_t n_banks;
	uint32_t active_banks;
};

#define CAPABILITY_SIZE_1_0	__builtin_offsetof(struct capability, n_banks)

struct tcg2_event {
	uint32_t size;
	uint32_t header_size;
	uint16_t header_version;
	uint32_t pcr;
	uint32_t type;
	uint8_t data[];
} __attribute__((packed));

/* What happens after a program has asked for the log. The OS finds it in a
 * configuration table. */
struct final_events {
	uint64_t version;
	uint64_t count;
	uint8_t events[];
};

struct tcg2 {
	efi_status_t (EFIAPI *get_capability)(struct tcg2 *, struct capability *);
	efi_status_t (EFIAPI *get_event_log)(struct tcg2 *, uint32_t, uint64_t *,
					     uint64_t *, efi_bool_t *);
	efi_status_t (EFIAPI *hash_log_extend)(struct tcg2 *, uint64_t, uint64_t,
					       uint64_t, struct tcg2_event *);
	efi_status_t (EFIAPI *submit)(struct tcg2 *, uint32_t, uint8_t *,
				      uint32_t, uint8_t *);
	efi_status_t (EFIAPI *get_banks)(struct tcg2 *, uint32_t *);
	efi_status_t (EFIAPI *set_banks)(struct tcg2 *, uint32_t);
	efi_status_t (EFIAPI *get_set_banks_result)(struct tcg2 *, uint32_t *,
						    uint32_t *);
};

static const efi_guid_t guid_tcg2 =
	{ 0x607f766c, 0x7455, 0x42be,
	  { 0x93, 0x0b, 0xe4, 0xd7, 0x6d, 0xb2, 0x72, 0x0f } };
static const efi_guid_t guid_final_events =
	{ 0x1e2ed096, 0x30e2, 0x4254,
	  { 0xbd, 0x89, 0x86, 0x3b, 0xbe, 0xf8, 0x23, 0x25 } };

/* The bit of an algorithm in a mask is its index here */
static const struct {
	uint16_t id;
	uint8_t size;
} algs[] = {
	{ ALG_SHA1, SHA1_SIZE },
	{ ALG_SHA256, SHA256_SIZE },
	{ ALG_SHA384, SHA384_SIZE },
	{ ALG_SHA512, SHA512_SIZE },
};

#define N_ALGS	(sizeof(algs) / sizeof(algs[0]))

struct hashes {
	struct hash small[2];
	struct sha512 large[2];
	uint8_t digest[N_ALGS][SHA512_SIZE];
};

static int present;
static uint32_t supported, active;	/* banks */
static uint32_t log_algs;		/* that the header of the log has */
static uint32_t manufacturer;
static uint8_t *event_log;
static uint32_t log_len, log_last;
static int log_full, log_asked;
static int separated;			/* the firmware is done */
static struct final_events *final;
static uint32_t final_len;
static uint8_t answer[MAX_COMMAND];

static uint8_t *put16(uint8_t *p, uint16_t x)
{
	*p++ = x >> 8;
	*p++ = x;
	return p;
}

static uint8_t *put32(uint8_t *p, uint32_t x)
{
	return put16(put16(p, x >> 16), x);
}

static uint32_t get16(const uint8_t *p)
{
	return p[0] << 8 | p[1];
}

static uint32_t get32(const uint8_t *p)
{
	return get16(p) << 16 | get16(p + 2);
}

/* Fields of the log have the byte order of the processor and no alignment */
static uint8_t *add(uint8_t *p, const void *data, uint32_t len)
{
	memcpy(p, data, len);
	return p + len;
}

static uint8_t *add32(uint8_t *p, uint32_t x)
{
	return add(p, &x, 4);
}

static uint32_t log32(uint32_t pos)
{
	uint32_t x;

	memcpy(&x, event_log + pos, 4);
	return x;
}

static uint32_t log16(uint32_t pos)
{
	uint16_t x;

	memcpy(&x, event_log + pos, 2);
	return x;
}

/* Returns the length of the answer, or 0 if the TPM has not done it */
static uint32_t command(uint8_t *cmd, const uint8_t *end)
{
	uint32_t len;

	put32(cmd + 2, end - cmd);
	len = efi_tpm_command(cmd, end - cmd, answer, sizeof(answer));
	return len < 10 || get32(answer + 6) ? 0 : len;
}

static uint32_t capability(uint32_t what, uint32_t first)
{
	uint8_t cmd[22], *p;

	p = put16(cmd, TPM_NO_SESSIONS);
	p = put32(p + 4, TPM_GET_CAPABILITY);
	p = put32(p, what);
	p = put32(p, first);
	return command(cmd, put32(p, 1));
}

static int alg_index(uint16_t id)
{
	unsigned int i;

	for (i = 0; i < N_ALGS; i++)
		if (algs[i].id == id)
			return i;
	return -1;
}

static int find_banks(void)
{
	uint32_t len = capability(TPM_CAP_PCRS, 0), pos = 19, n, used;
	int i, alg;

	if (len < pos)
		return 0;
	for (n = get32(answer + 15); n && pos + 3 <= len; n--) {
		alg = alg_index(get16(answer + pos));
		used = 0;
		for (i = 0; i < answer[pos + 2] && pos + 3 + i < len; i++)
			used |= answer[pos + 3 + i];
		pos += 3 + answer[pos + 2];
		if (alg < 0) {
			if (used)
				printk("TPM: unknown algorithm in use\n");
			continue;
		}
		supported |= 1 << alg;
		if (used)
			active |= 1 << alg;
	}
	return active != 0;
}

static void hashes_init(struct hashes *h)
{
	hash_init(&h->small[0], &hash_sha1);
	hash_init(&h->small[1], &hash_sha256);
	sha512_init(&h->large[0], SHA384_SIZE);
	sha512_init(&h->large[1], SHA512_SIZE);
}

static void hashes_update(void *context, const void *data, efi_uintn_t len)
{
	struct hashes *h = context;

	if (active & 1)
		hash_update(&h->small[0], data, len);
	if (active & 2)
		hash_update(&h->small[1], data, len);
	if (active & 4)
		sha512_update(&h->large[0], data, len);
	if (active & 8)
		sha512_update(&h->large[1], data, len);
}

static void hashes_final(struct hashes *h)
{
	hash_final(&h->small[0], h->digest[0]);
	hash_final(&h->small[1], h->digest[1]);
	sha512_final(&h->large[0], h->digest[2]);
	sha512_final(&h->large[1], h->digest[3]);
}

static efi_status_t extend(uint32_t pcr, const struct hashes *h)
{
	uint8_t cmd[31 + N_ALGS * (2 + SHA512_SIZE)], *p, *count;
	unsigned int i, n = 0;

	p = put16(cmd, TPM_SESSIONS);
	p = put32(p + 4, TPM_PCR_EXTEND);
	p = put32(p, pcr);
	p = put32(p, 9);		/* no password */
	p = put32(p, TPM_PASSWORD);
	p = put16(p, 0);
	*p++ = 0;
	count = p = put16(p, 0);
	p += 4;
	for (i = 0; i < N_ALGS; i++) {
		if (!(active & 1 << i))
			continue;
		p = add(put16(p, algs[i].id), h->digest[i], algs[i].size);
		n++;
	}
	put32(count, n);
	return command(cmd, p) ? EFI_SUCCESS : EFI_DEVICE_ERROR;
}

/* Only the algorithms that the header has can be in the log */
static uint32_t record_size(uint32_t len)
{
	uint32_t size = 16 + len;
	unsigned int i;

	for (i = 0; i < N_ALGS; i++)
		if (active & log_algs & 1 << i)
			size += 2 + algs[i].size;
	return size;
}

static uint8_t *add_record(uint8_t *p, uint32_t pcr, uint32_t type,
			   const struct hashes *h, const void *data, uint32_t len)
{
	uint8_t *count;
	unsigned int i, n = 0;

	p = add32(p, pcr);
	count = p = add32(p, type);
	p += 4;
	for (i = 0; i < N_ALGS; i++) {
		if (!(active & log_algs & 1 << i))
			continue;
		p = add(p, &algs[i].id, 2);
		p = add(p, h->digest[i], algs[i].size);
		n++;
	}
	add32(count, n);
	return add(add32(p, len), data, len);
}

static efi_status_t log_event(uint32_t pcr, uint32_t type,
			      const struct hashes *h, const void *data,
			      uint32_t len)
{
	efi_status_t status = EFI_SUCCESS;
	uint32_t size;

	if (len > LOG_SIZE)
		return EFI_VOLUME_FULL;
	size = record_size(len);
	if (log_full || size > LOG_SIZE - log_len) {
		log_full = 1;
		status = EFI_VOLUME_FULL;
	} else {
		log_last = log_len;
		add_record(event_log + log_len, pcr, type, h, data, len);
		log_len += size;
	}
	if (log_asked) {
		if (size > FINAL_SIZE - final_len)
			return EFI_VOLUME_FULL;
		add_record((uint8_t *)final + final_len, pcr, type, h, data, len);
		final_len += size;
		final->count++;
	}
	return status;
}

static void measure(uint32_t pcr, uint32_t type, const void *data, uint32_t len)
{
	struct hashes h;

	hashes_init(&h);
	hashes_update(&h, data, len);
	hashes_final(&h);
	if (extend(pcr, &h) == EFI_SUCCESS)
		log_event(pcr, type, &h, data, len);
}

static void measure_action(uint32_t pcr, const char *text)
{
	measure(pcr, EV_EFI_ACTION, text, strlen(text));
}

static void measure_variable(uint32_t type, const efi_guid_t *vendor,
			     const efi_char16_t *name, const void *data,
			     uint32_t len)
{
	uint64_t chars = 0, size = len;
	uint8_t *event, *p;

	while (name[chars])
		chars++;
	event = p = efi_alloc(sizeof(*vendor) + 16 + 2 * chars + len);
	if (!event)
		return;
	p = add(p, vendor, sizeof(*vendor));
	p = add(p, &chars, 8);
	p = add(p, &size, 8);
	p = add(p, name, 2 * chars);
	p = add(p, data, len);
	measure(PCR_SECURE_BOOT, type, event, p - event);
	efi_free(event);
}

static void measure_config(const efi_guid_t *vendor, const efi_char16_t *name,
			   const void *data, uint32_t len)
{
	measure_variable(EV_EFI_VARIABLE_DRIVER_CONFIG, vendor, name, data, len);
}

/* After this, the registers belong to what is started */
static void end_firmware(void)
{
	static const uint8_t zero[4];
	int pcr;

	if (separated)
		return;
	separated = 1;
	efi_secure_state(measure_config);
	measure_action(4, "Calling EFI Application from Boot Option");
	for (pcr = 0; pcr < 8; pcr++)
		measure(pcr, EV_SEPARATOR, zero, sizeof(zero));
}

/* Each one counts only once */
void efi_measure_authority(const efi_guid_t *vendor, const efi_char16_t *name,
			   const void *data, uint32_t len)
{
	static uint8_t seen[16][SHA256_SIZE];
	static unsigned int n_seen;
	uint8_t digest[SHA256_SIZE];
	struct hash h;
	unsigned int i;

	if (!present)
		return;
	end_firmware();
	hash_init(&h, &hash_sha256);
	hash_update(&h, data, len);
	hash_final(&h, digest);
	for (i = 0; i < n_seen; i++)
		if (!memcmp(seen[i], digest, sizeof(digest)))
			return;
	if (n_seen < sizeof(seen) / sizeof(seen[0]))
		memcpy(seen[n_seen++], digest, sizeof(digest));
	measure_variable(EV_EFI_VARIABLE_AUTHORITY, vendor, name, data, len);
}

void efi_measure_image(const void *file, efi_uintn_t size,
		       const efi_loaded_image_t *image, uint64_t link_base,
		       uint32_t subsystem, const efi_device_path_t *path)
{
	uint32_t type, len = path ? efi_device_path_size(path) + sizeof(*path) : 0;
	uint32_t pcr;
	uint64_t *info;
	struct hashes h;

	if (!present)
		return;
	end_firmware();
	type = subsystem == EFI_SUBSYSTEM_APPLICATION ? EV_EFI_BOOT_APPLICATION :
	       subsystem == EFI_SUBSYSTEM_BOOT_DRIVER ? EV_EFI_BOOT_DRIVER :
	       EV_EFI_RUNTIME_DRIVER;
	pcr = type == EV_EFI_BOOT_APPLICATION ? 4 : 2;

	hashes_init(&h);
	if (efi_hash_image(file, size, hashes_update, &h)) {
		/* Something strange must not go unnoticed */
		hashes_init(&h);
		hashes_update(&h, file, size);
	}
	hashes_final(&h);
	if (extend(pcr, &h) != EFI_SUCCESS)
		return;
	info = efi_alloc(4 * sizeof(*info) + len);
	if (!info)
		return;
	info[0] = (uintptr_t)image->image_base;
	info[1] = image->image_size;
	info[2] = link_base;
	info[3] = len;
	memcpy(info + 4, path, len);
	log_event(pcr, type, &h, info, 4 * sizeof(*info) + len);
	efi_free(info);
}

void efi_measure_exit(int step)
{
	static const char *const text[] = {
		[EFI_EXIT_CALLED] = "Exit Boot Services Invocation",
		[EFI_EXIT_FAILED] = "Exit Boot Services Returned with Failure",
		[EFI_EXIT_DONE] = "Exit Boot Services Returned with Success",
	};

	if (present)
		measure_action(5, text[step]);
}

/*
 * The protocol
 */
static efi_status_t EFIAPI get_capability(struct tcg2 *this,
					  struct capability *cap)
{
	struct capability c;
	unsigned int i;
	uint8_t size;

	if (!this || !cap)
		return EFI_INVALID_PARAMETER;
	size = cap->size;
	memset(&c, 0, sizeof(c));
	c.size = sizeof(c);
	c.structure_version[0] = c.structure_version[1] = 1;
	c.protocol_version[0] = c.protocol_version[1] = 1;
	c.hash_algorithms = supported;
	c.log_formats = LOG_FORMAT_TCG2;
	c.present = 1;
	c.max_command = c.max_response = MAX_COMMAND;
	c.manufacturer = manufacturer;
	for (i = 0; i < N_ALGS; i++)
		c.n_banks += supported >> i & 1;
	c.active_banks = active;
	if (size >= sizeof(c)) {
		*cap = c;
		return EFI_SUCCESS;
	}
	if (size == CAPABILITY_SIZE_1_0) {
		c.size = size;
		c.structure_version[1] = c.protocol_version[1] = 0;
		memcpy(cap, &c, size);
		return EFI_SUCCESS;
	}
	cap->size = sizeof(c);
	return EFI_BUFFER_TOO_SMALL;
}

static efi_status_t EFIAPI get_event_log(struct tcg2 *this, uint32_t format,
					 uint64_t *start, uint64_t *last,
					 efi_bool_t *truncated)
{
	if (!this || !start || !last || !truncated || format != LOG_FORMAT_TCG2)
		return EFI_INVALID_PARAMETER;
	*start = (uintptr_t)event_log;
	*last = (uintptr_t)event_log + log_last;
	*truncated = log_full;
	log_asked = 1;
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI hash_log_extend(struct tcg2 *this, uint64_t flags,
					   uint64_t data, uint64_t len,
					   struct tcg2_event *event)
{
	const uint32_t head = __builtin_offsetof(struct tcg2_event, data);
	struct hashes h;
	efi_status_t status;

	if (!this || !event || (!data && len))
		return EFI_INVALID_PARAMETER;
	if (event->size < head || event->header_size != head - 4 ||
	    event->header_version != 1 || event->pcr > MAX_PCR)
		return EFI_INVALID_PARAMETER;

	hashes_init(&h);
	if (flags & FLAG_PE_COFF) {
		if (efi_hash_image((void *)(uintptr_t)data, len, hashes_update, &h))
			return EFI_UNSUPPORTED;
	} else {
		hashes_update(&h, (void *)(uintptr_t)data, len);
	}
	hashes_final(&h);
	status = extend(event->pcr, &h);
	if (status != EFI_SUCCESS || flags & FLAG_EXTEND_ONLY)
		return status;
	return log_event(event->pcr, event->type, &h, event->data,
			 event->size - head);
}

static efi_status_t EFIAPI submit(struct tcg2 *this, uint32_t in_len,
				  uint8_t *in, uint32_t out_len, uint8_t *out)
{
	uint32_t len;

	if (!this || !in_len || !in || !out_len || !out)
		return EFI_INVALID_PARAMETER;
	if (in_len > MAX_COMMAND)
		return EFI_INVALID_PARAMETER;
	len = efi_tpm_command(in, in_len, answer, sizeof(answer));
	if (!len)
		return EFI_DEVICE_ERROR;
	if (len > out_len)
		return EFI_BUFFER_TOO_SMALL;
	memcpy(out, answer, len);
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI get_banks(struct tcg2 *this, uint32_t *banks)
{
	if (!this || !banks)
		return EFI_INVALID_PARAMETER;
	*banks = active;
	return EFI_SUCCESS;
}

/* The registers cannot be changed to other algorithms */
static efi_status_t EFIAPI set_banks(struct tcg2 *this, uint32_t banks)
{
	if (!this || !banks || banks & ~supported)
		return EFI_INVALID_PARAMETER;
	return banks == active ? EFI_SUCCESS : EFI_UNSUPPORTED;
}

static efi_status_t EFIAPI get_set_banks_result(struct tcg2 *this,
						uint32_t *was_set,
						uint32_t *response)
{
	if (!this || !was_set || !response)
		return EFI_INVALID_PARAMETER;
	*was_set = 0;
	*response = 0;
	return EFI_SUCCESS;
}

static struct tcg2 tcg2 = {
	.get_capability = get_capability,
	.get_event_log = get_event_log,
	.hash_log_extend = hash_log_extend,
	.submit = submit,
	.get_banks = get_banks,
	.set_banks = set_banks,
	.get_set_banks_result = get_set_banks_result,
};

/*
 * The log of the firmware before us
 */

/* Returns the size of the record at pos, or 0 at the end */
static uint32_t old_record(uint32_t pos, uint32_t max)
{
	uint32_t p = pos + 12, n, len;
	int alg;

	if (p > max)
		return 0;
	n = log32(pos + 8);
	if (!n || n > N_ALGS)
		return 0;
	while (n--) {
		if (p + 2 > max)
			return 0;
		alg = alg_index(log16(p));
		if (alg < 0 || !(log_algs & 1 << alg))
			return 0;
		p += 2 + algs[alg].size;
	}
	if (p + 4 > max)
		return 0;
	len = log32(p);
	p += 4;
	return len > max || p + len > max ? 0 : p + len - pos;
}

static int take_old_log(void)
{
	uint32_t len, n, size, i;
	const void *old = efi_tpm_log(&len);
	int alg;

	if (!old || len < 65)
		return 0;
	if (len > LOG_SIZE)
		len = LOG_SIZE;
	memcpy(event_log, old, len);
	size = log32(28);
	n = log32(56);
	if (log32(4) != EV_NO_ACTION ||
	    memcmp(event_log + 32, "Spec ID Event03", 16) ||
	    size > len - 32 || !n || n > 8 || 60 + 4 * n > 32 + size) {
		memset(event_log, 0, len);
		return 0;
	}
	for (i = 0; i < n; i++) {
		alg = alg_index(log16(60 + 4 * i));
		if (alg >= 0)
			log_algs |= 1 << alg;
	}
	log_len = 32 + size;
	while ((size = old_record(log_len, len))) {
		if (log32(log_len + 4) == EV_SEPARATOR)
			separated = 1;
		log_last = log_len;
		log_len += size;
	}
	memset(event_log + log_len, 0, LOG_SIZE - log_len);
	return 1;
}

static void new_log(void)
{
	/* A PC, version 2.0 errata 0, pointers of 64 bits */
	static const uint8_t version[] = { 0, 0, 0, 0, 0, 2, 0, 2 };
	uint8_t *p = event_log + 60;
	unsigned int i, n = 0;
	uint16_t size;

	log_algs = active;
	for (i = 0; i < N_ALGS; i++) {
		if (!(active & 1 << i))
			continue;
		size = algs[i].size;
		p = add(add(p, &algs[i].id, 2), &size, 2);
		n++;
	}
	*p++ = 0;			/* no information of the maker */
	log_len = p - event_log;
	add32(event_log + 4, EV_NO_ACTION);
	add32(event_log + 28, log_len - 32);
	add(add(event_log + 32, "Spec ID Event03", 16), version, 8);
	add32(event_log + 56, n);
}

void efi_tcg2_init(void)
{
	efi_handle_t handle = NULL;
	uint64_t memory;

	if (!efi_tpm_there())
		return;
	if (!capability(TPM_CAP_PROPERTIES, TPM_PT_MANUFACTURER)) {
		printk("The TPM does not answer, nothing is measured\n");
		return;
	}
	manufacturer = get32(answer + 23);
	if (!find_banks())
		return;
	/* Both logs have to stay when the OS runs */
	if (efi_allocate_pages(EFI_ALLOCATE_ANY_PAGES, EFI_ACPI_MEMORY_NVS,
			       EFI_PAGES(LOG_SIZE), &memory) != EFI_SUCCESS)
		return;
	event_log = (uint8_t *)(uintptr_t)memory;
	memset(event_log, 0, LOG_SIZE);
	if (efi_allocate_pages(EFI_ALLOCATE_ANY_PAGES, EFI_ACPI_MEMORY_NVS,
			       EFI_PAGES(FINAL_SIZE), &memory) != EFI_SUCCESS)
		return;
	final = (struct final_events *)(uintptr_t)memory;
	memset(final, 0, FINAL_SIZE);
	final->version = 1;
	final_len = sizeof(*final);

	if (!take_old_log())
		new_log();
	if (efi_bs.install_multiple(&handle, &guid_tcg2, &tcg2, NULL) != EFI_SUCCESS)
		return;
	efi_bs.install_config_table(&guid_final_events, final);
	efi_set_tpm_log(event_log, LOG_SIZE);
	present = 1;
}
