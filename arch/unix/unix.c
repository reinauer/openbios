/* tag: hosted forth environment, executable code
 *
 * Copyright (C) 2003-2005 Patrick Mauritz, Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include <stdio.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include <signal.h>
#define __USE_LARGEFILE64
#include <fcntl.h>
#include <unistd.h>
#include <termios.h>
#include <sys/types.h>
#include <sys/stat.h>
#include <stdarg.h>
#include <setjmp.h>
#include <time.h>
#include <sys/time.h>
#include <sys/select.h>

#ifdef __GLIBC__
#define _GNU_SOURCE
#include <getopt.h>
#endif

#include "sysinclude.h"
#include "mconfig.h"
#include "config.h"
#include "kernel/kernel.h"
#include "dict.h"
#include "kernel/stack.h"
#include "arch/unix/plugins.h"
#include "libopenbios/bindings.h"
#include "libopenbios/console.h"
#include "libopenbios/openbios.h"
#include "openbios-version.h"

#include "blk.h"
#include "libopenbios/ofmem.h"

#define MEMORY_SIZE	(4*1024*1024)	/* 4M ram for hosted system */
#define DICTIONARY_SIZE	(1024*1024)	/* 1M for the dictionary   */

#if defined(_FILE_OFFSET_BITS) && (_FILE_OFFSET_BITS==64)
#define lseek lseek64
#define __LFS O_LARGEFILE
#else
#define __LFS 0
#endif

/* prototypes */
static void exit_terminal(void);
void boot(void);

unsigned long virt_offset = 0;

/* local variables */

static ucell *memory;

static int diskemu = -1;

static int segfault = 0;
static int verbose = 0;
static volatile sig_atomic_t unix_peek_active = 0;
static sigjmp_buf unix_peek_jmp;

#if defined(CONFIG_PPC) || defined(CONFIG_SPARC64)
unsigned long isa_io_base;
#endif

ucell ofmem_claim(ucell addr, ucell size, ucell align)
{
    return 0;
}

#ifdef CONFIG_PPC
extern void flush_icache_range(char *start, char *stop);

void flush_icache_range(char *start, char *stop)
{
}
#endif

#ifdef CONFIG_PPC
/* Expose system level is_machine helpers to make generic code easier */

#include "drivers/drivers.h"
int is_apple(void)
{
    return 0;
}

int is_oldworld(void)
{
    return 0;
}

int is_newworld(void)
{
    return 0;
}
#endif

#if 0
static void write_dictionary(char *filename)
{
	FILE *f;
	xt_t initxt;

	initxt = findword("initialize-of");
	if (!initxt)
		printk("warning: dictionary needs word called initialize-of\n");

	f = fopen(filename, "w");
	if (!f) {
		printk("panic: can't open dictionary.\n");
		exit_terminal();
		exit(1);
	}

	fwrite(DICTID, 16, 1, f);
	fwrite(dict, dicthead, 1, f);

	/* Write start address and last to relocate on load */
	fwrite(&dict, sizeof(ucell), 1, f);
	fwrite(&last, sizeof(ucell), 1, f);

	fclose(f);

#ifdef CONFIG_DEBUG_DICTIONARY
	printk("wrote dictionary to file %s.\n", filename);
#endif
}
#endif

static ucell read_dictionary(char *fil)
{
	int ilen;
	ucell ret;
	char *mem;
	FILE *f;
	struct stat finfo;

	if (stat(fil, &finfo))
		return 0;

	ilen = finfo.st_size;

	if ((mem = malloc(ilen)) == NULL) {
		printk("panic: not enough memory.\n");
		exit_terminal();
		exit(1);
	}

	f = fopen(fil, "r");
	if (!f) {
		printk("panic: can't open dictionary.\n");
		exit_terminal();
		exit(1);
	}

	if (fread(mem, ilen, 1, f) != 1) {
		printk("panic: can't read dictionary.\n");
		fclose(f);
		exit_terminal();
		exit(1);
	}
	fclose(f);

	ret = load_dictionary(mem, ilen);

	free(mem);
	return ret;
}


/*
 * functions used by primitives
 */

static int unix_key_pending = -1;

static int stdin_ready(void)
{
	fd_set rfds;
	struct timeval tv;

	FD_ZERO(&rfds);
	FD_SET(STDIN_FILENO, &rfds);
	tv.tv_sec = 0;
	tv.tv_usec = 0;
	return select(STDIN_FILENO + 1, &rfds, NULL, NULL, &tv) > 0;
}

