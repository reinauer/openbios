/*
 * Secure Boot: the lists of keys, and which programs may start
 *
 * Written from the UEFI specification and the TCG PC Client Platform Firmware
 * Profile.
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 *
 * There are four lists. PK has the key of the owner of the machine. It signs
 * changes of KEK, whose keys sign changes of db and dbx. Programs start if db
 * has their signer or their digest, and dbx does not. Without PK the machine
 * is in setup mode: lists can be changed without a signature, and every
 * program starts.
 *
 * If the lists cannot be read, nobody knows if there is a PK. Then no program
 * starts, unless the user of the machine turns Secure Boot off.
 */

#include "config.h"
#include "libc/string.h"
#include "libopenbios/bindings.h"
#include "libopenbios/pkcs7.h"
#include "efi.h"

#define ATTR_NV		0x01
#define ATTR_BOOT	0x02
#define ATTR_RUNTIME	0x04
#define ATTR_AUTH	0x20
#define ATTR_APPEND	0x40
#define ATTR_LIST	(ATTR_NV | ATTR_BOOT | ATTR_RUNTIME | ATTR_AUTH)
#define ATTR_STATE	(ATTR_BOOT | ATTR_RUNTIME)

#define MAX_LIST	0x10000
#define MAX_ANCHORS	64

#define CERT_REVISION	0x0200
#define CERT_PKCS	0x0002		/* of a program */
#define CERT_GUID	0x0ef1		/* of a variable */

struct win_cert {
	uint32_t len;			/* with this header */
	uint16_t revision;
	uint16_t type;
};

/* In front of the data for a signed variable */
struct auth_header {
	efi_time_t time;
	struct win_cert cert;
	efi_guid_t type;
};

struct sig_list {
	efi_guid_t type;
	uint32_t list_size;
	uint32_t header_size;
	uint32_t entry_size;
};

#define OWNER_SIZE	sizeof(efi_guid_t)	/* before each entry */

#define GUID(name, a, b, c, ...) \
	static const efi_guid_t name = { a, b, c, { __VA_ARGS__ } }

GUID(guid_global, 0x8be4df61, 0x93ca, 0x11d2,
     0xaa, 0x0d, 0x00, 0xe0, 0x98, 0x03, 0x2b, 0x8c);
GUID(guid_security, 0xd719b2cb, 0x3d3a, 0x4596,
     0xa3, 0xbc, 0xda, 0xd0, 0x0e, 0x67, 0x65, 0x6f);
GUID(guid_pkcs7, 0x4aafd29d, 0x68df, 0x49ee,
     0x8a, 0xa9, 0x34, 0x7d, 0x37, 0x56, 0x65, 0xa7);
GUID(guid_x509, 0xa5c059a1, 0x94e4, 0x4aa7,
     0x87, 0xb5, 0xab, 0x15, 0x5c, 0x2b, 0xf0, 0x72);
GUID(guid_sha256, 0xc1c41626, 0x504c, 0x4092,
     0xac, 0xa9, 0x41, 0xf9, 0x36, 0x93, 0x43, 0x28);
GUID(guid_sha384, 0xff3e5307, 0x9fd0, 0x48c9,
     0x85, 0xf1, 0x8a, 0xd5, 0x6c, 0x70, 0x1e, 0x01);
GUID(guid_sha512, 0x093e0fae, 0xa6c4, 0x4f50,
     0x9f, 0x1b, 0xd4, 0x1e, 0x2b, 0x89, 0xc1, 0x9a);
GUID(guid_x509_sha256, 0x3bd2a492, 0x96c0, 0x4079,
     0xb4, 0x20, 0xfc, 0xf9, 0x8e, 0xf1, 0x03, 0xed);
GUID(guid_x509_sha384, 0x7076876e, 0x80c2, 0x4ee6,
     0xaa, 0xd2, 0x28, 0xb3, 0x49, 0xa6, 0x86, 0x5b);
GUID(guid_x509_sha512, 0x446dbf63, 0x2502, 0x4cda,
     0xbc, 0xfa, 0x24, 0x65, 0xd2, 0xb0, 0xfe, 0x9d);

