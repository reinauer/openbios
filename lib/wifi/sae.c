/*
 * SAE, the exchange of WPA3 that proves the knowledge of the password
 *
 * Only for the curve P-256 (group 19), which all have to support. What
 * depends on secrets takes the same time and the same path for all of them.
 *
 * Written from IEEE 802.11 (12.4), FIPS 186-4 and RFC 9380. The formulas
 * for adding points are those of Renes, Costello and Batina, "Complete
 * addition formulas for prime order elliptic curves", algorithm 4.
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libc/string.h"
#include "libopenbios/wifi.h"

#define WORDS	8
#define SIZE	32			/* bytes of a number */

typedef struct {
	uint32_t w[WORDS];		/* the lowest first */
} num;

/* Numbers modulo m are kept multiplied with R = 2^256 (Montgomery) */
struct modulus {
	num m;
	uint32_t inv;			/* -1/m modulo 2^32 */
	num one, rr;			/* R and R^2 */
};

struct point {				/* x/z, y/z; all zero for infinity */
	num x, y, z;
};

static const num zero;
static const num b_plain = { { 0x27d2604b, 0x3bce3c3e, 0xcc53b0f6, 0x651d06b0,
			       0x769886bc, 0xb3ebbd55, 0xaa3a93e7, 0x5ac635d8 } };

/* The field and the order of the group */
static struct modulus P = {
	.m = { { 0xffffffff, 0xffffffff, 0xffffffff, 0,
		 0, 0, 1, 0xffffffff } }
}, Q = {
	.m = { { 0xfc632551, 0xf3b9cac2, 0xa7179e84, 0xbce6faad,
		 0xffffffff, 0xffffffff, 0, 0xffffffff } }
};
static num B;

/* What an exchange has to remember */
static struct {
	struct point pwe;
	num rand;
	uint8_t own[3 * SIZE], peer[3 * SIZE];	/* scalar, element */
	uint8_t kck[SIZE];
} sae;

static uint32_t add(num *r, const num *a, const num *b)
{
	uint64_t c = 0;
	int i;

	for (i = 0; i < WORDS; i++) {
		c += (uint64_t)a->w[i] + b->w[i];
		r->w[i] = c;
		c >>= 32;
	}
	return c;
}

static uint32_t sub(num *r, const num *a, const num *b)
{
	uint64_t c = 0;
	int i;

	for (i = 0; i < WORDS; i++) {
		c = (uint64_t)a->w[i] - b->w[i] - c;
		r->w[i] = c;
		c = c >> 32 & 1;
	}
	return c;
}

/* r = mask ? a : r, for a mask of all ones or zero */
static void take(num *r, const num *a, uint32_t mask)
{
	int i;

	for (i = 0; i < WORDS; i++)
		r->w[i] ^= mask & (r->w[i] ^ a->w[i]);
}

static uint32_t is_zero(const num *a)	/* as a mask */
{
	uint32_t x = 0;
	int i;

	for (i = 0; i < WORDS; i++)
		x |= a->w[i];
	return ((x | -x) >> 31) - 1;
}

static uint32_t is_equal(const num *a, const num *b)
{
	num d;

	sub(&d, a, b);
	return is_zero(&d);
}

static uint32_t is_below(const num *a, const num *b)
{
	num d;

	return -sub(&d, a, b);
}

static void load(num *r, const uint8_t *p)
{
	int i;

	for (i = 0; i < WORDS; i++, p += 4)
		r->w[WORDS - 1 - i] = (uint32_t)p[0] << 24 | p[1] << 16 |
				      p[2] << 8 | p[3];
}

static void store(uint8_t *p, const num *a)
{
	int i;

	for (i = 0; i < SIZE; i++)
		p[SIZE - 1 - i] = a->w[i / 4] >> (i % 4 * 8);
}

/* Calculation modulo m, with a and b below m */

static void mod_add(num *r, const num *a, const num *b, const struct modulus *m)
{
	num t;
	uint32_t carry = add(r, a, b);
	uint32_t borrow = sub(&t, r, &m->m);

	take(r, &t, -(carry | (borrow ^ 1)));
}