static int unix_availchar(void)
{
	unsigned char ch;
	ssize_t n;

	if (unix_key_pending >= 0)
		return -1;
#ifdef CONFIG_PLUGINS
	{
		int tmp = gui_poll_key();
		if (tmp >= 0) {
			unix_key_pending = tmp;
			return -1;
		}
	}
#endif
	if (stdin_ready()) {
		n = read(STDIN_FILENO, &ch, 1);
		if (n == 1) {
			unix_key_pending = ch;
			return -1;
		}
		if (n == 0) {
			fflush(stdout);
			exit_terminal();
			exit(0);
		}
	}
	usleep(2000);
	return 0;
}

static int unix_putchar(int c)
{
	putc(c, stdout);
	fflush(stdout);
	return c;
}

static int unix_getchar(void)
{
	int c;

	while (unix_key_pending < 0) {
		if (interruptforth)
			return 0;
		unix_availchar();
	}
	c = unix_key_pending;
	unix_key_pending = -1;
	return c;
}

static struct _console_ops unix_console_ops = {
	.putchar = unix_putchar,
	.availchar = unix_availchar,
	.getchar = unix_getchar
};

u8 inb(u32 reg)
{
#ifdef CONFIG_PLUGINS
	io_ops_t *ior = find_iorange(reg);
	if (ior)
		return ior->inb(reg);
#endif

	printk("TRAP: io byte read @0x%x", reg);
	return 0xff;
}

u16 inw(u32 reg)
{
#ifdef CONFIG_PLUGINS
	io_ops_t *ior = find_iorange(reg);
	if (ior)
		return ior->inw(reg);
#endif

	printk("TRAP: io word read @0x%x", reg);
	return 0xffff;
}

u32 inl(u32 reg)
{
#ifdef CONFIG_PLUGINS
	io_ops_t *ior = find_iorange(reg);
	if (ior)
		return ior->inl(reg);
#endif

	printk("TRAP: io long read @0x%x", reg);
	return 0xffffffff;
}

void outb(u8 val, u32 reg)
{
#ifdef CONFIG_PLUGINS
	io_ops_t *ior = find_iorange(reg);
	if (ior) {
		ior->outb(reg, val);
		return;
	}
#endif

	printk("TRAP: io byte write 0x%x -> 0x%x", val, reg);
}

void outw(u16 val, u32 reg)
{
#ifdef CONFIG_PLUGINS
	io_ops_t *ior = find_iorange(reg);
	if (ior) {
		ior->outw(reg, val);
		return;
	}
#endif
	printk("TRAP: io word write 0x%x -> 0x%x", val, reg);
}

void outl(u32 val, u32 reg)
{
#ifdef CONFIG_PLUGINS
	io_ops_t *ior = find_iorange(reg);
	if (ior) {
		ior->outl(reg, val);
		return;
	}
#endif
	printk("TRAP: io long write 0x%x -> 0x%x", val, reg);
}

/*
 * terminal initialization and cleanup.
 */

static struct termios saved_termios;
static int tty_saved = 0;

static void init_terminal(void)
{
	struct termios termios;

	if (!isatty(STDIN_FILENO))
		return;
	if (tcgetattr(STDIN_FILENO, &saved_termios) < 0)
		return;
	tty_saved = 1;
	termios = saved_termios;
	termios.c_lflag &= ~(ICANON | ECHO);
	termios.c_cc[VMIN] = 1;
	termios.c_cc[VTIME] = 3; // 300 ms
	tcsetattr(STDIN_FILENO, TCSANOW, &termios);
}

static void exit_terminal(void)
{
	if (tty_saved) {
		tcsetattr(STDIN_FILENO, TCSANOW, &saved_termios);
		tty_saved = 0;
	}
}

/*
 *  segmentation fault handler. linux specific?
 */