static const efi_guid_t guid_openbios = EFI_GUID_OPENBIOS;

enum { PK, KEK, DB, DBX, N_LISTS };

static const struct {
	const efi_char16_t *name;
	const efi_guid_t *vendor;
} lists[N_LISTS] = {
	{ u"PK", &guid_global },		/* in the order of enum */
	{ u"KEK", &guid_global },
	{ u"db", &guid_security },
	{ u"dbx", &guid_security },
};

static int armed;			/* has a program been started? */
static int enforced;			/* until the next reset */

static int same_name(const efi_char16_t *a, const efi_char16_t *b)
{
	while (*a && *a == *b)
		a++, b++;
	return *a == *b;
}

static uint32_t name_length(const efi_char16_t *name)
{
	uint32_t n = 0;

	while (name[n])
		n++;
	return n;
}

/* Make a copy, which is empty if there is no such list. Returns nonzero if
 * that does not work. */
static int read_list(int which, struct blob *b)
{
	efi_runtime_services_t *rt = efi_st.runtime_services;
	efi_uintn_t size = 0;
	uint8_t *p;

	b->p = NULL;
	b->len = 0;
	if (rt->get_variable(lists[which].name, lists[which].vendor, NULL, &size,
			     NULL) != EFI_BUFFER_TOO_SMALL)
		return 0;
	p = efi_alloc(size);
	if (!p)
		return -1;
	if (rt->get_variable(lists[which].name, lists[which].vendor, NULL,
			     &size, p) != EFI_SUCCESS) {
		efi_free(p);
		return -1;
	}
	b->p = p;
	b->len = size;
	return 0;
}

static void free_list(struct blob b)
{
	if (b.p)
		efi_free((void *)b.p);
}

/*
 * Entries of a list
 */
struct entry {
	struct blob rest;		/* what comes after this list */
	struct sig_list head;
	const uint8_t *next;
	uint32_t left;			/* entries in this list */
	struct blob raw;		/* with the owner */
	struct blob data;
};

static void first_entry(struct entry *e, struct blob list)
{
	memset(e, 0, sizeof(*e));
	e->rest = list;
}

/* Returns 1 with the next entry, 0 at the end, and -1 if the data is wrong */
static int next_entry(struct entry *e)
{
	uint32_t size;

	while (!e->left) {
		if (!e->rest.len)
			return 0;
		if (e->rest.len < sizeof(e->head))
			return -1;
		memcpy(&e->head, e->rest.p, sizeof(e->head));
		if (e->head.list_size < sizeof(e->head) ||
		    e->head.list_size > e->rest.len ||
		    e->head.header_size > e->head.list_size - sizeof(e->head) ||
		    e->head.entry_size <= OWNER_SIZE)
			return -1;
		size = e->head.list_size - sizeof(e->head) - e->head.header_size;
		if (size % e->head.entry_size)
			return -1;
		e->left = size / e->head.entry_size;
		e->next = e->rest.p + sizeof(e->head) + e->head.header_size;
		e->rest.p += e->head.list_size;
		e->rest.len -= e->head.list_size;
	}
	e->raw.p = e->next;
	e->raw.len = e->head.entry_size;
	e->data.p = e->raw.p + OWNER_SIZE;
	e->data.len = e->raw.len - OWNER_SIZE;
	e->next += e->head.entry_size;
	e->left--;
	return 1;
}

/* Returns the number of entries, or -1. The lists for changes have only
 * certificates that we can use. */
static int count_entries(struct blob list, int only_certs)
{
	struct entry e;
	int n = 0, result;

	first_entry(&e, list);
	while ((result = next_entry(&e)) > 0) {
		struct cert c;

		if (only_certs && (!efi_guid_equal(&e.head.type, &guid_x509) ||
				   cert_parse(&c, e.data)))
			return -1;
		n++;
	}
	return result ? result : n;
}

/* Entries for certificates have a time after the digest */
static int in_list(struct blob list, const efi_guid_t *type, struct blob data,
		   struct entry *found)
{
	struct entry e;

