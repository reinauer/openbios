/*
 * Test of signatures, built for the host by run.py together with the real
 * code. Arguments:
 *
 *   FILE CONTENT|- DIGEST|- [ANCHOR...]
 *
 * FILE has the signed data in DER, and CONTENT what is signed if that is not
 * in there. DIGEST is the digest that a program must have, in hexadecimal.
 * The answers are "bad data", "bad signature", "bad digest", "not trusted",
 * "too much work" and "good".
 *
 * With "damage" before these, each byte of FILE is changed in several ways.
 * That must never crash. The answer has the places of the changes that did not
 * matter, which must not be in signed parts.
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include <stdio.h>
#include <stdlib.h>
#include "../lib/rsa.c"
#include "../lib/pkcs7.c"
#include "../lib/sha512.c"
#include "../lib/wifi/hash.c"

static struct blob read_file(const char *name)
{
	FILE *f = fopen(name, "rb");
	uint8_t *p;
	long len;

	if (!f)
		exit(2);
	fseek(f, 0, SEEK_END);
	len = ftell(f);
	rewind(f);
	p = malloc(len + 1);		/* exact, so that ASan sees overruns */
	if (fread(p, 1, len, f) != (size_t)len)
		exit(2);
	fclose(f);
	p = realloc(p, len ? len : 1);
	return (struct blob) { p, len };
}

static const char *check(struct blob data, const struct blob *content,
			 const char *wanted, const struct blob *anchors, int n)
{
	static struct signed_data s;
	enum digest_type type;
	struct blob digest;
	char text[2 * DIGEST_MAX + 1];
	uint32_t i;

	if (signed_data_parse(&s, data))
		return "bad data";
	if (!signed_data_check(&s, content))
		return "bad signature";
	if (wanted) {
		if (authenticode_digest(&s, &type, &digest))
			return "bad digest";
		for (i = 0; i < digest.len; i++)
			snprintf(text + 2 * i, 3, "%02x", digest.p[i]);
		if (strcmp(text, wanted))
			return "bad digest";
	}
	switch (signed_data_chain(&s, anchors, n)) {
	case 1:
		return "good";
	case 0:
		return "not trusted";
	}
	return "too much work";
}

int main(int argc, char **argv)
{
	struct blob data, content, anchors[32], *c = NULL;
	const char *wanted;
	int damage = argc > 1 && !strcmp(argv[1], "damage"), n = 0, i;
	uint32_t pos;

	argv += 1 + damage;
	argc -= 1 + damage;
	if (argc < 3 || argc > 35)
		return 2;
	data = read_file(argv[0]);
	if (strcmp(argv[1], "-")) {
		content = read_file(argv[1]);
		c = &content;
	}
	wanted = strcmp(argv[2], "-") ? argv[2] : NULL;
	for (i = 3; i < argc; i++)
		anchors[n++] = read_file(argv[i]);
	if (!damage) {
		puts(check(data, c, wanted, anchors, n));
		return 0;
	}
	for (pos = 0; pos < data.len; pos++) {
		static const uint8_t change[] = { 0x01, 0x80, 0xff };
		uint8_t *p = (uint8_t *)data.p + pos;

		for (i = 0; i < 3; i++) {
			*p ^= change[i];
			if (!strcmp(check(data, c, wanted, anchors, n), "good"))
				printf("%u ", pos);
			*p ^= change[i];
		}
	}
	/* Cut off at each place, in memory that ends there */
	for (pos = 0; pos < data.len; pos++) {
		struct blob cut = { malloc(pos ? pos : 1), pos };

		memcpy((uint8_t *)cut.p, data.p, pos);
		if (!strcmp(check(cut, c, wanted, anchors, n), "good"))
			printf("cut %u ", pos);
		free((uint8_t *)cut.p);
	}
	puts("done");
	return 0;
}