static void
segv_handler(int signo __attribute__ ((unused)),
	     siginfo_t * si, void *context __attribute__ ((unused)))
{
	static int count = 0;
	ucell addr = 0xdeadbeef;

	if (unix_peek_active) {
		unix_peek_active = 0;
		siglongjmp(unix_peek_jmp, 1);
	}

	if (count) {
		printk("Died while dumping forth dictionary core.\n");
		goto out;
	}

	count++;

	if (PC >= (ucell) dict && PC <= (ucell) dict + dicthead)
		addr = *(ucell *) PC;

	printk("panic: segmentation violation at " FMT_ucellx "\n", (ucell)(uintptr_t)si->si_addr);
	printk("dict=0x" FMT_ucellx " here=0x" FMT_ucellx "(dict+0x" FMT_ucellx
	       ") pc=0x" FMT_ucellx "(dict+0x" FMT_ucellx ")\n",
	       (ucell)(uintptr_t)dict, (ucell)(uintptr_t)dict + dicthead,
	       (ucell)dicthead, PC, PC - (ucell)(uintptr_t)dict);
	printk("dstackcnt=%d rstackcnt=%d instruction=" FMT_ucellx "\n",
	       dstackcnt, rstackcnt, addr);

#ifdef CONFIG_DEBUG_DSTACK
	printdstack();
#endif
#ifdef CONFIG_DEBUG_RSTACK
	printrstack();
#endif
#if 0
	printk("Writing dictionary core file\n");
	write_dictionary("forth.dict.core");
#endif

      out:
	exit_terminal();
	exit(1);
}

/*
 *  Interrupt handler. linux specific?
 *  Restore terminal state on ctrl-C.
 */

static void
int_handler(int signo __attribute__ ((unused)),
            siginfo_t * si __attribute__ ((unused)),
            void *context __attribute__ ((unused)))
{
    printk("\n");
    exit_terminal();
    exit(1);
}

/*
 * allocate memory and prepare engine for memory management.
 */

static void init_memory(void)
{
	memory = malloc(MEMORY_SIZE);
	if (!memory) {
		printk("panic: not enough memory on host system.\n");
		exit_terminal();
		exit(1);
	}

	memset (memory, 0, MEMORY_SIZE);
	PUSH((ucell)memory);
	PUSH((ucell)MEMORY_SIZE);
	fword("init-mem");
}

void exception(__attribute__((unused)) cell no)
{
	/*
	 * this is a noop since the dictionary has to take care
	 * itself of errors it generates outside of the bootstrap
	 */
}

static void
unix_arch_peek(void)
{
	ucell size = POP();
	uintptr_t addr = (uintptr_t)POP();
	ucell val = 0;

	if (sigsetjmp(unix_peek_jmp, 1) != 0) {
		unix_peek_active = 0;
		PUSH(0);
		return;
	}

	unix_peek_active = 1;
	switch (size) {
	case 1:
		val = *(volatile uint8_t *)addr;
		break;
	case 2:
		val = *(volatile uint16_t *)addr;
		break;
	case 4:
		val = *(volatile uint32_t *)addr;
		break;
#if BITS == 64
	case 8:
		val = *(volatile uint64_t *)addr;
		break;
#endif
	default:
		val = *(volatile ucell *)addr;
		break;
	}
	unix_peek_active = 0;
	PUSH(val);
	PUSH(-1);
}

static void
unix_arch_poke(void)
{
	ucell size = POP();
	uintptr_t addr = (uintptr_t)POP();
	ucell val = POP();

	if (sigsetjmp(unix_peek_jmp, 1) != 0) {
		unix_peek_active = 0;
		PUSH(0);
		return;
	}

	unix_peek_active = 1;
	switch (size) {
	case 1:
		*(volatile uint8_t *)addr = (uint8_t)val;
		break;
	case 2:
		*(volatile uint16_t *)addr = (uint16_t)val;
		break;
	case 4:
		*(volatile uint32_t *)addr = (uint32_t)val;
		break;
#if BITS == 64
	case 8:
		*(volatile uint64_t *)addr = (uint64_t)val;
		break;
#endif
	default:
		*(volatile ucell *)addr = val;
		break;
	}
	unix_peek_active = 0;
	PUSH(-1);
}

static void
unix_get_msecs(void)
{
	static unsigned long long start_ms = 0;
	static int initialized = 0;
	unsigned long long now_ms;
#ifdef CLOCK_MONOTONIC
	struct timespec ts;

	if (clock_gettime(CLOCK_MONOTONIC, &ts) == 0) {
		now_ms = (unsigned long long)ts.tv_sec * 1000ULL +
			(unsigned long long)(ts.tv_nsec / 1000000L);
	} else
#endif
	{
		struct timeval tv;
		gettimeofday(&tv, NULL);
		now_ms = (unsigned long long)tv.tv_sec * 1000ULL +
			(unsigned long long)(tv.tv_usec / 1000);
	}

	if (!initialized) {
		start_ms = now_ms;
		initialized = 1;
	}
	PUSH((ucell)(now_ms - start_ms));
}

