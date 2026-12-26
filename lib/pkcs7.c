/*
 * Certificates and signed data
 *
 * Written from RFC 2315, RFC 5280, RFC 8017, ITU-T X.690, and the description
 * of the Authenticode format by Microsoft. This takes what UEFI needs: RSA
 * with SHA-2, and one signer. Times are not looked at, as in UEFI.
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libc/string.h"
#include "libopenbios/pkcs7.h"

#define TAG_BOOLEAN	0x01
#define TAG_INTEGER	0x02
#define TAG_BITS	0x03
#define TAG_OCTETS	0x04
#define TAG_OID		0x06
#define TAG_SEQUENCE	0x30
#define TAG_SET		0x31
#define TAG_CONTEXT(n)	(0xa0 + (n))

#define MAX_DEPTH	8
#define MAX_WORK	64		/* signatures to check for one chain */

#define OID(name, ...) \
	static const uint8_t name##_bytes[] = { __VA_ARGS__ }; \
	static const struct blob name = { name##_bytes, sizeof(name##_bytes) }

OID(oid_rsa, 0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 0x01, 0x01, 0x01);
OID(oid_rsa_sha256, 0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 0x01, 0x01, 0x0b);
OID(oid_rsa_sha384, 0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 0x01, 0x01, 0x0c);
OID(oid_rsa_sha512, 0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 0x01, 0x01, 0x0d);
OID(oid_sha256, 0x60, 0x86, 0x48, 0x01, 0x65, 0x03, 0x04, 0x02, 0x01);
OID(oid_sha384, 0x60, 0x86, 0x48, 0x01, 0x65, 0x03, 0x04, 0x02, 0x02);
OID(oid_sha512, 0x60, 0x86, 0x48, 0x01, 0x65, 0x03, 0x04, 0x02, 0x03);
OID(oid_data, 0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 0x01, 0x07, 0x01);
OID(oid_signed_data, 0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 0x01, 0x07, 0x02);
OID(oid_content_type, 0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 0x01, 0x09, 0x03);
OID(oid_message_digest, 0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 0x01, 0x09, 0x04);
OID(oid_program, 0x2b, 0x06, 0x01, 0x04, 0x01, 0x82, 0x37, 0x02, 0x01, 0x04);
OID(oid_basic_constraints, 0x55, 0x1d, 0x13);

/*
 * Digests
 */
int digest_size(enum digest_type type)
{
	return type == DIGEST_SHA256 ? SHA256_SIZE :
	       type == DIGEST_SHA384 ? SHA384_SIZE :
	       type == DIGEST_SHA512 ? SHA512_SIZE : 0;
}

void digest_init(struct digest *d, enum digest_type type)
{
	d->type = type;
	if (type == DIGEST_SHA256)
		hash_init(&d->u.small, &hash_sha256);
	else
		sha512_init(&d->u.large, digest_size(type));
}

void digest_update(struct digest *d, const void *data, unsigned long len)
{
	if (d->type == DIGEST_SHA256)
		hash_update(&d->u.small, data, len);
	else
		sha512_update(&d->u.large, data, len);
}

void digest_final(struct digest *d, uint8_t *out)
{
	if (d->type == DIGEST_SHA256)
		hash_final(&d->u.small, out);
	else
		sha512_final(&d->u.large, out);
}

int blob_equal(struct blob a, struct blob b)
{
	return a.len == b.len && !memcmp(a.p, b.p, a.len);
}

/*
 * DER: a tag, a length, and that many bytes
 */

/* Take the next element from the data, with its header in all */
static int next(struct blob *data, int *tag, struct blob *all,
		struct blob *value)
{
	const uint8_t *p = data->p;
	uint32_t len, head = 2, n;

	if (data->len < 2 || (p[0] & 0x1f) == 0x1f)
		return -1;
	len = p[1];
	if (len & 0x80) {
		n = len & 0x7f;
		if (!n || n > 4 || data->len < 2 + n || !p[2])
			return -1;
		for (len = 0; n; n--)
			len = len << 8 | p[head++];
		if (len < 0x80)
			return -1;
	}
	if (len > data->len - head)
		return -1;
	*tag = p[0];
	all->p = p;
	all->len = head + len;
	value->p = p + head;
	value->len = len;
	data->p += all->len;
	data->len -= all->len;
	return 0;
}

static int take(struct blob *data, int tag, struct blob *value)
{
	struct blob all;
	int found;

	return next(data, &found, &all, value) || found != tag;
}

static int take_all(struct blob *data, int tag, struct blob *all)
{
	struct blob value;
	int found;

	return next(data, &found, all, &value) || found != tag;
}

static int next_is(const struct blob *data, int tag)
{
	return data->len && data->p[0] == tag;
}

/* A positive number without its leading zero */
static int take_number(struct blob *data, struct blob *value)
{
	if (take(data, TAG_INTEGER, value) || !value->len ||
	    (value->p[0] & 0x80))
		return -1;
	if (value->len > 1 && !value->p[0]) {
		value->p++;
		value->len--;
	}
	return 0;
}

static int take_algorithm(struct blob *data, struct blob *oid)
{
	struct blob seq;

	return take(data, TAG_SEQUENCE, &seq) || take(&seq, TAG_OID, oid);
}

static enum digest_type digest_of(struct blob oid)
{
	return blob_equal(oid, oid_sha256) ? DIGEST_SHA256 :
	       blob_equal(oid, oid_sha384) ? DIGEST_SHA384 :
	       blob_equal(oid, oid_sha512) ? DIGEST_SHA512 : DIGEST_NONE;
}

static enum digest_type digest_of_signature(struct blob oid)
{
	return blob_equal(oid, oid_rsa_sha256) ? DIGEST_SHA256 :
	       blob_equal(oid, oid_rsa_sha384) ? DIGEST_SHA384 :
	       blob_equal(oid, oid_rsa_sha512) ? DIGEST_SHA512 : DIGEST_NONE;
}

/* A string of bits that is a number of bytes */
static int take_bits(struct blob *data, struct blob *value)
{
	if (take(data, TAG_BITS, value) || !value->len || value->p[0])
		return -1;
	value->p++;
	value->len--;
	return 0;
}

/*
 * Certificates
 */
static int parse_key(struct rsa_key *key, struct blob info)
{
	struct blob oid, bits, seq;

	return take_algorithm(&info, &oid) || !blob_equal(oid, oid_rsa) ||
	       take_bits(&info, &bits) || take(&bits, TAG_SEQUENCE, &seq) ||
	       take_number(&seq, &key->n) || take_number(&seq, &key->e);
}

static int parse_extensions(struct cert *c, struct blob tbs)
{
	struct blob list, seq, oid, value, basic, flag;

	while (tbs.len && !next_is(&tbs, TAG_CONTEXT(3)))
		if (take(&tbs, tbs.p[0], &value))
			return -1;
	if (!tbs.len)
		return 0;
	if (take(&tbs, TAG_CONTEXT(3), &value) ||
	    take(&value, TAG_SEQUENCE, &list))
		return -1;
	while (list.len) {
		if (take(&list, TAG_SEQUENCE, &seq) || take(&seq, TAG_OID, &oid))
			return -1;
		if (next_is(&seq, TAG_BOOLEAN) && take(&seq, TAG_BOOLEAN, &flag))
			return -1;
		if (take(&seq, TAG_OCTETS, &value))
			return -1;
		if (!blob_equal(oid, oid_basic_constraints))
			continue;
		if (take(&value, TAG_SEQUENCE, &basic))
			return -1;
		if (next_is(&basic, TAG_BOOLEAN)) {
			if (take(&basic, TAG_BOOLEAN, &flag) || flag.len != 1)
				return -1;
			c->is_ca = flag.p[0] != 0;
		}
	}
	return 0;
}

int cert_parse(struct cert *c, struct blob raw)
{
	struct blob seq, tbs, value, algorithm, again, oid, info;

	memset(c, 0, sizeof(*c));
	if (take_all(&raw, TAG_SEQUENCE, &c->raw))
		return -1;
	value = c->raw;
	if (take(&value, TAG_SEQUENCE, &seq) ||
	    take_all(&seq, TAG_SEQUENCE, &c->tbs) ||
	    take_all(&seq, TAG_SEQUENCE, &algorithm) ||
	    take_bits(&seq, &c->signature))
		return -1;

	value = c->tbs;
	if (take(&value, TAG_SEQUENCE, &tbs))
		return -1;
	if (next_is(&tbs, TAG_CONTEXT(0)) && take(&tbs, TAG_CONTEXT(0), &value))
		return -1;
	if (take(&tbs, TAG_INTEGER, &c->serial) ||
	    take_all(&tbs, TAG_SEQUENCE, &again) ||
	    !blob_equal(algorithm, again) || take_algorithm(&algorithm, &oid) ||
	    take_all(&tbs, TAG_SEQUENCE, &c->issuer) ||
	    take(&tbs, TAG_SEQUENCE, &value) ||		/* the times */
	    take_all(&tbs, TAG_SEQUENCE, &c->subject) ||
	    take(&tbs, TAG_SEQUENCE, &info) || parse_key(&c->key, info))
		return -1;
	/* It may be of no use for others, but still be a good anchor */
	c->digest = digest_of_signature(oid);
	return parse_extensions(c, tbs);
}

static int signed_by(const struct cert *c, const struct cert *issuer)
{
	uint8_t out[DIGEST_MAX];
	struct digest d;

	if (!c->digest)
		return 0;
	digest_init(&d, c->digest);
	digest_update(&d, c->tbs.p, c->tbs.len);
	digest_final(&d, out);
	return rsa_verify(&issuer->key, c->signature, c->digest, out);
}

/*
 * Signed data
 */
static int parse_certs(struct signed_data *s, struct blob list)
{
	struct blob all, value;
	int tag;

	while (list.len) {
		if (next(&list, &tag, &all, &value))
			return -1;
		if (tag != TAG_SEQUENCE)
			continue;
		if (s->n_certs == MAX_CERTS)
			return -1;
		/* Others can have keys that we do not know */
		if (!cert_parse(&s->certs[s->n_certs], all))
			s->n_certs++;
	}
	return 0;
}

static int parse_signer(struct signed_data *s, struct blob info)
{
	struct blob value, seq, issuer, serial, oid;
	int i;

	if (take(&info, TAG_INTEGER, &value) ||
	    take(&info, TAG_SEQUENCE, &seq) ||
	    take_all(&seq, TAG_SEQUENCE, &issuer) ||
	    take(&seq, TAG_INTEGER, &serial) || take_algorithm(&info, &oid))
		return -1;
	s->digest = digest_of(oid);
	if (!s->digest)
		return -1;
	if (next_is(&info, TAG_CONTEXT(0)) &&
	    take_all(&info, TAG_CONTEXT(0), &s->attributes))
		return -1;
	if (take_algorithm(&info, &oid) ||
	    (!blob_equal(oid, oid_rsa) && digest_of_signature(oid) != s->digest) ||
	    take(&info, TAG_OCTETS, &s->signature))
		return -1;
	for (i = 0; i < s->n_certs; i++)
		if (blob_equal(s->certs[i].issuer, issuer) &&
		    blob_equal(s->certs[i].serial, serial))
			s->signer = &s->certs[i];
	return s->signer ? 0 : -1;
}

int signed_data_parse(struct signed_data *s, struct blob data)
{
	struct blob seq, oid, value, content, signers;

	memset(s, 0, sizeof(*s));
	if (take(&data, TAG_SEQUENCE, &seq))
		return -1;
	/* UEFI variables can come without the outer layer */
	if (next_is(&seq, TAG_OID)) {
		if (take(&seq, TAG_OID, &oid) ||
		    !blob_equal(oid, oid_signed_data) ||
		    take(&seq, TAG_CONTEXT(0), &value) ||
		    take(&value, TAG_SEQUENCE, &seq))
			return -1;
	}
	if (take(&seq, TAG_INTEGER, &value) ||
	    take(&seq, TAG_SET, &value) ||		/* algorithms */
	    take(&seq, TAG_SEQUENCE, &content) ||
	    take(&content, TAG_OID, &s->type))
		return -1;
	if (content.len) {
		if (take(&content, TAG_CONTEXT(0), &value) || !value.len ||
		    take(&value, value.p[0], &s->content))
			return -1;
	}
	if (next_is(&seq, TAG_CONTEXT(0)) &&
	    (take(&seq, TAG_CONTEXT(0), &value) || parse_certs(s, value)))
		return -1;
	if (next_is(&seq, TAG_CONTEXT(1)) && take(&seq, TAG_CONTEXT(1), &value))
		return -1;
	if (take(&seq, TAG_SET, &signers) ||
	    take(&signers, TAG_SEQUENCE, &value) || signers.len)
		return -1;
	return parse_signer(s, value);
}

/* The signed attributes have to have the type and the digest of the content,
 * once each */
static int attributes_ok(const struct signed_data *s, const uint8_t *digest)
{
	struct blob wanted = { digest, digest_size(s->digest) };
	struct blob all = s->attributes, list, seq, oid, set, value;
	int types = 0, digests = 0;

	if (take(&all, TAG_CONTEXT(0), &list))
		return 0;
	while (list.len) {
		if (take(&list, TAG_SEQUENCE, &seq) ||
		    take(&seq, TAG_OID, &oid) || take(&seq, TAG_SET, &set))
			return 0;
		if (blob_equal(oid, oid_content_type)) {
			if (take(&set, TAG_OID, &value) || set.len ||
			    !blob_equal(value, s->type))
				return 0;
			types++;
		} else if (blob_equal(oid, oid_message_digest)) {
			if (take(&set, TAG_OCTETS, &value) || set.len ||
			    !blob_equal(value, wanted))
				return 0;
			digests++;
		}
	}
	return types == 1 && digests == 1;
}

int signed_data_check(const struct signed_data *s, const struct blob *content)
{
	static const uint8_t set = TAG_SET;
	uint8_t out[DIGEST_MAX];
	struct digest d;

	/* It must be clear what is signed */
	if (!content == !s->content.p)
		return 0;
	if (!content)
		content = &s->content;
	digest_init(&d, s->digest);
	digest_update(&d, content->p, content->len);
	digest_final(&d, out);

	if (s->attributes.p) {
		if (!attributes_ok(s, out))
			return 0;
		/* They are signed as a set, not with the tag they have here */
		digest_init(&d, s->digest);
		digest_update(&d, &set, 1);
		digest_update(&d, s->attributes.p + 1, s->attributes.len - 1);
		digest_final(&d, out);
	} else if (!blob_equal(s->type, oid_data)) {
		return 0;
	}
	return rsa_verify(&s->signer->key, s->signature, s->digest, out);
}

static int chain(const struct signed_data *s, const struct cert *c,
		 const struct blob *anchors, int n_anchors, int depth, int *work)
{
	struct cert anchor;
	int i, result;

	for (i = 0; i < n_anchors; i++) {
		if (cert_parse(&anchor, anchors[i]))
			continue;
		if (blob_equal(anchor.raw, c->raw))
			return 1;
		if (!anchor.is_ca || !blob_equal(anchor.subject, c->issuer))
			continue;
		if (!(*work)--)
			return -1;
		if (signed_by(c, &anchor))
			return 1;
	}
	if (depth == MAX_DEPTH)
		return -1;
	for (i = 0; i < s->n_certs; i++) {
		const struct cert *issuer = &s->certs[i];

		if (!issuer->is_ca || !blob_equal(issuer->subject, c->issuer) ||
		    blob_equal(issuer->raw, c->raw))
			continue;
		if (!(*work)--)
			return -1;
		if (!signed_by(c, issuer))
			continue;
		result = chain(s, issuer, anchors, n_anchors, depth + 1, work);
		if (result)
			return result;
	}
	return 0;
}

int signed_data_chain(const struct signed_data *s, const struct blob *anchors,
		      int n_anchors)
{
	int work = MAX_WORK;

	return chain(s, s->signer, anchors, n_anchors, 0, &work);
}

/* The content has some data for people, and then the digest */
int authenticode_digest(const struct signed_data *s, enum digest_type *type,
			struct blob *digest)
{
	struct blob content = s->content, value, info, oid;

	if (!blob_equal(s->type, oid_program) ||
	    take(&content, TAG_SEQUENCE, &value) ||
	    take(&content, TAG_SEQUENCE, &info) || content.len ||
	    take_algorithm(&info, &oid) || take(&info, TAG_OCTETS, digest) ||
	    info.len)
		return -1;
	*type = digest_of(oid);
	return *type && (int)digest->len == digest_size(*type) ? 0 : -1;
}