	first_entry(&e, list);
	while (next_entry(&e) > 0)
		if (efi_guid_equal(&e.head.type, type) &&
		    e.data.len >= data.len && !memcmp(e.data.p, data.p, data.len)) {
			if (found)
				*found = e;
			return 1;
		}
	return 0;
}

/* Returns the number of certificates, or -1 if there are too many */
static int get_certs(struct blob list, struct blob *certs, int n)
{
	struct entry e;

	first_entry(&e, list);
	while (next_entry(&e) > 0) {
		if (!efi_guid_equal(&e.head.type, &guid_x509))
			continue;
		if (n == MAX_ANCHORS)
			return -1;
		certs[n++] = e.data;
	}
	return n;
}

/*
 * Changes of the lists
 */
static void set_state(const efi_char16_t *name, uint8_t value)
{
	efi_rt->store_variable(name, &guid_global, ATTR_STATE, 1, &value);
}

static int setup_mode(void)
{
	struct blob pk;
	int empty = !read_list(PK, &pk) && !pk.len && !efi_rt->variables_lost;

	free_list(pk);
	return empty;
}

/* It starts with the first key, but does not end before a reset. Before the
 * first program starts, the setting can still change. */
static void update_state(void)
{
	int setup = setup_mode();

	if (armed && !setup && efi_secure_wanted())
		enforced = 1;
	set_state(u"SetupMode", setup);
	set_state(u"SecureBoot", enforced);
}

static int time_later(const efi_time_t *a, const efi_time_t *b)
{
	const int x[] = { a->year - b->year, a->month - b->month,
			  a->day - b->day, a->hour - b->hour,
			  a->minute - b->minute, a->second - b->second };
	unsigned int i;

	for (i = 0; i < sizeof(x) / sizeof(x[0]); i++)
		if (x[i])
			return x[i] > 0;
	return 0;
}

/* The signature covers the name without its end, the vendor, the attributes,
 * the time, and the new data */
static int change_signed(int which, uint32_t attributes,
			 const struct auth_header *h, struct blob signature,
			 struct blob data, const struct blob *anchors,
			 int n_anchors)
{
	static struct signed_data s;
	uint32_t name = name_length(lists[which].name) * sizeof(efi_char16_t);
	struct blob content;
	uint8_t *buf, *p;
	int ok;

	content.len = name + sizeof(efi_guid_t) + 4 + sizeof(h->time) + data.len;
	buf = p = efi_alloc(content.len);
	if (!buf)
		return 0;
	memcpy(p, lists[which].name, name);
	p += name;
	memcpy(p, lists[which].vendor, sizeof(efi_guid_t));
	p += sizeof(efi_guid_t);
	memcpy(p, &attributes, 4);
	p += 4;
	memcpy(p, &h->time, sizeof(h->time));
	p += sizeof(h->time);
	memcpy(p, data.p, data.len);
	content.p = buf;
	ok = !signed_data_parse(&s, signature) &&
	     signed_data_check(&s, &content) &&
	     signed_data_chain(&s, anchors, n_anchors) == 1;
	efi_free(buf);
	return ok;
}

static int change_allowed(int which, uint32_t attributes,
			  const struct auth_header *h, struct blob signature,
			  struct blob data)
{
	static struct blob anchors[MAX_ANCHORS];
	struct blob pk, kek = { NULL, 0 };
	int n, ok;

	if (read_list(PK, &pk))
		return 0;
	if (!pk.len) {
		if (efi_rt->variables_lost)
			return 0;
		/* The owner has to have the key for the certificate */
		if (which != PK || !data.len)
			return 1;
		n = get_certs(data, anchors, 0);
	} else {
		n = get_certs(pk, anchors, 0);
		if (which == DB || which == DBX) {
			if (read_list(KEK, &kek))
				n = -1;
			if (n >= 0)
				n = get_certs(kek, anchors, n);
		}
	}
	ok = n > 0 && change_signed(which, attributes, h, signature, data,
				    anchors, n);
	free_list(pk);
	free_list(kek);
	return ok;
}

