/*
 * AES with keys of 128 bits, and what wireless networks do with it
 *
 * Written from FIPS 197, RFC 3394, RFC 3610 and RFC 4493. It prefers small
 * code to speed.
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libc/string.h"
#include "libopenbios/wifi.h"

static uint8_t sbox[256], inv_sbox[256];

static uint8_t xtime(uint8_t x)
{
	return x << 1 ^ (x & 0x80 ? 0x1b : 0);
}

static uint8_t rol8(uint8_t x, int n)
{
	return x << n | x >> (8 - n);
}

/* p goes through all numbers but 0 by multiplying with 3, q is 1/p */
static void make_tables(void)
{
	uint8_t p = 1, q = 1, x;

	do {
		p ^= xtime(p);
		q ^= q << 1;
		q ^= q << 2;
		q ^= q << 4;
		if (q & 0x80)
			q ^= 0x09;
		x = q ^ rol8(q, 1) ^ rol8(q, 2) ^ rol8(q, 3) ^ rol8(q, 4) ^ 0x63;
		sbox[p] = x;
		inv_sbox[x] = p;
	} while (p != 1);
	sbox[0] = 0x63;
	inv_sbox[0x63] = 0;
}

void aes_set_key(struct aes_key *k, const uint8_t *key)
{
	uint8_t *w = k->round[0], rcon = 1;
	int i;

	if (!sbox[0])
		make_tables();
	memcpy(w, key, 16);
	for (i = 16; i < 176; i += 4) {
		uint8_t t[4];

		memcpy(t, w + i - 4, 4);
		if (!(i & 15)) {
			uint8_t first = t[0];

			t[0] = sbox[t[1]] ^ rcon;
			t[1] = sbox[t[2]];
			t[2] = sbox[t[3]];
			t[3] = sbox[first];
			rcon = xtime(rcon);
		}
		w[i] = w[i - 16] ^ t[0];
		w[i + 1] = w[i - 15] ^ t[1];
		w[i + 2] = w[i - 14] ^ t[2];
		w[i + 3] = w[i - 13] ^ t[3];
	}
}

static void xor_block(uint8_t *out, const uint8_t *a, const uint8_t *b)
{
	int i;

	for (i = 0; i < AES_BLOCK; i++)
		out[i] = a[i] ^ b[i];
}

void aes_encrypt(const struct aes_key *k, const uint8_t *in, uint8_t *out)
{
	uint8_t s[AES_BLOCK], t[AES_BLOCK];
	int round, i;

	xor_block(s, in, k->round[0]);
	for (round = 1; round <= 10; round++) {
		/* SubBytes and ShiftRows */
		for (i = 0; i < AES_BLOCK; i++)
			t[i] = sbox[s[(i + 4 * (i & 3)) & 15]];
		if (round < 10)
			for (i = 0; i < AES_BLOCK; i += 4) {
				uint8_t *c = t + i, first = c[0];
				uint8_t all = c[0] ^ c[1] ^ c[2] ^ c[3];

				c[0] ^= all ^ xtime(c[0] ^ c[1]);
				c[1] ^= all ^ xtime(c[1] ^ c[2]);
				c[2] ^= all ^ xtime(c[2] ^ c[3]);
				c[3] ^= all ^ xtime(c[3] ^ first);
			}
		xor_block(s, t, k->round[round]);
	}
	memcpy(out, s, AES_BLOCK);
}

void aes_decrypt(const struct aes_key *k, const uint8_t *in, uint8_t *out)
{
	uint8_t s[AES_BLOCK], t[AES_BLOCK];
	int round, i;

	memcpy(s, in, AES_BLOCK);
	for (round = 10; round > 0; round--) {
		xor_block(t, s, k->round[round]);
		if (round < 10)
			for (i = 0; i < AES_BLOCK; i += 4) {
				uint8_t *c = t + i, first, all, u, v;

				/* The inverse is the same step with these added */
				u = xtime(xtime(c[0] ^ c[2]));
				v = xtime(xtime(c[1] ^ c[3]));
				c[0] ^= u;
				c[1] ^= v;
				c[2] ^= u;
				c[3] ^= v;
				first = c[0];
				all = c[0] ^ c[1] ^ c[2] ^ c[3];
				c[0] ^= all ^ xtime(c[0] ^ c[1]);
				c[1] ^= all ^ xtime(c[1] ^ c[2]);
				c[2] ^= all ^ xtime(c[2] ^ c[3]);
				c[3] ^= all ^ xtime(c[3] ^ first);
			}
		for (i = 0; i < AES_BLOCK; i++)
			s[(i + 4 * (i & 3)) & 15] = inv_sbox[t[i]];
	}
	xor_block(out, s, k->round[0]);
}

