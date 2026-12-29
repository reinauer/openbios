/*
 * What programs for the sun4 machines call
 *
 * The PROM of these machines has a table at a fixed address, and no device
 * tree. Programs read their boot device through functions of the PROM.
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include <stdarg.h>

#include "config.h"
#include "libopenbios/bindings.h"
#include "libopenbios/console.h"
#include "libopenbios/ofmem.h"
#include "libopenbios/sys_info.h"
#include "libc/vsprintf.h"
#include "openprom.h"
#include "boot.h"
#include "romvec.h"

/* What a program and the driver for its boot device share */
struct sun4_request {
	char flags;
	const struct sun4_device *device;
	void *private;
	int controller, unit;
	int partition;
	int cylinder, offset;
	unsigned int block;		/* of 512 bytes */
	char *buffer;
	unsigned int count;		/* bytes */
	void *net;
	void *registers;
	void *dma;
};

struct sun4_devinfo {
	unsigned int register_size, dma_size, private_size;
	unsigned int num_addresses;
	const unsigned int *addresses;
	unsigned int space;
	unsigned int max_transfer;
};

struct sun4_device {
	char name[2];
	int (*probe)(void);
	int (*boot)(void);
	int (*open)(struct sun4_request *);
	int (*close)(struct sun4_request *);
	int (*strategy)(struct sun4_request *, int write);
	const char *description;
	const struct sun4_devinfo *info;
};

struct sun4_vector {
	void *initial_sp;
	void *start;
	int *diag_bus_error;
	const struct linux_arguments_v0 *const *boot_param;
	unsigned int *memory_size;
	int (*getchar)(void);
	int (*putchar)(int);
	int (*may_getchar)(void);
	int (*may_putchar)(int);
	unsigned char *echo;
	char *in_source;
	char *out_sink;
	int (*get_key)(void);
	int (*init_get_key)(void);
	unsigned int *translation;
	unsigned char *keyboard_id;
	int *screen_x, *screen_y;
	void *key_buffer;
	const char *monitor_id;
	int (*fb_write_char)(int);
	int *fb_address;
	void **font;
	void (*fb_write_string)(char *, int);
	void (*reboot)(char *);
	char *line_buffer;
	char **line_pointer;
	int *line_size;
	int (*get_line)(void);
	int (*get_next_char)(void);
	int (*peek_next_char)(void);
	int *fb_there;
	int (*get_number)(void);
	void (*printf)(const char *, ...);
	int (*print_hex)(void);
	unsigned char *leds;
	int (*set_leds)(void);
	int (*nmi)(void);
	void (*abort)(void);
	volatile uint32_t *ticks;
	int *fb_type;
	unsigned int version;
	void *globals;
	void *keyboard_port;
	int *key_repeat_delay;
	unsigned char *key_repeat_rate;
	unsigned int *memory_available;
	int *reset_address;
	int *reset_map;
	void (*exit)(void);
	unsigned char **memory_bitmap;
	void (*set_segment)(int context, char *va, int pmeg);
	void (**vector_command)(unsigned int, char *);
	unsigned int *expected_trap;
	unsigned int *trap_table;
	int unused[4];
};

/* call-romvec.S */
int sun4_getchar_handler(void);
void sun4_printf_handler(const char *fmt, ...);
int sun4_open_handler(struct sun4_request *req);
int sun4_close_handler(struct sun4_request *req);
int sun4_strategy_handler(struct sun4_request *req, int write);
int sun4_none_handler(void);

int sun4_getchar(void);
void sun4_printf(const char *fmt, ...);
int sun4_open(struct sun4_request *req);
int sun4_close(struct sun4_request *req);
int sun4_strategy(struct sun4_request *req, int write);
int sun4_none(void);

static int boot_device;

int sun4_getchar(void)
{
	int c;

	while ((c = obp_nbgetchar()) < 0)
		;
	return c;
}

void sun4_printf(const char *fmt, ...)
{
	char buf[256];
	va_list ap;

	va_start(ap, fmt);
	vsnprintf(buf, sizeof(buf), fmt, ap);
	va_end(ap);
	obp_putstr(buf, strlen(buf));
}

int sun4_open(struct sun4_request *req)
{
	dvma_enter(NULL);
	boot_device = obp_devopen((char *)bootpath);
	dvma_leave();
	return boot_device ? 0 : -1;
}

int sun4_close(struct sun4_request *req)
{
	dvma_enter(NULL);
	obp_devclose(boot_device);
	dvma_leave();
	boot_device = 0;
	return 0;
}