/* Add the entries of new that are not there yet */
static uint8_t *append_entries(uint8_t *p, struct blob old, struct blob new)
{
	struct sig_list head;
	uint8_t *start = NULL;
	const uint8_t *from = NULL;
	struct entry e;

	first_entry(&e, new);
	while (next_entry(&e) > 0) {
		if (in_list(old, &e.head.type, e.data, NULL))
			continue;
		/* One header for all that come from the same list */
		if (!start || from != e.rest.p) {
			start = p;
			from = e.rest.p;
			head = e.head;
			head.header_size = 0;
			head.list_size = sizeof(head);
			p += sizeof(head);
		}
		memcpy(p, e.raw.p, e.raw.len);
		p += e.raw.len;
		head.list_size += e.raw.len;
		memcpy(start, &head, sizeof(head));
	}
	return p;
}

static efi_status_t change_list(int which, uint32_t attributes,
				efi_uintn_t size, const void *buf)
{
	const uint32_t fixed = sizeof(struct auth_header);
	int append = !!(attributes & ATTR_APPEND), n;
	struct blob old = { NULL, 0 }, data, signature;
	struct auth_header h;
	efi_status_t status;
	efi_time_t old_time;
	uint8_t *new, *p;

	if ((attributes & ~ATTR_APPEND) != ATTR_LIST)
		return attributes ? EFI_INVALID_PARAMETER : EFI_SECURITY_VIOLATION;
	if (size < fixed || size > MAX_LIST)
		return EFI_SECURITY_VIOLATION;
	memcpy(&h, buf, fixed);
	if (h.cert.revision != CERT_REVISION || h.cert.type != CERT_GUID ||
	    !efi_guid_equal(&h.type, &guid_pkcs7) ||
	    h.cert.len < sizeof(h.cert) + sizeof(h.type) ||
	    h.cert.len > size - sizeof(h.time) ||
	    h.time.pad1 || h.time.nanosecond || h.time.time_zone ||
	    h.time.daylight || h.time.pad2)
		return EFI_SECURITY_VIOLATION;
	signature.p = (const uint8_t *)buf + fixed;
	signature.len = h.cert.len - sizeof(h.cert) - sizeof(h.type);
	data.p = (const uint8_t *)buf + sizeof(h.time) + h.cert.len;
	data.len = size - sizeof(h.time) - h.cert.len;
	n = count_entries(data, which == PK || which == KEK);
	if (n < 0 || (which == PK && (n > 1 || append)))
		return EFI_INVALID_PARAMETER;

	if (!efi_rt->variable_time(lists[which].name, lists[which].vendor,
				   &old_time))
		memset(&old_time, 0, sizeof(old_time));
	if (!append && !time_later(&h.time, &old_time))
		return EFI_SECURITY_VIOLATION;
	if (!change_allowed(which, attributes, &h, signature, data))
		return EFI_SECURITY_VIOLATION;

	if (!append && !data.len) {
		status = efi_rt->store_variable(lists[which].name,
						lists[which].vendor, 0, 0, NULL);
	} else {
		if (append && !data.len)
			return EFI_SUCCESS;
		new = NULL;
		if (!append || !read_list(which, &old))
			new = efi_alloc(sizeof(h.time) + old.len + data.len);
		if (!new) {
			free_list(old);
			return EFI_OUT_OF_RESOURCES;
		}
		memcpy(new, append && time_later(&old_time, &h.time) ?
		       &old_time : &h.time, sizeof(h.time));
		p = new + sizeof(h.time);
		memcpy(p, old.p, old.len);
		p += old.len;
		if (append) {
			p = append_entries(p, old, data);
		} else {
			memcpy(p, data.p, data.len);
			p += data.len;
		}
		free_list(old);
		status = efi_rt->store_variable(lists[which].name,
						lists[which].vendor, ATTR_LIST,
						p - new, new);
		efi_free(new);
	}
	if (status == EFI_SUCCESS && which == PK)
		update_state();
	return status;
}

/* The runtime services call this for the lists, and for the variables that
 * tell the state */
static efi_status_t EFIAPI secure_write(const efi_char16_t *name,
					const efi_guid_t *vendor,
					uint32_t attributes, efi_uintn_t size,
					const void *buf)
{
	int i;

	for (i = 0; i < N_LISTS; i++)
		if (efi_guid_equal(vendor, lists[i].vendor) &&
		    same_name(name, lists[i].name))
			return change_list(i, attributes, size, buf);
	return EFI_WRITE_PROTECTED;
}

