/*
 * SHA-1, SHA-256, HMAC, and the key derivation of wireless networks
 *
 * Written from FIPS 180-4, RFC 2104, RFC 8018 and IEEE 802.11.
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libc/string.h"
#include "libopenbios/wifi.h"

static uint32_t rol(uint32_t x, int n)
{
	return x << n | x >> (32 - n);
}

static uint32_t get_be32(const uint8_t *p)
{
	return (uint32_t)p[0] << 24 | p[1] << 16 | p[2] << 8 | p[3];
}

static void put_be32(uint8_t *p, uint32_t x)
{
	p[0] = x >> 24;
	p[1] = x >> 16;
	p[2] = x >> 8;
	p[3] = x;
}

static void sha1_init(uint32_t *s)
{
	s[0] = 0x67452301;
	s[1] = 0xefcdab89;
	s[2] = 0x98badcfe;
	s[3] = 0x10325476;
	s[4] = 0xc3d2e1f0;
}

static void sha1_block(uint32_t *s, const uint8_t *data)
{
	uint32_t w[80], a = s[0], b = s[1], c = s[2], d = s[3], e = s[4], t;
	int i;

	for (i = 0; i < 16; i++)
		w[i] = get_be32(data + 4 * i);
	for (; i < 80; i++)
		w[i] = rol(w[i - 3] ^ w[i - 8] ^ w[i - 14] ^ w[i - 16], 1);
	for (i = 0; i < 80; i++) {
		if (i < 20)
			t = (d ^ (b & (c ^ d))) + 0x5a827999;
		else if (i < 40)
			t = (b ^ c ^ d) + 0x6ed9eba1;
		else if (i < 60)
			t = ((b & c) | (d & (b | c))) + 0x8f1bbcdc;
		else
			t = (b ^ c ^ d) + 0xca62c1d6;
		t += rol(a, 5) + e + w[i];
		e = d;
		d = c;
		c = rol(b, 30);
		b = a;
		a = t;
	}
	s[0] += a;
	s[1] += b;
	s[2] += c;
	s[3] += d;
	s[4] += e;
}

static const uint32_t sha256_k[64] = {
	0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1,
	0x923f82a4, 0xab1c5ed5, 0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3,
	0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174, 0xe49b69c1, 0xefbe4786,
	0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
	0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147,
	0x06ca6351, 0x14292967, 0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13,
	0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85, 0xa2bfe8a1, 0xa81a664b,
	0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
	0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a,
	0x5b9cca4f, 0x682e6ff3, 0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208,
	0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2
};

static void sha256_init(uint32_t *s)
{
	s[0] = 0x6a09e667;
	s[1] = 0xbb67ae85;
	s[2] = 0x3c6ef372;
	s[3] = 0xa54ff53a;
	s[4] = 0x510e527f;
	s[5] = 0x9b05688c;
	s[6] = 0x1f83d9ab;
	s[7] = 0x5be0cd19;
}

static void sha256_block(uint32_t *s, const uint8_t *data)
{
	uint32_t w[64], v[8], t1, t2;
	int i;

	for (i = 0; i < 16; i++)
		w[i] = get_be32(data + 4 * i);
	for (; i < 64; i++) {
		t1 = w[i - 15];
		t2 = w[i - 2];
		w[i] = w[i - 16] + w[i - 7] +
			(rol(t1, 25) ^ rol(t1, 14) ^ t1 >> 3) +
			(rol(t2, 15) ^ rol(t2, 13) ^ t2 >> 10);
	}
	for (i = 0; i < 8; i++)
		v[i] = s[i];
	for (i = 0; i < 64; i++) {
		t1 = v[7] + sha256_k[i] + w[i] +
			(rol(v[4], 26) ^ rol(v[4], 21) ^ rol(v[4], 7)) +
			(v[6] ^ (v[4] & (v[5] ^ v[6])));
		t2 = (rol(v[0], 30) ^ rol(v[0], 19) ^ rol(v[0], 10)) +
			((v[0] & v[1]) | (v[2] & (v[0] | v[1])));
		v[7] = v[6];
		v[6] = v[5];
		v[5] = v[4];
		v[4] = v[3] + t1;
		v[3] = v[2];
		v[2] = v[1];
		v[1] = v[0];
		v[0] = t1 + t2;
	}
	for (i = 0; i < 8; i++)
		s[i] += v[i];
}

const struct hash_type hash_sha1 = { SHA1_SIZE, sha1_init, sha1_block };
const struct hash_type hash_sha256 = { SHA256_SIZE, sha256_init, sha256_block };

void hash_init(struct hash *h, const struct hash_type *type)
{
	h->type = type;
	h->len = 0;
	type->init(h->state);
}

void hash_update(struct hash *h, const void *data, int len)
{
	const uint8_t *p = data;
	int pos = h->len & 63, n;

	h->len += len;
	while (len > 0) {
		n = 64 - pos;
		if (n > len)
			n = len;
		memcpy(h->buf + pos, p, n);
		p += n;
		len -= n;
		pos += n;
		if (pos == 64) {
			h->type->block(h->state, h->buf);
			pos = 0;
		}
	}
}

void hash_final(struct hash *h, uint8_t *out)
{
	uint32_t bits = h->len << 3, high = h->len >> 29;
	int pos = h->len & 63, i;

	h->buf[pos++] = 0x80;
	if (pos > 56) {
		memset(h->buf + pos, 0, 64 - pos);
		h->type->block(h->state, h->buf);
		pos = 0;
	}
	memset(h->buf + pos, 0, 56 - pos);
	put_be32(h->buf + 56, high);
	put_be32(h->buf + 60, bits);
	h->type->block(h->state, h->buf);
	for (i = 0; i < h->type->size / 4; i++)
		put_be32(out + 4 * i, h->state[i]);
}

void hmac_init(struct hmac *h, const struct hash_type *type,
	       const uint8_t *key, int keylen)
{
	uint8_t pad[64];
	int i;

	memset(pad, 0, sizeof(pad));
	if (keylen > 64) {
		hash_init(&h->inner, type);
		hash_update(&h->inner, key, keylen);
		hash_final(&h->inner, pad);
	} else {
		memcpy(pad, key, keylen);
	}
	for (i = 0; i < 64; i++)
		pad[i] ^= 0x36;
	hash_init(&h->inner, type);
	hash_update(&h->inner, pad, 64);
	for (i = 0; i < 64; i++)
		pad[i] ^= 0x36 ^ 0x5c;
	hash_init(&h->outer, type);
	hash_update(&h->outer, pad, 64);
}

void hmac_update(struct hmac *h, const void *data, int len)
{
	hash_update(&h->inner, data, len);
}

void hmac_final(struct hmac *h, uint8_t *out)
{
	uint8_t tmp[SHA256_SIZE];

	hash_final(&h->inner, tmp);
	hash_update(&h->outer, tmp, h->inner.type->size);
	hash_final(&h->outer, out);
}

void hmac_sha256(const uint8_t *key, int keylen, const void *a, int alen,
		 const void *b, int blen, uint8_t *out)
{
	struct hmac h;

	hmac_init(&h, &hash_sha256, key, keylen);
	hmac_update(&h, a, alen);
	hmac_update(&h, b, blen);
	hmac_final(&h, out);
}

void wifi_psk(const char *pass, int passlen, const uint8_t *ssid, int ssidlen,
	      uint8_t *psk)
{
	struct hmac start, h;
	uint8_t u[SHA1_SIZE], t[SHA1_SIZE], count[4];
	int block, i, j;

	/* The two blocks that the key starts with are the same every time */
	hmac_init(&start, &hash_sha1, (const uint8_t *)pass, passlen);
	for (block = 1; block <= 2; block++) {
		put_be32(count, block);
		h = start;
		hmac_update(&h, ssid, ssidlen);
		hmac_update(&h, count, 4);
		hmac_final(&h, u);
		memcpy(t, u, SHA1_SIZE);
		for (i = 1; i < 4096; i++) {
			h = start;
			hmac_update(&h, u, SHA1_SIZE);
			hmac_final(&h, u);
			for (j = 0; j < SHA1_SIZE; j++)
				t[j] ^= u[j];
		}
		memcpy(psk + (block - 1) * SHA1_SIZE, t,
		       block == 1 ? SHA1_SIZE : 32 - SHA1_SIZE);
	}
}

