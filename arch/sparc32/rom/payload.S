/*
 * The packed firmware, as the Makefile leaves it in the build directory
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

	.section ".payload", "a"
	.incbin "sun4c-payload.lzma"