#ifdef CONFIG_PLUGINS
static void
unix_gui_color_store(void)
{
	u8 idx = (u8)POP();
	u8 b = (u8)POP();
	u8 g = (u8)POP();
	u8 r = (u8)POP();

	gui_set_color(idx, r, g, b);
}

static void
unix_probe_pci(void)
{
	unsigned int dev;

	if (!find_iorange(0xcf8))
		return;

	bind_func("(qt-color!)", unix_gui_color_store);

	/* Ensure /pci container node exists and is openable */
	push_str("/");
	fword("find-device");
	fword("new-device");
	push_str("pci");
	fword("device-name");
	push_str("pci");
	fword("device-type");
	feval("external : open true ; : close ;");
	fword("finish-device");
	device_end();

	/* Scan virtual PCI bus 0 for plugin devices with FCode expansion ROMs */
	for (dev = 0; dev < 32; dev++) {
		u32 base = 0x80000000U | (dev << 11);
		u32 vid_did, rom_lo, rom_hi;
		uintptr_t rom_addr;
		const unsigned char *rom;
		u16 pcir_off, fcode_off;

		outl(base | 0x00U, 0xcf8);
		vid_did = inl(0xcfc);
		if (vid_did == 0xffffffffU || vid_did == 0)
			continue;

		outl(base | 0x30U, 0xcf8);
		rom_lo = inl(0xcfc);
		outl(base | 0x34U, 0xcf8);
		rom_hi = inl(0xcfc);
#if BITS == 64
		rom_addr = ((uintptr_t)rom_hi << 32) | (uintptr_t)rom_lo;
#else
		(void)rom_hi;
		rom_addr = (uintptr_t)rom_lo;
#endif
		if (!rom_addr)
			continue;

		rom = (const unsigned char *)rom_addr;
		if (rom[0] != 0x55 || rom[1] != 0xaa)
			continue;

		pcir_off = (u16)(rom[0x18] | ((u16)rom[0x19] << 8));
		if (memcmp(rom + pcir_off, "PCIR", 4) != 0)
			continue;
		if (rom[pcir_off + 0x14] != 0x01)
			continue;

		fcode_off = (u16)(rom[2] | ((u16)rom[3] << 8));
		feval("setup-video d# 640 to openbios-video-width "
		      "d# 480 to openbios-video-height d# 8 to depth-bits "
		      "d# 640 to line-bytes");
		PUSH(pointer2cell(rom + fcode_off));
		PUSH(1);
		fword("byte-load");
		device_end();
	}
}
#endif

static void
arch_init( void )
{
	openbios_init();
	modules_init();
	if(diskemu!=-1)
		blk_init();
#ifdef CONFIG_PLUGINS
	unix_probe_pci();
#endif

	device_end();
	bind_func("(unix-peek)", unix_arch_peek);
	bind_func("(unix-poke)", unix_arch_poke);
	feval("['] (unix-peek) to (arch-peek) ['] (unix-poke) to (arch-poke)");
	feval("['] (arch-peek-dispatch) to (peek) ['] (arch-poke-dispatch) to (poke)");
	bind_func("(unix-get-msecs)", unix_get_msecs);
	feval("['] (unix-get-msecs) to (get-msecs)");
        bind_func("platform-boot", boot);
}

int
read_from_disk( int channel, int unit, int blk, unsigned long mphys, int size )
{
	/* channels and units not supported yet */
	unsigned char *buf = (unsigned char *)(uintptr_t)mphys;
	ssize_t n, total = 0;

	(void)channel;
	(void)unit;

	if (diskemu < 0 || size < 0)
		return -1;

	if (lseek(diskemu, (off_t)blk * 512, SEEK_SET) == (off_t)-1)
		return -1;

	while (total < size) {
		n = read(diskemu, buf + total, (size_t)(size - total));
		if (n <= 0)
			return -1;
		total += n;
	}

	return 0;
}

/*
 * main loop
 */

#define BANNER	"OpenBIOS core. (C) 2003-2006 Patrick Mauritz, Stefan Reinauer\n"\
		"This software comes with absolutely no warranty. "\
		"All rights reserved.\n\n"


#define USAGE   "usage: %s [options] [dictionary file|source file]\n\n"

static void run_forth_entry(void *arg)
{
	(void)arg;
	enterforth((xt_t)PC);
}

