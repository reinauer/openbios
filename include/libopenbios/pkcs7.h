/*
 * Signed data: digests, RSA, certificates and PKCS #7
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#ifndef _H_LIBOPENBIOS_PKCS7
#define _H_LIBOPENBIOS_PKCS7

#include "asm/types.h"
#include "libopenbios/sha512.h"
#include "libopenbios/wifi.h"

enum digest_type { DIGEST_NONE, DIGEST_SHA256, DIGEST_SHA384, DIGEST_SHA512 };

#define DIGEST_MAX	SHA512_SIZE

struct digest {
	enum digest_type type;
	union {
		struct hash small;
		struct sha512 large;
	} u;
};

int digest_size(enum digest_type type);
void digest_init(struct digest *d, enum digest_type type);
void digest_update(struct digest *d, const void *data, unsigned long len);
void digest_final(struct digest *d, uint8_t *out);

struct blob {
	const uint8_t *p;
	uint32_t len;
};

int blob_equal(struct blob a, struct blob b);

struct rsa_key {
	struct blob n, e;		/* big endian, without leading zeros */
};

/* PKCS #1 version 1.5. Returns nonzero if the signature is good. */
int rsa_verify(const struct rsa_key *key, struct blob signature,
	       enum digest_type type, const uint8_t *digest);

struct cert {
	struct blob raw, tbs;		/* all of it, and the signed part */
	struct blob serial, issuer, subject;
	struct blob signature;
	enum digest_type digest;	/* that is signed */
	struct rsa_key key;
	int is_ca;
};

/* These return 0 on success. The results point into the data. */
int cert_parse(struct cert *c, struct blob raw);

#define MAX_CERTS	16

struct signed_data {
	struct blob type;		/* object identifier of the content */
	struct blob content;		/* without its header, p is 0 if not there */
	struct cert certs[MAX_CERTS];
	int n_certs;
	const struct cert *signer;
	enum digest_type digest;
	struct blob attributes;		/* signed ones, with their header */
	struct blob signature;
};

int signed_data_parse(struct signed_data *s, struct blob data);

/* Is it signed with the key of the certificate that it names? The content is
 * given for signatures that are apart from it, else it is 0. This does not
 * tell if the certificate can be trusted. */
int signed_data_check(const struct signed_data *s, const struct blob *content);

/* Is the signer one of these certificates, or signed by one of them, maybe
 * through others that came with the data? Returns 1 or 0, or -1 if that takes
 * too long to find out. */
int signed_data_chain(const struct signed_data *s, const struct blob *anchors,
		      int n_anchors);

/* The digest of a program in its signature */
int authenticode_digest(const struct signed_data *s, enum digest_type *type,
			struct blob *digest);

#endif /* _H_LIBOPENBIOS_PKCS7 */