void wifi_prf_sha1(const uint8_t *key, int keylen, const char *label,
		   const uint8_t *data, int len, uint8_t *out, int outlen)
{
	struct hmac h;
	uint8_t tmp[SHA1_SIZE], i = 0;
	int n;

	while (outlen > 0) {
		n = outlen < SHA1_SIZE ? outlen : SHA1_SIZE;
		hmac_init(&h, &hash_sha1, key, keylen);
		hmac_update(&h, label, strlen(label) + 1);
		hmac_update(&h, data, len);
		hmac_update(&h, &i, 1);
		hmac_final(&h, tmp);
		memcpy(out, tmp, n);
		out += n;
		outlen -= n;
		i++;
	}
}

void wifi_kdf_sha256(const uint8_t *key, int keylen, const char *label,
		     const uint8_t *data, int len, uint8_t *out, int outlen)
{
	struct hmac h;
	uint8_t tmp[SHA256_SIZE], num[2];
	int n, i = 1, bits = outlen * 8;

	while (outlen > 0) {
		n = outlen < SHA256_SIZE ? outlen : SHA256_SIZE;
		hmac_init(&h, &hash_sha256, key, keylen);
		num[0] = i;
		num[1] = i >> 8;
		hmac_update(&h, num, 2);
		hmac_update(&h, label, strlen(label));
		hmac_update(&h, data, len);
		num[0] = bits;
		num[1] = bits >> 8;
		hmac_update(&h, num, 2);
		hmac_final(&h, tmp);
		memcpy(out, tmp, n);
		out += n;
		outlen -= n;
		i++;
	}
}

int const_diff(const uint8_t *a, const uint8_t *b, int len)
{
	int diff = 0;

	while (len-- > 0)
		diff |= *a++ ^ *b++;
	return diff;
}