/*
 * Programs
 */
struct program {
	const uint8_t *file;
	efi_uintn_t size;
	uint8_t digest[DIGEST_SHA512 + 1][DIGEST_MAX];
	int known[DIGEST_SHA512 + 1];	/* 1: there, -1: it has none */
};

static void update(void *context, const void *data, efi_uintn_t len)
{
	digest_update(context, data, len);
}

static struct blob program_digest(struct program *p, enum digest_type type)
{
	struct blob b = { NULL, 0 };
	struct digest d;

	if (!p->known[type]) {
		digest_init(&d, type);
		p->known[type] = efi_hash_image(p->file, p->size, update, &d) ?
				 -1 : 1;
		digest_final(&d, p->digest[type]);
	}
	if (p->known[type] > 0) {
		b.p = p->digest[type];
		b.len = digest_size(type);
	}
	return b;
}

static int digest_in_list(struct program *p, struct blob list,
			  struct entry *found)
{
	static const efi_guid_t *const types[] = {
		[DIGEST_SHA256] = &guid_sha256,
		[DIGEST_SHA384] = &guid_sha384,
		[DIGEST_SHA512] = &guid_sha512,
	};
	struct blob digest;
	int type;

	for (type = DIGEST_SHA256; type <= DIGEST_SHA512; type++) {
		digest = program_digest(p, type);
		if (digest.p && in_list(list, types[type], digest, found))
			return 1;
	}
	return 0;
}

/* dbx can also have digests of certificates. Any of them is enough, even if
 * it is not needed for the signature. */
static int cert_revoked(const struct signed_data *s, struct blob dbx)
{
	static const efi_guid_t *const types[] = {
		[DIGEST_SHA256] = &guid_x509_sha256,
		[DIGEST_SHA384] = &guid_x509_sha384,
		[DIGEST_SHA512] = &guid_x509_sha512,
	};
	uint8_t out[DIGEST_MAX];
	struct digest d;
	int i, type;

	for (i = 0; i < s->n_certs; i++)
		for (type = DIGEST_SHA256; type <= DIGEST_SHA512; type++) {
			struct blob digest = { out, digest_size(type) };

			digest_init(&d, type);
			digest_update(&d, s->certs[i].tbs.p, s->certs[i].tbs.len);
			digest_final(&d, out);
			if (in_list(dbx, types[type], digest, NULL))
				return 1;
		}
	return 0;
}

/* The entry of db that a chain ends at, for the log */
static void find_authority(const struct signed_data *s, struct blob db,
			   struct entry *found)
{
	struct entry e;

	first_entry(&e, db);
	while (next_entry(&e) > 0)
		if (efi_guid_equal(&e.head.type, &guid_x509) &&
		    signed_data_chain(s, &e.data, 1) == 1) {
			*found = e;
			return;
		}
}

enum verdict { UNKNOWN, ALLOWED, DENIED };

static enum verdict check_signature(struct program *p, struct blob signature,
				    struct blob db, struct blob dbx,
				    struct entry *found)
{
	static struct blob anchors[MAX_ANCHORS];
	static struct signed_data s;
	enum digest_type type;
	struct blob digest, ours;
	int n;

	if (signed_data_parse(&s, signature) || !signed_data_check(&s, NULL) ||
	    authenticode_digest(&s, &type, &digest))
		return UNKNOWN;
	ours = program_digest(p, type);
	if (!ours.p || !blob_equal(ours, digest))
		return UNKNOWN;
	n = get_certs(dbx, anchors, 0);
	if (n < 0 || signed_data_chain(&s, anchors, n) || cert_revoked(&s, dbx))
		return DENIED;
	n = get_certs(db, anchors, 0);
	if (n < 0 || signed_data_chain(&s, anchors, n) != 1)
		return UNKNOWN;
	find_authority(&s, db, found);
	return ALLOWED;
}