static void mod_sub(num *r, const num *a, const num *b, const struct modulus *m)
{
	num t;
	uint32_t borrow = sub(r, a, b);

	add(&t, r, &m->m);
	take(r, &t, -borrow);
}

static void mod_mul(num *r, const num *a, const num *b, const struct modulus *m)
{
	uint32_t t[WORDS + 2] = { 0 }, q;
	uint64_t c;
	num x, y;
	int i, j;

	for (i = 0; i < WORDS; i++) {
		c = 0;
		for (j = 0; j < WORDS; j++) {
			c += (uint64_t)a->w[j] * b->w[i] + t[j];
			t[j] = c;
			c >>= 32;
		}
		c += t[WORDS];
		t[WORDS] = c;
		t[WORDS + 1] = c >> 32;

		q = t[0] * m->inv;
		c = ((uint64_t)q * m->m.w[0] + t[0]) >> 32;
		for (j = 1; j < WORDS; j++) {
			c += (uint64_t)q * m->m.w[j] + t[j];
			t[j - 1] = c;
			c >>= 32;
		}
		c += t[WORDS];
		t[WORDS - 1] = c;
		t[WORDS] = t[WORDS + 1] + (c >> 32);
	}
	memcpy(x.w, t, sizeof(x.w));
	q = sub(&y, &x, &m->m);
	take(&x, &y, -(t[WORDS] | (q ^ 1)));
	*r = x;
}

/* a^e. The exponents are no secrets. */
static void mod_pow(num *r, const num *a, const num *e, const struct modulus *m)
{
	num x = m->one;
	int i;

	for (i = 255; i >= 0; i--) {
		mod_mul(&x, &x, &x, m);
		if (e->w[i / 32] >> (i % 32) & 1)
			mod_mul(&x, &x, a, m);
	}
	*r = x;
}

static void mod_inverse(num *r, const num *a, const struct modulus *m)
{
	static const num two = { { 2 } };
	num e;

	sub(&e, &m->m, &two);
	mod_pow(r, a, &e, m);
}

static void enter(num *r, const num *a, const struct modulus *m)
{
	mod_mul(r, a, &m->rr, m);
}

static void leave(num *r, const num *a, const struct modulus *m)
{
	static const num one = { { 1 } };

	mod_mul(r, a, &one, m);
}

static void setup(struct modulus *m)
{
	uint32_t x = 1;
	num t = { { 1 } };
	int i;

	for (i = 0; i < 5; i++)
		x *= 2 - m->m.w[0] * x;
	m->inv = -x;
	for (i = 0; i < 512; i++) {
		if (i == 256)
			m->one = t;
		mod_add(&t, &t, &t, m);
	}
	m->rr = t;
}

static void init(void)
{
	if (P.inv)
		return;
	setup(&Q);
	setup(&P);
	enter(&B, &b_plain, &P);
}

/* A number of any length modulo m, in the plain form */
static void reduce(num *r, const uint8_t *p, int len, const struct modulus *m)
{
	num t = zero, bit;
	int i;

	for (i = 0; i < len * 8; i++) {
		mod_add(&t, &t, &t, m);
		bit = zero;
		bit.w[0] = p[i / 8] >> (7 - i % 8) & 1;
		mod_add(&t, &t, &bit, m);
	}
	*r = t;
}

/* The curve y^2 = x^3 - 3x + b */

#define MUL(r, a, b)	mod_mul(&(r), &(a), &(b), &P)
#define ADD(r, a, b)	mod_add(&(r), &(a), &(b), &P)
#define SUB(r, a, b)	mod_sub(&(r), &(a), &(b), &P)

static void curve(num *r, const num *x)
{
	num t;

	MUL(t, *x, *x);
	SUB(t, t, P.one);
	SUB(t, t, P.one);
	SUB(t, t, P.one);
	MUL(t, t, *x);
	ADD(*r, t, B);
}

/* The root, if there is one. Returns a mask. */
static uint32_t root(num *r, const num *a)
{
	static const num e = { { 0, 0, 0x40000000, 0,
				 0, 0x40000000, 0xc0000000, 0x3fffffff } };
	num t, y;

	mod_pow(&y, a, &e, &P);		/* e is (p + 1) / 4 */
	MUL(t, y, y);
	*r = y;
	return is_equal(&t, a);
}

