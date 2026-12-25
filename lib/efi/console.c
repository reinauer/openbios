/*
 * UEFI console on top of the Open Firmware console
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libopenbios/bindings.h"
#include "efi.h"

#define COLUMNS	80
#define ROWS	25

static efi_text_output_mode_t mode = {
	.max_mode = 1,
	.attribute = 0x07,
	.cursor_visible = 1,
};

static void put_number(unsigned int n)
{
	if (n > 9)
		put_number(n / 10);
	efi_putchar('0' + n % 10);
}

/* Send ESC [ followed by up to two numbers and a letter */
static void escape(int n1, int n2, char c)
{
	efi_putchar(0x1b);
	efi_putchar('[');
	if (n1 >= 0)
		put_number(n1);
	if (n2 >= 0) {
		efi_putchar(';');
		put_number(n2);
	}
	efi_putchar(c);
}

/* The console has 8-bit characters. Show frames and arrows as ASCII. */
static int to_ascii(efi_char16_t c)
{
	if (c < 0x80)
		return c;
	switch (c) {
	case 0xa0:
		return ' ';
	case 0x2500: case 0x2550:
		return '-';
	case 0x2502: case 0x2551:
		return '|';
	case 0x2190: case 0x25c4:
		return '<';
	case 0x2191: case 0x25b2:
		return '^';
	case 0x2192: case 0x25ba:
		return '>';
	case 0x2193: case 0x25bc:
		return 'v';
	}
	if (c > 0x2500 && c < 0x2580)
		return '+';
	if (c >= 0x2580 && c < 0x25a0)
		return '#';
	return -1;
}

/* Boot loaders clear the screen and set colors although they only use
 * graphics. That would show an empty text screen, or a cursor, for a moment,
 * so nothing happens until there is something to read. */
static int screen_pending, colors_pending;

static void set_colors(void)
{
	/* UEFI counts blue, green, red and ANSI red, green, blue */
	static const uint8_t ansi[8] = { 0, 4, 2, 6, 1, 5, 3, 7 };
	int attribute = mode.attribute;

	colors_pending = 0;
	escape(attribute & 8 ? 1 : 0, 30 + ansi[attribute & 7], 'm');
	escape(40 + ansi[attribute >> 4], -1, 'm');
}

static void show_screen(void)
{
	if (!screen_pending)
		return;
	screen_pending = 0;
	set_colors();
	escape(2, -1, 'J');
	escape(mode.cursor_row + 1, mode.cursor_column + 1, 'H');
}

static efi_status_t EFIAPI out_output_string(efi_text_output_t *this,
					     const efi_char16_t *s)
{
	efi_status_t status = EFI_SUCCESS;
	int c;

	if (efi_exited)
		return EFI_UNSUPPORTED;
	for (; *s; s++) {
		c = to_ascii(*s);
		if (c < 0) {
			c = '?';
			status = EFI_WARN_UNKNOWN_GLYPH;
		}
		if (c > ' ')
			show_screen();
		if (!screen_pending) {
			if (colors_pending)
				set_colors();
			efi_putchar(c);
		}
		switch (c) {
		case '\b':
			if (mode.cursor_column)
				mode.cursor_column--;
			break;
		case '\r':
			mode.cursor_column = 0;
			break;
		case '\n':
			if (mode.cursor_row < ROWS - 1)
				mode.cursor_row++;
			break;
		default:
			if (++mode.cursor_column < COLUMNS)
				break;
			mode.cursor_column = 0;
			if (mode.cursor_row < ROWS - 1)
				mode.cursor_row++;
		}
	}
	return status;
}