static enum verdict check_program(struct program *p, struct blob db,
				  struct blob dbx, struct entry *found)
{
	enum verdict verdict = UNKNOWN, one;
	struct blob table, signature;
	struct win_cert head;
	struct entry e;
	uint32_t step;

	if (digest_in_list(p, dbx, NULL))
		return DENIED;
	table.p = efi_signature_table(p->file, p->size, &table.len);
	while (table.len >= sizeof(head)) {
		memcpy(&head, table.p, sizeof(head));
		if (head.len < sizeof(head) || head.len > table.len)
			break;
		signature.p = table.p + sizeof(head);
		signature.len = head.len - sizeof(head);
		if (head.revision == CERT_REVISION && head.type == CERT_PKCS) {
			one = check_signature(p, signature, db, dbx, &e);
			if (one == DENIED)
				return DENIED;
			if (one == ALLOWED && verdict != ALLOWED) {
				verdict = ALLOWED;
				*found = e;
			}
		}
		step = (head.len + 7) & ~7;
		if (step > table.len)
			break;
		table.p += step;
		table.len -= step;
	}
	if (verdict == UNKNOWN && digest_in_list(p, db, found))
		verdict = ALLOWED;
	return verdict;
}

efi_status_t efi_check_program(const void *file, efi_uintn_t size)
{
	static struct program p;
	struct blob db, dbx;
	int bad;
	struct entry found, all;
	enum verdict verdict = DENIED;

	if (!enforced)
		return EFI_SUCCESS;
	/* What is missing may be what forbids this program */
	if (efi_rt->variables_lost) {
		printk("Secure Boot: the keys could not be read, so no program "
		       "can start.\nTry a restart, or turn Secure Boot off.\n");
		return EFI_ACCESS_DENIED;
	}
	memset(&p, 0, sizeof(p));
	memset(&found, 0, sizeof(found));
	p.file = file;
	p.size = size;
	bad = read_list(DB, &db);
	bad |= read_list(DBX, &dbx);
	/* A list that cannot be read must not let revoked programs start */
	first_entry(&all, dbx);
	while (next_entry(&all) > 0)
		;
	if (!bad && !all.rest.len && !all.left)
		verdict = check_program(&p, db, dbx, &found);
	if (verdict == ALLOWED && found.raw.p)
		efi_measure_authority(lists[DB].vendor, lists[DB].name,
				      found.raw.p, found.raw.len);
	free_list(db);
	free_list(dbx);
	if (verdict == ALLOWED)
		return EFI_SUCCESS;
	printk("Secure Boot: this program is %s\n", verdict == DENIED ?
	       "revoked" : "not signed with a known key");
	return EFI_ACCESS_DENIED;
}

/* What the TPM has to know about it, in the order of the specification */
void efi_secure_state(void (*measure)(const efi_guid_t *vendor,
				      const efi_char16_t *name,
				      const void *data, uint32_t len))
{
	uint8_t state = enforced;
	struct blob list;
	int i;

	measure(&guid_global, u"SecureBoot", &state, 1);
	for (i = 0; i < N_LISTS; i++) {
		read_list(i, &list);
		measure(lists[i].vendor, lists[i].name, list.p, list.len);
		free_list(list);
	}
}

static const efi_char16_t copy_name[] = u"SecureBootWanted";

int efi_secure_remembered(void)
{
	efi_runtime_services_t *rt = efi_st.runtime_services;
	efi_uintn_t size = 1;
	uint8_t value;

	return rt->get_variable(copy_name, &guid_openbios, NULL, &size,
				&value) == EFI_SUCCESS && value;
}

void efi_secure_remember(void)
{
	uint8_t value = 1;
	int wanted = efi_secure_wanted();

	/* Then the setting is not the one that the user has made */
	if (efi_settings_lost() || efi_rt->variables_lost ||
	    wanted == efi_secure_remembered())
		return;
	if (efi_rt->store_variable(copy_name, &guid_openbios,
				   wanted ? ATTR_NV | ATTR_BOOT : 0, wanted,
				   &value) != EFI_SUCCESS)
		printk("Secure Boot: the setting is not next to the keys\n");
}

/* Before the first program */
void efi_secure_start(void)
{
	efi_secure_remember();
	armed = 1;
	update_state();
}