/* Any two points, also the same one twice, and infinity */
static void point_add(struct point *r, const struct point *p,
		      const struct point *q)
{
	num t0, t1, t2, t3, t4, x, y, z;

	MUL(t0, p->x, q->x);
	MUL(t1, p->y, q->y);
	MUL(t2, p->z, q->z);
	ADD(t3, p->x, p->y);
	ADD(t4, q->x, q->y);
	MUL(t3, t3, t4);
	ADD(t4, t0, t1);
	SUB(t3, t3, t4);
	ADD(t4, p->y, p->z);
	ADD(x, q->y, q->z);
	MUL(t4, t4, x);
	ADD(x, t1, t2);
	SUB(t4, t4, x);
	ADD(x, p->x, p->z);
	ADD(y, q->x, q->z);
	MUL(x, x, y);
	ADD(y, t0, t2);
	SUB(y, x, y);
	MUL(z, B, t2);
	SUB(x, y, z);
	ADD(z, x, x);
	ADD(x, x, z);
	SUB(z, t1, x);
	ADD(x, t1, x);
	MUL(y, B, y);
	ADD(t1, t2, t2);
	ADD(t2, t1, t2);
	SUB(y, y, t2);
	SUB(y, y, t0);
	ADD(t1, y, y);
	ADD(y, t1, y);
	ADD(t1, t0, t0);
	ADD(t0, t1, t0);
	SUB(t0, t0, t2);
	MUL(t1, t4, y);
	MUL(t2, t0, y);
	MUL(y, x, z);
	ADD(y, y, t2);
	MUL(x, t3, x);
	SUB(x, x, t1);
	MUL(z, t4, z);
	MUL(t1, t3, t0);
	ADD(z, z, t1);
	r->x = x;
	r->y = y;
	r->z = z;
}

static void point_mul(struct point *r, const num *n, const struct point *p)
{
	struct point a, t;
	uint32_t mask;
	int i;

	a.x = a.z = zero;
	a.y = P.one;
	for (i = 255; i >= 0; i--) {
		point_add(&a, &a, &a);
		point_add(&t, &a, p);
		mask = -(n->w[i / 32] >> (i % 32) & 1);
		take(&a.x, &t.x, mask);
		take(&a.y, &t.y, mask);
		take(&a.z, &t.z, mask);
	}
	*r = a;
}

static void point_store(uint8_t *out, const struct point *p)
{
	num z, t;

	mod_inverse(&z, &p->z, &P);
	MUL(t, p->x, z);
	leave(&t, &t, &P);
	store(out, &t);
	MUL(t, p->y, z);
	leave(&t, &t, &P);
	store(out + SIZE, &t);
}

/* Returns 0 if it is a point of the curve */
static int point_load(struct point *p, const uint8_t *in)
{
	num x, y, t;

	load(&x, in);
	load(&y, in + SIZE);
	if (!is_below(&x, &P.m) || !is_below(&y, &P.m))
		return -1;
	enter(&p->x, &x, &P);
	enter(&p->y, &y, &P);
	p->z = P.one;
	curve(&t, &p->x);
	MUL(y, p->y, p->y);
	return is_equal(&t, &y) ? 0 : -1;
}

/* The point for a number, "Simplified SWU" with Z = -10 */
static void map_to_curve(struct point *r, const num *plain)
{
	static const num ten = { { 10 } };
	num u, m, t, x1, x2, g1, g2, y, z, third, l;
	uint32_t square, none, odd;

	enter(&u, plain, &P);
	enter(&l, &ten, &P);
	SUB(z, zero, l);			/* Z */
	MUL(t, u, u);
	MUL(t, t, z);				/* Z u^2 */
	MUL(m, t, t);
	ADD(m, m, t);				/* Z^2 u^4 + Z u^2 */
	none = is_zero(&m);
	mod_inverse(&m, &m, &P);
	ADD(m, m, P.one);
	/* -b/a is b/3, and b/(Z a) is b/30 */
	ADD(third, P.one, P.one);
	ADD(third, third, P.one);
	mod_inverse(&third, &third, &P);
	MUL(third, third, B);
	MUL(x1, third, m);
	mod_inverse(&l, &l, &P);
	MUL(l, l, third);
	take(&x1, &l, none);
	MUL(x2, t, x1);
	curve(&g1, &x1);
	curve(&g2, &x2);
	square = root(&y, &g1);
	root(&t, &g2);
	take(&x2, &x1, square);
	take(&t, &y, square);
	/* y is odd when u is */
	leave(&l, &t, &P);
	odd = -((l.w[0] ^ plain->w[0]) & 1);
	SUB(y, zero, t);
	take(&t, &y, odd);
	r->x = x2;
	r->y = t;
	r->z = P.one;
}

