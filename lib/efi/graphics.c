/*
 * UEFI graphics output protocol
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libc/string.h"
#include "libopenbios/bindings.h"
#include "efi.h"

#define MAX_MODES	16

static const efi_guid_t guid_graphics = {
	0x9042a9de, 0x23dc, 0x4a38,
	{ 0x96, 0xfb, 0x7a, 0xde, 0xd0, 0x80, 0x51, 0x6a }
};

static const struct {
	uint16_t width, height;
} sizes[] = {
	{ 640, 480 }, { 800, 600 }, { 1024, 768 }, { 1152, 864 },
	{ 1280, 720 }, { 1280, 800 }, { 1280, 1024 }, { 1440, 900 },
	{ 1600, 900 }, { 1600, 1200 }, { 1680, 1050 }, { 1920, 1080 },
	{ 1920, 1200 },
};

static struct efi_display_info display;
static efi_graphics_info_t modes[MAX_MODES];
static efi_graphics_mode_t mode = { .info_size = sizeof(modes[0]) };

static void add_mode(uint32_t width, uint32_t height, uint32_t stride)
{
	efi_graphics_info_t *m = &modes[mode.max_mode];
	uint32_t i;

	if (mode.max_mode == MAX_MODES)
		return;
	for (i = 0; i < mode.max_mode; i++)
		if (modes[i].horizontal == width && modes[i].vertical == height)
			return;
	m->horizontal = width;
	m->vertical = height;
	m->pixel_format = display.red_first ? EFI_PIXEL_RGBX : EFI_PIXEL_BGRX;
	m->pixels_per_line = stride / 4;
	mode.max_mode++;
}

static void update_mode(uint32_t n)
{
	modes[n].pixels_per_line = display.stride / 4;
	mode.mode = n;
	mode.info = &modes[n];
	mode.framebuffer = display.framebuffer;
	mode.framebuffer_size = (efi_uintn_t)display.stride * display.height;
}

static efi_status_t EFIAPI query_mode(efi_graphics_t *this, uint32_t n,
				      efi_uintn_t *size, efi_graphics_info_t **info)
{
	efi_status_t status;

	if (!size || !info || n >= mode.max_mode)
		return EFI_INVALID_PARAMETER;
	status = efi_allocate_pool(EFI_BOOT_SERVICES_DATA, sizeof(**info),
				   (void **)info);
	if (status != EFI_SUCCESS)
		return status;
	**info = modes[n];
	*size = sizeof(**info);
	return EFI_SUCCESS;
}

static void clear_screen(void)
{
	memset((void *)mode.framebuffer, 0, mode.framebuffer_size);
}

static efi_status_t EFIAPI set_mode(efi_graphics_t *this, uint32_t n)
{
	if (efi_exited || n >= mode.max_mode)
		return EFI_UNSUPPORTED;
	if (n != mode.mode || display.depth != 32) {
		if (efi_set_display_mode(&display, modes[n].horizontal,
					 modes[n].vertical))
			return EFI_DEVICE_ERROR;
		update_mode(n);
	}
	clear_screen();
	return EFI_SUCCESS;
}

/* Between the pixels of the caller, which are BGRX, and those on the screen */
static uint32_t convert(uint32_t pixel)
{
	if (!display.red_first)
		return pixel;
	return (pixel & 0xff00ff00) | (pixel & 0xff) << 16 | (pixel >> 16 & 0xff);
}

static void copy_line(uint32_t *dst, const uint32_t *src, efi_uintn_t width)
{
	if (display.red_first)
		while (width--)
			*dst++ = convert(*src++);
	else
		memcpy(dst, src, width * 4);
}

static int on_screen(efi_uintn_t x, efi_uintn_t y, efi_uintn_t width,
		     efi_uintn_t height)
{
	return width <= mode.info->horizontal && height <= mode.info->vertical &&
	       x <= mode.info->horizontal - width &&
	       y <= mode.info->vertical - height;
}

static uint32_t *pixel(efi_uintn_t x, efi_uintn_t y)
{
	return (uint32_t *)mode.framebuffer + y * mode.info->pixels_per_line + x;
}

/* delta is the length of a line in the buffer in bytes. 0 stands for a buffer
 * that has just the size of the rectangle. */