int main(int argc, char *argv[])
{
	struct sigaction sa;
#if 0
	unsigned char *dictname = NULL;
#endif
	int c;

	const char *optstring = "VvhsD:P:p:f:?";

	while (1) {
#ifdef __GLIBC__
		int option_index = 0;
		static struct option long_options[] = {
			{"version", 0, NULL, 'V'},
			{"verbose", 0, NULL, 'v'},
			{"help", 0, NULL, 'h'},
//			{"dictionary", 1, NULL, 'D'},
			{"segfault", 0, NULL, 's'},
#ifdef CONFIG_PLUGINS
			{"plugin-path", 1, NULL, 'P'},
			{"plugin", 1, NULL, 'p'},
#endif
			{"file", 1, NULL, 'f'},
			{NULL, 0, NULL, 0}
		};

		c = getopt_long(argc, argv, optstring, long_options,
				&option_index);
#else
		c = getopt(argc, argv, optstring);
#endif
		if (c == -1)
			break;

		switch (c) {
		case 'V':
                        printk(BANNER "Version " OPENBIOS_VERSION_STR "\n");
			return 0;
		case 'h':
		case '?':
                        printk(BANNER "Version " OPENBIOS_VERSION_STR "\n"
                               USAGE, argv[0]);
			return 0;
		case 'v':
			verbose = 1;
			break;
		case 's':
			segfault = 1;
			break;
#if 0
		case 'D':
			printk("Dumping final dictionary to '%s'\n", optarg);
			dictname = optarg;
			break;
#endif
#ifdef CONFIG_PLUGINS
		case 'P':
			printk("Plugin search path is now '%s'\n", optarg);
			plugindir = optarg;
			break;
		case 'p':
			printk("Loading plugin %s\n", optarg);
			load_plugin(optarg);
			break;
#endif
		case 'f':
			diskemu=open(optarg, O_RDONLY|__LFS);
			if(diskemu!=-1)
				printk("Using %s as harddisk.\n", optarg);
			else
				printk("%s not found. no harddisk node.\n",
						optarg);
			break;
		default:
			return 1;
		}
	}

	if (argc < optind + 1) {
		printk(USAGE, argv[0]);
		return 1;
	}

	/* Initialise console */
	init_console(unix_console_ops);

	if ((dict = (unsigned char *) malloc(DICTIONARY_SIZE)) == NULL) {
		printk("panic: not enough memory.\n");
		return 1;
	}

	dictlimit = DICTIONARY_SIZE;
	memset(dict, 0, DICTIONARY_SIZE);

	if (!segfault) {
		if (verbose)
			printk("Installing SIGSEGV handler...");

		sa.sa_sigaction = segv_handler;
		sigemptyset(&sa.sa_mask);
		sa.sa_flags = SA_SIGINFO | SA_NODEFER;
		sigaction(SIGSEGV, &sa, NULL);
		sigaction(SIGBUS, &sa, NULL);

		if (verbose)
			printk("done.\n");
	}

	/* set terminal to do non blocking reads */
	init_terminal();

        if (verbose)
            printk("Installing SIGINT handler...");

        sa.sa_sigaction = int_handler;
        sigemptyset(&sa.sa_mask);
        sa.sa_flags = SA_SIGINFO | SA_NODEFER;
        sigaction(SIGINT, &sa, NULL);

        if (verbose)
            printk("done.\n");

	read_dictionary(argv[optind]);
	forth_init();

	PUSH_xt( bind_noname_func(arch_init) );
	fword("PREPOST-initializer");

	PC = (cell)findword("initialize-of");
	if (PC) {
		if (verbose) {
			if (optind + 1 != argc)
				printk("Warning: only first dictionary used.\n");

			printk("dictionary loaded (" FMT_cell " bytes).\n", dicthead);
			printk("Initializing memory...");
		}
		init_memory();

		if (verbose) {
			printk("done\n");

			printk("Jumping to dictionary...");
		}

#ifdef CONFIG_PLUGINS
		if (has_gui_mainloop())
			run_gui_mainloop(run_forth_entry, NULL);
		else
#endif
			run_forth_entry(NULL);
#if 0
		if (dictname != NULL)
			write_dictionary(dictname);
#endif

		free(memory);

	} else {		/* input file is not a dictionary */
		printk("not supported.\n");
	}

	exit_terminal();
	if (diskemu!=-1)
		close(diskemu);

	free(dict);
	return 0;
}

#undef printk
int
printk( const char *fmt, ... )
{
	int i;

	va_list args;
	va_start( args, fmt );
	i = vprintf(fmt, args );
	va_end( args );
	return i;
}
