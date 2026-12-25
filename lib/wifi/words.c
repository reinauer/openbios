/*
 * The Forth words for the cryptography of wireless networks
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libc/string.h"
#include "libopenbios/bindings.h"
#include "libopenbios/wifi.h"

static void *pop_ptr(void)
{
	return cell2pointer(POP());
}

/* ( pass len ssid len psk -- ) psk has 32 bytes */
static void f_psk(void)
{
	uint8_t *psk = pop_ptr();
	int ssidlen = POP();
	const uint8_t *ssid = pop_ptr();
	int passlen = POP();
	const char *pass = pop_ptr();

	wifi_psk(pass, passlen, ssid, ssidlen, psk);
}

/* ( key len label len data len out len sha256? -- ) */
static void f_prf(void)
{
	int sha256 = !!POP();
	int outlen = POP();
	uint8_t *out = pop_ptr();
	int len = POP();
	const uint8_t *data = pop_ptr();
	int labellen = POP();
	const char *str = pop_ptr();
	int keylen = POP();
	const uint8_t *key = pop_ptr();
	char label[40];

	if (labellen > (int)sizeof(label) - 1)
		labellen = sizeof(label) - 1;
	memcpy(label, str, labellen);
	label[labellen] = 0;
	(sha256 ? wifi_kdf_sha256 : wifi_prf_sha1)(key, keylen, label, data,
						    len, out, outlen);
}

/* ( key len data len out sha256? -- ) */
static void f_hmac(void)
{
	int sha256 = !!POP();
	uint8_t *out = pop_ptr();
	int len = POP();
	const uint8_t *data = pop_ptr();
	int keylen = POP();
	const uint8_t *key = pop_ptr();
	struct hmac h;

	hmac_init(&h, sha256 ? &hash_sha256 : &hash_sha1, key, keylen);
	hmac_update(&h, data, len);
	hmac_final(&h, out);
}

/* ( key data len out -- ) */
static void f_cmac(void)
{
	uint8_t *out = pop_ptr();
	int len = POP();
	const uint8_t *data = pop_ptr();

	aes_cmac(pop_ptr(), data, len, out);
}

/* ( key data len out -- ok? ) */
static void f_unwrap(void)
{
	uint8_t *out = pop_ptr();
	int len = POP();
	const uint8_t *data = pop_ptr();

	PUSH(aes_unwrap(pop_ptr(), data, len, out) ? 0 : -1);
}

/* ( key nonce aad len data len -- ) */
static void f_ccm_encrypt(void)
{
	int len = POP();
	uint8_t *data = pop_ptr();
	int aadlen = POP();
	const uint8_t *aad = pop_ptr();
	const uint8_t *nonce = pop_ptr();

	ccm_encrypt(pop_ptr(), nonce, aad, aadlen, data, len);
}

/* ( key nonce aad len data len -- ok? ) */
static void f_ccm_decrypt(void)
{
	int len = POP();
	uint8_t *data = pop_ptr();
	int aadlen = POP();
	const uint8_t *aad = pop_ptr();
	const uint8_t *nonce = pop_ptr();

	PUSH(ccm_decrypt(pop_ptr(), nonce, aad, aadlen, data, len) ? 0 : -1);
}

/* ( a b len -- same? ) */
static void f_same(void)
{
	int len = POP();
	const uint8_t *b = pop_ptr();

	PUSH(const_diff(pop_ptr(), b, len) ? 0 : -1);
}

/* ( pass len ssid len element -- ) */
static void f_sae_element(void)
{
	uint8_t *pt = pop_ptr();
	int ssidlen = POP();
	const uint8_t *ssid = pop_ptr();
	int passlen = POP();

	sae_password_element(pop_ptr(), passlen, ssid, ssidlen, pt);
}

/* ( element mac mac -- ok? ) */
static void f_sae_start_element(void)
{
	const uint8_t *mac2 = pop_ptr(), *mac1 = pop_ptr();

	PUSH(sae_start_element(pop_ptr(), mac1, mac2) ? 0 : -1);
}

/* ( pass len mac mac -- ok? ) */
static void f_sae_start_password(void)
{
	const uint8_t *mac2 = pop_ptr(), *mac1 = pop_ptr();
	int len = POP();

	PUSH(sae_start_password(pop_ptr(), len, mac1, mac2) ? 0 : -1);
}

/* ( random out -- ok? ) */
static void f_sae_commit(void)
{
	uint8_t *out = pop_ptr();

	PUSH(sae_commit(pop_ptr(), out) ? 0 : -1);
}

/* ( peer pmk -- ok? ) */
static void f_sae_shared(void)
{
	uint8_t *pmk = pop_ptr();

	PUSH(sae_shared(pop_ptr(), pmk) ? 0 : -1);
}

/* ( n out -- ) */
static void f_sae_confirm(void)
{
	uint8_t *out = pop_ptr();

	sae_confirm(POP(), out);
}

/* ( message -- ok? ) */
static void f_sae_check(void)
{
	PUSH(sae_check(pop_ptr()) ? 0 : -1);
}

void wifi_init(void)
{
	bind_func("(sae-element)", f_sae_element);
	bind_func("(sae-start-element)", f_sae_start_element);
	bind_func("(sae-start-password)", f_sae_start_password);
	bind_func("(sae-commit)", f_sae_commit);
	bind_func("(sae-shared)", f_sae_shared);
	bind_func("(sae-confirm)", f_sae_confirm);
	bind_func("(sae-check)", f_sae_check);
	bind_func("(wifi-psk)", f_psk);
	bind_func("(wifi-prf)", f_prf);
	bind_func("(hmac)", f_hmac);
	bind_func("(aes-cmac)", f_cmac);
	bind_func("(aes-unwrap)", f_unwrap);
	bind_func("(ccm-encrypt)", f_ccm_encrypt);
	bind_func("(ccm-decrypt)", f_ccm_decrypt);
	bind_func("(same-secret?)", f_same);
}