/* HKDF-Expand of RFC 5869 */
static void expand(const uint8_t *key, const char *info, uint8_t *out, int len)
{
	uint8_t t[SHA256_SIZE], n = 0;
	struct hmac h;
	int part;

	for (; len > 0; len -= part, out += part) {
		hmac_init(&h, &hash_sha256, key, SHA256_SIZE);
		if (n)
			hmac_update(&h, t, sizeof(t));
		hmac_update(&h, info, strlen(info));
		n++;
		hmac_update(&h, &n, 1);
		hmac_final(&h, t);
		part = len < (int)sizeof(t) ? len : (int)sizeof(t);
		memcpy(out, t, part);
	}
	memset(t, 0, sizeof(t));
}

void sae_password_element(const char *pass, int passlen, const uint8_t *ssid,
			  int ssidlen, uint8_t *pt)
{
	uint8_t seed[SHA256_SIZE], value[48];
	struct point p1, p2;
	num u;

	init();
	hmac_sha256(ssid, ssidlen, pass, passlen, NULL, 0, seed);
	expand(seed, "SAE Hash to Element u1 P1", value, sizeof(value));
	reduce(&u, value, sizeof(value), &P);
	map_to_curve(&p1, &u);
	expand(seed, "SAE Hash to Element u2 P2", value, sizeof(value));
	reduce(&u, value, sizeof(value), &P);
	map_to_curve(&p2, &u);
	point_add(&p1, &p1, &p2);
	point_store(pt, &p1);
	memset(seed, 0, sizeof(seed));
	memset(value, 0, sizeof(value));
}

/* Both addresses, the larger one first */
static void join_macs(uint8_t *out, const uint8_t *a, const uint8_t *b)
{
	int first = memcmp(a, b, 6) > 0;

	memcpy(out, first ? a : b, 6);
	memcpy(out + 6, first ? b : a, 6);
}

int sae_start_element(const uint8_t *pt, const uint8_t *mac1,
		      const uint8_t *mac2)
{
	uint8_t macs[12], key[SIZE] = { 0 }, value[SHA256_SIZE];
	num n, limit;
	struct point p;

	init();
	memset(&sae, 0, sizeof(sae));
	if (point_load(&p, pt))
		return -1;
	join_macs(macs, mac1, mac2);
	hmac_sha256(key, sizeof(key), macs, sizeof(macs), NULL, 0, value);
	/* modulo r - 1, and at least 1 */
	load(&n, value);
	limit = Q.m;
	limit.w[0]--;
	take(&n, &zero, is_equal(&n, &limit));
	if (!is_below(&n, &limit))
		sub(&n, &n, &limit);
	limit = zero;
	limit.w[0] = 1;
	add(&n, &n, &limit);
	point_mul(&sae.pwe, &n, &p);
	return 0;
}