static efi_status_t EFIAPI blt(efi_graphics_t *this, uint32_t *buf, uint32_t op,
			       efi_uintn_t sx, efi_uintn_t sy, efi_uintn_t dx,
			       efi_uintn_t dy, efi_uintn_t width,
			       efi_uintn_t height, efi_uintn_t delta)
{
	efi_uintn_t x, y;
	uint32_t *p, color;

	if (op >= EFI_BLT_MAX || !width || !height ||
	    (!buf && op != EFI_BLT_MOVE))
		return EFI_INVALID_PARAMETER;
	if (op != EFI_BLT_FROM_VIDEO && !on_screen(dx, dy, width, height))
		return EFI_INVALID_PARAMETER;
	if ((op == EFI_BLT_FROM_VIDEO || op == EFI_BLT_MOVE) &&
	    !on_screen(sx, sy, width, height))
		return EFI_INVALID_PARAMETER;
	if (!delta)
		delta = width * 4;

	switch (op) {
	case EFI_BLT_FILL:
		color = convert(*buf);
		for (y = 0; y < height; y++)
			for (p = pixel(dx, dy + y), x = 0; x < width; x++)
				p[x] = color;
		break;
	case EFI_BLT_FROM_VIDEO:
		for (y = 0; y < height; y++)
			copy_line((uint32_t *)((char *)buf + (dy + y) * delta) + dx,
				  pixel(sx, sy + y), width);
		break;
	case EFI_BLT_TO_VIDEO:
		for (y = 0; y < height; y++)
			copy_line(pixel(dx, dy + y),
				  (uint32_t *)((char *)buf + (sy + y) * delta) + sx,
				  width);
		break;
	case EFI_BLT_MOVE:
		/* Start at the bottom if the rectangle moves down */
		for (y = 0; y < height; y++) {
			x = dy > sy ? height - 1 - y : y;
			memmove(pixel(dx, dy + x), pixel(sx, sy + x), width * 4);
		}
		break;
	}
	return EFI_SUCCESS;
}

static efi_graphics_t graphics = {
	.query_mode = query_mode,
	.set_mode = set_mode,
	.blt = blt,
	.mode = &mode,
};

/* PciRoot(0)/Pci(device,function)/AcpiAdr(first monitor) */
static efi_device_path_t *display_path(void)
{
	static const uint32_t root[2] = { 0x0a0341d0, 0 };	/* PNP0A03 */
	static const uint32_t adr = 0x80010100;
	uint8_t pci[2] = {
		display.pci_address >> 8 & 7, display.pci_address >> 11 & 0x1f
	};
	efi_device_path_t *a, *b, *c = NULL;

	a = efi_append_node(NULL, 2, 1, root, sizeof(root));
	if (!a)
		return NULL;
	b = efi_append_node(a, 1, 1, pci, sizeof(pci));
	if (b)
		c = efi_append_node(b, 2, 3, &adr, sizeof(adr));
	efi_free(a);
	if (b)
		efi_free(b);
	return c;
}

void efi_graphics_init(void)
{
	efi_handle_t handle = NULL;
	efi_device_path_t *path;
	uint32_t i, first;

	if (!efi_open_display(&display))
		return;
	for (i = 0; i < sizeof(sizes) / sizeof(sizes[0]); i++)
		if (efi_display_mode_ok(&display, sizes[i].width, sizes[i].height))
			add_mode(sizes[i].width, sizes[i].height,
				 sizes[i].width * 4);
	if (mode.max_mode) {
		add_mode(display.width, display.height, display.width * 4);
		/* Windows needs at least 1024x768 */
		if (display.width < 1024 || display.height < 768) {
			display.width = 1024;
			display.height = 768;
		}
		for (first = i = 0; i < mode.max_mode; i++)
			if (modes[i].horizontal == display.width &&
			    modes[i].vertical == display.height)
				first = i;
		if (efi_set_display_mode(&display, modes[first].horizontal,
					 modes[first].vertical))
			return;
		update_mode(first);
	} else {
		/* The mode is fixed */
		if (display.depth != 32)
			return;
		add_mode(display.width, display.height, display.stride);
		update_mode(0);
	}
	/* Some devices display normal memory. It has to stay after the end of
	 * the boot services. */
	efi_set_memory_type(mode.framebuffer & ~(EFI_PAGE_SIZE - 1),
			    EFI_PAGES((mode.framebuffer & (EFI_PAGE_SIZE - 1)) +
				      mode.framebuffer_size),
			    EFI_RESERVED_MEMORY);
	path = display_path();
	if (path)
		efi_bs.install_multiple(&handle, &efi_guid_device_path, path,
					&guid_graphics, &graphics, NULL);
}