/* Returns the number of bytes, or a negative number */
int sun4_strategy(struct sun4_request *req, int flags)
{
	char *buffer;
	int ret = -1;

	if (!boot_device)
		return -1;
	buffer = dvma_enter(req->buffer);
	if (obp_devseek(boot_device, req->block >> 23, req->block << 9) >= 0) {
		if (flags & 2)
			ret = obp_devwrite(boot_device, buffer, req->count);
		else
			ret = obp_devread(boot_device, buffer, req->count);
	}
	dvma_leave();
	return ret;
}

int sun4_none(void)
{
	return -1;
}

/* The program does not have to map anything for us */
static const struct sun4_devinfo no_resources = {
	.num_addresses = 1,
	.addresses = (const unsigned int[]) { 0 },
	.space = 1,			/* on the board */
	.max_transfer = 0x10000,
};

static const struct sun4_device sd_device = {
	.name = { 's', 'd' },
	.probe = sun4_none_handler,
	.boot = sun4_none_handler,
	.open = sun4_open_handler,
	.close = sun4_close_handler,
	.strategy = sun4_strategy_handler,
	.description = "SCSI disk",
	.info = &no_resources,
};

static const struct linux_arguments_v0 *const boot_param = &obp_arg;
static unsigned int memory_size, memory_available, translation, trap_word;
static unsigned char echo = 1, byte;
static unsigned char *no_bitmap;
static int word;
static char line[8], *line_pointer = line;
static void *no_font;
static void (*vector_command)(unsigned int, char *);

/* The linker script puts it at the address that all programs know */
struct sun4_vector sun4_vector
	__attribute__((section(".text.sun4vector"), used)) = {
	.initial_sp = &_estack,
	.start = &_start,
	.diag_bus_error = &word,
	.boot_param = &boot_param,
	.memory_size = &memory_size,
	.getchar = sun4_getchar_handler,
	.putchar = obp_nbputchar_handler,
	.may_getchar = obp_nbgetchar_handler,
	.may_putchar = obp_nbputchar_handler,
	.echo = &echo,
	.in_source = &obp_stdin,
	.out_sink = &obp_stdout,
	.get_key = obp_nbgetchar_handler,
	.init_get_key = sun4_none_handler,
	.translation = &translation,
	.keyboard_id = &byte,
	.screen_x = &word,
	.screen_y = &word,
	.key_buffer = &word,
	.monitor_id = "4.1.1 OpenBIOS",	/* the target counts from bit 3 on */
	.fb_write_char = obp_nbputchar_handler,
	.fb_address = &word,
	.font = &no_font,
	.fb_write_string = obp_putstr_handler,
	.reboot = obp_reboot_handler,
	.line_buffer = line,
	.line_pointer = &line_pointer,
	.line_size = &word,
	.get_line = sun4_none_handler,
	.get_next_char = sun4_none_handler,
	.peek_next_char = sun4_none_handler,
	.fb_there = &word,
	.get_number = sun4_none_handler,
	.printf = sun4_printf_handler,
	.print_hex = sun4_none_handler,
	.leds = &byte,
	.set_leds = sun4_none_handler,
	.nmi = sun4_none_handler,
	.abort = obp_abort_handler,
	.fb_type = &word,
	.version = 3,
	.globals = &word,
	.key_repeat_delay = &word,
	.key_repeat_rate = &byte,
	.memory_available = &memory_available,
	.reset_address = &word,
	.reset_map = &word,
	.exit = obp_halt_handler,
	.memory_bitmap = &no_bitmap,
	.set_segment = obp_setctxt,
	.vector_command = &vector_command,
	.expected_trap = &trap_word,
	.trap_table = &trap_word,
};

void init_sun4_vector(void)
{
	uint32_t base, size;
	unsigned int i;

	sun4_vector.ticks = &obp_ticks;
	memory_size = 0;
	for (i = 0; memory_bank(i, &base, &size); i++)
		memory_size += size;
}

/* The unit has the target and the logical unit in one number */
void sun4_boot_param(void)
{
	static char name[24];

	memory_available = firmware_memory();
	obp_arg.boot_dev_unit <<= 3;
	obp_arg.aieee1 = (void *)&sd_device;
	obp_arg.kernel_file_name = obp_arg.argv[1];
	snprintf(name, sizeof(name), "sd(0,%x,%x)", obp_arg.boot_dev_unit,
		 obp_arg.dev_partition);
	obp_arg.argv[0] = name;
}