int efi_secure_started(void)
{
	return armed;
}

/*
 * For the user of the machine, who does not need a signature
 */
int efi_secure_count(int which)
{
	struct blob list;
	int n;

	if (efi_rt->variables_lost)
		return -2;
	if (which < 0 || which >= N_LISTS || read_list(which, &list))
		return -1;
	n = count_entries(list, 0);
	free_list(list);
	return n;
}

static int remove_list(int which)
{
	efi_status_t status;

	status = efi_rt->store_variable(lists[which].name, lists[which].vendor,
					0, 0, NULL);
	return status != EFI_SUCCESS && status != EFI_NOT_FOUND;
}

/* Without the first one, the others mean nothing */
int efi_secure_clear(void)
{
	int i, bad = efi_rt->variables_lost;

	for (i = PK; !bad && i < N_LISTS; i++)
		bad = remove_list(i);
	update_state();
	return bad;
}

/* The data is in the order of the lists. The key of the owner comes last, so
 * that an error in between leaves the machine in setup mode. */
int efi_secure_install(const void *const data[4], const uint32_t size[4])
{
	efi_runtime_services_t *rt = efi_st.runtime_services;
	efi_time_t now;
	uint8_t *buf;
	int i, n, bad = 0;

	for (i = PK; i < N_LISTS; i++) {
		struct blob list = { data[i], size[i] };

		if (size[i] > MAX_LIST)
			return -1;
		n = count_entries(list, i == PK || i == KEK);
		if (n < 0 || (i == PK && n != 1))
			return -1;
	}
	if (efi_secure_clear())
		return -1;
	/* Later changes have to be newer than this */
	if (rt->get_time(&now, NULL) != EFI_SUCCESS)
		memset(&now, 0, sizeof(now));
	now.pad1 = now.pad2 = now.daylight = 0;
	now.nanosecond = 0;
	now.time_zone = 0;
	for (i = N_LISTS - 1; !bad && i >= PK; i--) {
		if (!size[i])
			continue;
		buf = efi_alloc(sizeof(now) + size[i]);
		if (!buf)
			return -1;
		memcpy(buf, &now, sizeof(now));
		memcpy(buf + sizeof(now), data[i], size[i]);
		bad = efi_rt->store_variable(lists[i].name, lists[i].vendor,
					     ATTR_LIST, sizeof(now) + size[i],
					     buf) != EFI_SUCCESS;
		efi_free(buf);
	}
	update_state();
	return bad;
}

int efi_secure_enforced(void)
{
	return enforced;
}

static void remove_other(const efi_char16_t *name, const efi_guid_t *vendor,
			 uint32_t attributes)
{
	efi_runtime_services_t *rt = efi_st.runtime_services;
	efi_uintn_t size = 0;
	uint32_t found;

	if (rt->get_variable(name, vendor, &found, &size, NULL) !=
	    EFI_NOT_FOUND && found != attributes)
		efi_rt->store_variable(name, vendor, 0, 0, NULL);
}

void efi_secure_init(void)
{
	static const efi_char16_t *const names[] = {
		u"SetupMode", u"SecureBoot", u"SignatureSupport"
	};
	efi_guid_t types[] = { guid_sha256, guid_sha384, guid_sha512, guid_x509,
			       guid_x509_sha256, guid_x509_sha384,
			       guid_x509_sha512 };
	unsigned int i;
	void *buf;

	/* Older versions let the OS write these like others */
	for (i = 0; i < N_LISTS; i++)
		remove_other(lists[i].name, lists[i].vendor, ATTR_LIST);
	for (i = 0; i < sizeof(names) / sizeof(names[0]); i++)
		remove_other(names[i], &guid_global, ATTR_STATE);

	efi_rt->secure_write = secure_write;
	buf = efi_alloc(MAX_LIST);
	if (buf) {
		efi_rt->merge_changes(buf, MAX_LIST);
		efi_free(buf);
	} else {
		efi_rt->variables_lost = 1;
	}
	update_state();
	efi_rt->store_variable(u"SignatureSupport", &guid_global, ATTR_STATE,
			       sizeof(types), types);
}