int sae_start_password(const char *pass, int passlen, const uint8_t *mac1,
		       const uint8_t *mac2)
{
	uint8_t macs[12], buf[65], seed[SHA256_SIZE], value[SIZE], plain[SIZE];
	uint32_t found = 0, good;
	num x, y, t, other;
	int n;

	init();
	memset(&sae, 0, sizeof(sae));
	if (passlen < 0 || passlen > (int)sizeof(buf) - 1)
		return -1;
	join_macs(macs, mac1, mac2);
	memcpy(buf, pass, passlen);
	store(plain, &P.m);
	/* Half of the numbers have a point; go on when we have one */
	for (n = 1; n <= 40; n++) {
		buf[passlen] = n;
		hmac_sha256(macs, sizeof(macs), buf, passlen + 1, NULL, 0,
			    seed);
		wifi_kdf_sha256(seed, sizeof(seed), "SAE Hunting and Pecking",
				plain, SIZE, value, SIZE);
		load(&x, value);
		good = is_below(&x, &P.m);
		take(&x, &zero, ~good);
		enter(&x, &x, &P);
		curve(&t, &x);
		good &= root(&y, &t);
		leave(&t, &y, &P);
		SUB(other, zero, y);
		take(&y, &other, -((t.w[0] ^ seed[SHA256_SIZE - 1]) & 1));
		good &= ~found;
		take(&sae.pwe.x, &x, good);
		take(&sae.pwe.y, &y, good);
		found |= good;
	}
	sae.pwe.z = P.one;
	memset(buf, 0, sizeof(buf));
	memset(seed, 0, sizeof(seed));
	memset(value, 0, sizeof(value));
	return found ? 0 : -1;
}

/* A scalar has to be above 1 and below the order */
static int scalar_ok(const num *n)
{
	static const num two = { { 2 } };

	return is_below(n, &Q.m) && !is_below(n, &two);
}

int sae_commit(const uint8_t *random, uint8_t *out)
{
	num mask, scalar;
	struct point e;

	load(&sae.rand, random);
	load(&mask, random + SIZE);
	if (!scalar_ok(&sae.rand) || !scalar_ok(&mask))
		return -1;
	mod_add(&scalar, &sae.rand, &mask, &Q);
	if (!scalar_ok(&scalar))
		return -1;
	store(sae.own, &scalar);
	point_mul(&e, &mask, &sae.pwe);
	SUB(e.y, zero, e.y);
	point_store(sae.own + SIZE, &e);
	memcpy(out, sae.own, sizeof(sae.own));
	memset(&mask, 0, sizeof(mask));
	return 0;
}

int sae_shared(const uint8_t *peer, uint8_t *pmk)
{
	uint8_t k[2 * SIZE], key[SIZE] = { 0 }, seed[SHA256_SIZE], sum[SIZE];
	struct point e, t;
	num scalar, own;

	load(&scalar, peer);
	/* Our own message, sent back to us, proves nothing */
	if (!scalar_ok(&scalar) || point_load(&e, peer + SIZE) ||
	    !memcmp(peer, sae.own, sizeof(sae.own)))
		return -1;
	memcpy(sae.peer, peer, sizeof(sae.peer));
	point_mul(&t, &scalar, &sae.pwe);
	point_add(&t, &t, &e);
	point_mul(&t, &sae.rand, &t);
	if (is_zero(&t.z))
		return -1;
	point_store(k, &t);
	hmac_sha256(key, sizeof(key), k, SIZE, NULL, 0, seed);
	load(&own, sae.own);
	mod_add(&scalar, &scalar, &own, &Q);
	store(sum, &scalar);
	wifi_kdf_sha256(seed, sizeof(seed), "SAE KCK and PMK", sum,
			sizeof(sum), k, sizeof(k));
	memcpy(sae.kck, k, SIZE);
	memcpy(pmk, k + SIZE, SIZE);
	memset(k, 0, sizeof(k));
	memset(seed, 0, sizeof(seed));
	memset(&sae.rand, 0, sizeof(sae.rand));
	return 0;
}

static void confirm(const uint8_t *count, const uint8_t *a, const uint8_t *b,
		    uint8_t *out)
{
	struct hmac h;

	hmac_init(&h, &hash_sha256, sae.kck, sizeof(sae.kck));
	hmac_update(&h, count, 2);
	hmac_update(&h, a, 3 * SIZE);
	hmac_update(&h, b, 3 * SIZE);
	hmac_final(&h, out);
}

void sae_confirm(int count, uint8_t *out)
{
	out[0] = count;
	out[1] = count >> 8;
	confirm(out, sae.own, sae.peer, out + 2);
}

int sae_check(const uint8_t *message)
{
	uint8_t want[SHA256_SIZE];

	confirm(message, sae.peer, sae.own, want);
	return const_diff(want, message + 2, sizeof(want)) ? -1 : 0;
}