static efi_status_t EFIAPI out_test_string(efi_text_output_t *this,
					   const efi_char16_t *s)
{
	for (; *s; s++)
		if (to_ascii(*s) < 0)
			return EFI_UNSUPPORTED;
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI out_query_mode(efi_text_output_t *this, efi_uintn_t n,
					  efi_uintn_t *columns, efi_uintn_t *rows)
{
	if (n)
		return EFI_UNSUPPORTED;
	*columns = COLUMNS;
	*rows = ROWS;
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI out_set_attribute(efi_text_output_t *this,
					     efi_uintn_t attribute)
{
	if (efi_exited || attribute > 0x7f)
		return EFI_UNSUPPORTED;
	mode.attribute = attribute;
	colors_pending = 1;
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI out_set_cursor(efi_text_output_t *this,
					  efi_uintn_t column, efi_uintn_t row)
{
	if (efi_exited || column >= COLUMNS || row >= ROWS)
		return EFI_UNSUPPORTED;
	if (!screen_pending)
		escape(row + 1, column + 1, 'H');
	mode.cursor_column = column;
	mode.cursor_row = row;
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI out_clear_screen(efi_text_output_t *this)
{
	if (efi_exited)
		return EFI_UNSUPPORTED;
	screen_pending = 1;
	return out_set_cursor(this, 0, 0);
}

static efi_status_t EFIAPI out_set_mode(efi_text_output_t *this, efi_uintn_t n)
{
	return n ? EFI_UNSUPPORTED : out_clear_screen(this);
}

static efi_status_t EFIAPI out_enable_cursor(efi_text_output_t *this,
					     efi_bool_t visible)
{
	mode.cursor_visible = !!visible;
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI out_reset(efi_text_output_t *this, efi_bool_t extended)
{
	out_set_attribute(this, 0x07);
	return out_clear_screen(this);
}

static efi_text_output_t text_output = {
	.reset = out_reset,
	.output_string = out_output_string,
	.test_string = out_test_string,
	.query_mode = out_query_mode,
	.set_mode = out_set_mode,
	.set_attribute = out_set_attribute,
	.clear_screen = out_clear_screen,
	.set_cursor = out_set_cursor,
	.enable_cursor = out_enable_cursor,
	.mode = &mode,
};

/* One key that was read ahead */
static efi_input_key_t next_key;
static int have_key;

/* The rest of an escape sequence follows quickly */
static int get_next(void)
{
	uint64_t end = efi_msecs() + 20;
	int c;

	do
		c = efi_getchar();
	while (c < 0 && efi_msecs() < end);
	return c;
}

static uint16_t escape_key(void)
{
	/* ESC [ A up to ESC [ H and ESC [ 1 ~ up to ESC [ 6 ~ */
	static const uint8_t letters[8] = { 1, 2, 3, 4, 0, 6, 0, 5 };
	static const uint8_t numbers[6] = { 5, 7, 8, 6, 9, 10 };
	int c = get_next();

	if (c != '[' && c != 'O')
		return 0x17;		/* the ESC key */
	c = get_next();
	if (c >= 'A' && c <= 'H')
		return letters[c - 'A'];
	if (c >= 'P' && c <= 'S')	/* F1 to F4 */
		return 0x0b + c - 'P';
	if (c >= '1' && c <= '6') {
		if (get_next() == '~')
			return numbers[c - '1'];
	}
	return 0;
}

static int key_available(void)
{
	int c;

	while (!have_key && !efi_exited && (c = efi_getchar()) >= 0) {
		next_key.scan_code = 0;
		next_key.unicode_char = c;
		switch (c) {
		case 0x1b:
			next_key.unicode_char = 0;
			next_key.scan_code = escape_key();
			if (!next_key.scan_code)
				continue;
			break;
		case 0x7f:
			next_key.unicode_char = '\b';
			break;
		case '\n':
			next_key.unicode_char = '\r';
			break;
		}
		have_key = 1;
	}
	return have_key;
}

static efi_status_t EFIAPI in_reset(efi_text_input_t *this, efi_bool_t extended)
{
	while (key_available())
		have_key = 0;
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI in_read_key(efi_text_input_t *this, efi_input_key_t *key)
{
	if (!key_available())
		return EFI_NOT_READY;
	*key = next_key;
	have_key = 0;
	return EFI_SUCCESS;
}

static void EFIAPI in_wait_for_key(efi_event_t event, void *context)
{
	if (key_available())
		efi_bs.signal_event(event);
}

static efi_text_input_t text_input = {
	.reset = in_reset,
	.read_key = in_read_key,
};

void efi_console_init(void)
{
	efi_bs.create_event(EVT_NOTIFY_WAIT, EFI_TPL_NOTIFY, in_wait_for_key, NULL,
			    &text_input.wait_for_key);
	efi_st.con_in = &text_input;
	efi_st.con_out = efi_st.std_err = &text_output;
	efi_bs.install_multiple(&efi_st.con_out_handle,
				&efi_guid_text_output, &text_output,
				&efi_guid_text_input, &text_input, NULL);
	efi_st.con_in_handle = efi_st.std_err_handle = efi_st.con_out_handle;
	efi_update_crc(&efi_st.hdr);
}