void aes_cmac(const uint8_t *key, const uint8_t *data, int len, uint8_t *mac)
{
	struct aes_key k;
	uint8_t sub[AES_BLOCK], last[AES_BLOCK];
	int i, n, carry;

	aes_set_key(&k, key);
	memset(sub, 0, AES_BLOCK);
	aes_encrypt(&k, sub, sub);
	memset(mac, 0, AES_BLOCK);
	for (; len > AES_BLOCK; data += AES_BLOCK, len -= AES_BLOCK) {
		xor_block(mac, mac, data);
		aes_encrypt(&k, mac, mac);
	}
	memset(last, 0, AES_BLOCK);
	memcpy(last, data, len);
	if (len < AES_BLOCK)
		last[len] = 0x80;
	for (n = len < AES_BLOCK ? 2 : 1; n; n--) {
		carry = sub[0] >> 7;
		for (i = 0; i < AES_BLOCK - 1; i++)
			sub[i] = sub[i] << 1 | sub[i + 1] >> 7;
		sub[AES_BLOCK - 1] = sub[AES_BLOCK - 1] << 1 ^ (carry ? 0x87 : 0);
	}
	xor_block(last, last, sub);
	xor_block(mac, mac, last);
	aes_encrypt(&k, mac, mac);
}

int aes_unwrap(const uint8_t *kek, const uint8_t *in, int len, uint8_t *out)
{
	struct aes_key k;
	uint8_t b[AES_BLOCK], a[8];
	int n = len / 8 - 1, i, j, t, diff = 0;

	if (len < 24 || len & 7)
		return -1;
	aes_set_key(&k, kek);
	memcpy(a, in, 8);
	memmove(out, in + 8, n * 8);
	for (j = 5; j >= 0; j--)
		for (i = n; i >= 1; i--) {
			t = n * j + i;
			memcpy(b, a, 8);
			b[7] ^= t;
			b[6] ^= t >> 8;
			memcpy(b + 8, out + (i - 1) * 8, 8);
			aes_decrypt(&k, b, b);
			memcpy(a, b, 8);
			memcpy(out + (i - 1) * 8, b + 8, 8);
		}
	for (i = 0; i < 8; i++)
		diff |= a[i] ^ 0xa6;
	return diff ? -1 : 0;
}

/* The counter mode, which is the same in both directions */
static void ccm_crypt(const struct aes_key *k, uint8_t *ctr, uint8_t *data,
		      int len)
{
	uint8_t s[AES_BLOCK];
	int i, n = 0;

	for (i = 0; i < len; i++) {
		if (!(i & 15)) {
			n++;
			ctr[14] = n >> 8;
			ctr[15] = n;
			aes_encrypt(k, ctr, s);
		}
		data[i] ^= s[i & 15];
	}
}

static void ccm_mac(const struct aes_key *k, const uint8_t *nonce,
		    const uint8_t *aad, int aadlen, const uint8_t *data,
		    int len, uint8_t *mac)
{
	int i, pos;

	mac[0] = 0x59;			/* additional data, 8 bytes of MAC */
	memcpy(mac + 1, nonce, 13);
	mac[14] = len >> 8;
	mac[15] = len;
	aes_encrypt(k, mac, mac);
	mac[0] ^= aadlen >> 8;
	mac[1] ^= aadlen;
	for (i = 0, pos = 2; i < aadlen; i++) {
		mac[pos++] ^= aad[i];
		if (pos == AES_BLOCK || i == aadlen - 1) {
			aes_encrypt(k, mac, mac);
			pos = 0;
		}
	}
	for (i = 0; i < len; i++) {
		mac[i & 15] ^= data[i];
		if ((i & 15) == 15 || i == len - 1)
			aes_encrypt(k, mac, mac);
	}
}

static void ccm_tag(const struct aes_key *k, const uint8_t *nonce,
		    const uint8_t *aad, int aadlen, const uint8_t *data,
		    int len, uint8_t *ctr, uint8_t *tag)
{
	uint8_t s[AES_BLOCK];

	ccm_mac(k, nonce, aad, aadlen, data, len, tag);
	ctr[14] = ctr[15] = 0;
	aes_encrypt(k, ctr, s);
	xor_block(tag, tag, s);
}

static void ccm_start(const uint8_t *nonce, uint8_t *ctr)
{
	ctr[0] = 1;			/* two bytes of counter */
	memcpy(ctr + 1, nonce, 13);
}

void ccm_encrypt(const uint8_t *key, const uint8_t *nonce, const uint8_t *aad,
		 int aadlen, uint8_t *data, int len)
{
	struct aes_key k;
	uint8_t ctr[AES_BLOCK], tag[AES_BLOCK];

	aes_set_key(&k, key);
	ccm_start(nonce, ctr);
	ccm_tag(&k, nonce, aad, aadlen, data, len, ctr, tag);
	ccm_crypt(&k, ctr, data, len);
	memcpy(data + len, tag, 8);
}

int ccm_decrypt(const uint8_t *key, const uint8_t *nonce, const uint8_t *aad,
		int aadlen, uint8_t *data, int len)
{
	struct aes_key k;
	uint8_t ctr[AES_BLOCK], tag[AES_BLOCK];

	len -= 8;
	if (len < 0)
		return -1;
	aes_set_key(&k, key);
	ccm_start(nonce, ctr);
	ccm_crypt(&k, ctr, data, len);
	ccm_tag(&k, nonce, aad, aadlen, data, len, ctr, tag);
	return const_diff(tag, data + len, 8) ? -1 : 0;
}
