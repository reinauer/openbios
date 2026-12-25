/*
 * Cryptography for wireless networks
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#ifndef _H_LIBOPENBIOS_WIFI
#define _H_LIBOPENBIOS_WIFI

#include "asm/types.h"

#define SHA1_SIZE	20
#define SHA256_SIZE	32
#define AES_BLOCK	16

struct aes_key {
	uint8_t round[11][AES_BLOCK];
};

/* The hash functions differ in little enough to share their users */
struct hash_type {
	int size;
	void (*init)(uint32_t *state);
	void (*block)(uint32_t *state, const uint8_t *data);
};

struct hash {
	const struct hash_type *type;
	uint32_t state[8];
	uint32_t len;			/* of the data, below 512 MiB */
	uint8_t buf[64];
};

struct hmac {
	struct hash inner, outer;
};

extern const struct hash_type hash_sha1, hash_sha256;

void hash_init(struct hash *h, const struct hash_type *type);
void hash_update(struct hash *h, const void *data, int len);
void hash_final(struct hash *h, uint8_t *out);

void hmac_init(struct hmac *h, const struct hash_type *type,
	       const uint8_t *key, int keylen);
void hmac_update(struct hmac *h, const void *data, int len);
void hmac_final(struct hmac *h, uint8_t *out);

/* HMAC of up to three pieces */
void hmac_sha256(const uint8_t *key, int keylen, const void *a, int alen,
		 const void *b, int blen, uint8_t *out);

/* The derived key of WPA2: 32 bytes from the passphrase and the SSID */
void wifi_psk(const char *pass, int passlen, const uint8_t *ssid, int ssidlen,
	      uint8_t *psk);
/* PRF of 802.11i (SHA-1), and KDF of 802.11r (SHA-256) */
void wifi_prf_sha1(const uint8_t *key, int keylen, const char *label,
		   const uint8_t *data, int len, uint8_t *out, int outlen);
void wifi_kdf_sha256(const uint8_t *key, int keylen, const char *label,
		     const uint8_t *data, int len, uint8_t *out, int outlen);

void aes_set_key(struct aes_key *k, const uint8_t *key);
void aes_encrypt(const struct aes_key *k, const uint8_t *in, uint8_t *out);
void aes_decrypt(const struct aes_key *k, const uint8_t *in, uint8_t *out);
void aes_cmac(const uint8_t *key, const uint8_t *data, int len, uint8_t *mac);

/* RFC 3394: len is the length of the wrapped key. Returns 0 if it is right. */
int aes_unwrap(const uint8_t *kek, const uint8_t *in, int len, uint8_t *out);

/*
 * CCM with a tag of 8 bytes and a nonce of 13, as in CCMP. data has room for
 * the tag, which is the last part of len for decryption. ccm_decrypt returns
 * 0 if the tag is right.
 */
void ccm_encrypt(const uint8_t *key, const uint8_t *nonce, const uint8_t *aad,
		 int aadlen, uint8_t *data, int len);
int ccm_decrypt(const uint8_t *key, const uint8_t *nonce, const uint8_t *aad,
		int aadlen, uint8_t *data, int len);

/* Compare without telling how much is equal by the time it takes */
int const_diff(const uint8_t *a, const uint8_t *b, int len);

/*
 * SAE of WPA3, one exchange at a time. All but the first return 0 if they
 * work.
 */

/* What can be stored in place of the password: a point, 64 bytes */
void sae_password_element(const char *pass, int passlen, const uint8_t *ssid,
			  int ssidlen, uint8_t *pt);

/* Begin with that, or with the password if the access point is older */
int sae_start_element(const uint8_t *pt, const uint8_t *mac1,
		      const uint8_t *mac2);
int sae_start_password(const char *pass, int passlen, const uint8_t *mac1,
		       const uint8_t *mac2);

/*
 * Our first message (scalar and element, 96 bytes) from 64 random bytes. It
 * fails for a few of these, which must be replaced then.
 */
int sae_commit(const uint8_t *random, uint8_t *out);

/* The key (32 bytes) from the first message of the other side */
int sae_shared(const uint8_t *peer, uint8_t *pmk);

/* The second messages: a counter of 2 bytes, and the proof of 32 */
void sae_confirm(int count, uint8_t *out);
int sae_check(const uint8_t *message);

/* Make all this available to Forth */
void wifi_init(void);

#endif /* _H_LIBOPENBIOS_WIFI */
