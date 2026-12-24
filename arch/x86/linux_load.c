/*
 * Linux/i386 & x86-64 bzImage loader (Linux x86 Boot Protocol 2.00-2.15+)
 *
 * Both 32-bit i386 and 64-bit x86-64 Linux bzImage kernels share the same
 * HdrS boot_params header and 32-bit protected-mode entry point
 * (code32_start, typically 0x100000); x86-64 kernels build their own early
 * page tables and switch to long mode from startup_32.
 *
 * Based on work by Steve Gehlbach and SONE Takeshi (2003).
 * Updated for modern boot_params and IEEE 1275 load/init-program/go (2026).
 */

#include "config.h"
#include "kernel/kernel.h"
#include "libopenbios/bindings.h"
#include "libopenbios/sys_info.h"
#include "asm/io.h"
#include "context.h"
#include "segment.h"
#include "openbios.h"
#include "boot.h"

#define printf printk
#ifdef CONFIG_DEBUG_BOOT
#define debug printk
#else
#define debug(x...)
#endif

#define LINUX_PARAM_LOC  0x90000UL
#define COMMAND_LINE_LOC 0x91000UL
#define COMMAND_LINE_MAX 2048
#define GDT_LOC          0x92000UL
#define STACK_LOC        0x93000UL

#define LOADFLAG_LOADED_HIGH  (1 << 0)
#define LOADFLAG_CAN_USE_HEAP (1 << 7)

#define E820MAX 128
struct e820entry {
    uint64_t addr;
    uint64_t size;
    uint32_t type;
} __attribute__((packed));

#define E820_RAM      1
#define E820_RESERVED 2
#define E820_ACPI     3
#define E820_NVS      4
#define E820_UNUSABLE 5

/* Linux x86 setup header (at offset 0x1f1 inside bzImage and boot_params) */
struct linux_setup_header {
    uint8_t  setup_sects;       /* 0x1f1 */
    uint16_t root_flags;        /* 0x1f2 */
    uint32_t syssize;           /* 0x1f4 */
    uint16_t ram_size;          /* 0x1f8 */
    uint16_t vid_mode;          /* 0x1fa */
    uint16_t root_dev;          /* 0x1fc */
    uint16_t boot_flag;         /* 0x1fe: 0xaa55 */
    uint16_t jump;              /* 0x200: 0xeb <hdr_extra_len> */
    uint8_t  header[4];         /* 0x202: "HdrS" */
    uint16_t version;           /* 0x206: protocol version (BCD-ish, e.g. 0x020f) */
    uint32_t realmode_swtch;    /* 0x208 */
    uint16_t start_sys_seg;     /* 0x20c */
    uint16_t kernel_version;    /* 0x20e */
    uint8_t  type_of_loader;    /* 0x210 */
    uint8_t  loadflags;         /* 0x211 */
    uint16_t setup_move_size;   /* 0x212 */
    uint32_t code32_start;      /* 0x214 */
    uint32_t ramdisk_image;     /* 0x218 */
    uint32_t ramdisk_size;      /* 0x21c */
    uint32_t bootsect_kludge;   /* 0x220 */
    uint16_t heap_end_ptr;      /* 0x224 */
    uint8_t  ext_loader_ver;    /* 0x226 */
    uint8_t  ext_loader_type;   /* 0x227 */
    uint32_t cmd_line_ptr;      /* 0x228 */
    uint32_t initrd_addr_max;   /* 0x22c */
    uint32_t kernel_alignment;  /* 0x230 */
    uint8_t  relocatable_kernel;/* 0x234 */
    uint8_t  min_alignment;     /* 0x235 */
    uint16_t xloadflags;        /* 0x236 */
    uint32_t cmdline_size;      /* 0x238 */
    uint32_t hardware_subarch;  /* 0x23c */
    uint64_t hardware_subarch_data; /* 0x240 */
    uint32_t payload_offset;    /* 0x248 */
    uint32_t payload_length;    /* 0x24c */
    uint64_t setup_data;        /* 0x250 */
    uint64_t pref_address;      /* 0x258 */
    uint32_t init_size;         /* 0x260 */
} __attribute__((packed));

/* 4096-byte Linux x86 boot_params ("zero page") */
struct linux_params {
    uint8_t  orig_x;            /* 0x000 */
    uint8_t  orig_y;            /* 0x001 */
    uint16_t ext_mem_k;         /* 0x002 */
    uint16_t orig_video_page;   /* 0x004 */
    uint8_t  orig_video_mode;   /* 0x006 */
    uint8_t  orig_video_cols;   /* 0x007 */
    uint16_t unused2;           /* 0x008 */
    uint16_t orig_video_ega_bx; /* 0x00a */
    uint16_t unused3;           /* 0x00c */
    uint8_t  orig_video_lines;  /* 0x00e */
    uint8_t  orig_video_isVGA;  /* 0x00f */
    uint16_t orig_video_points; /* 0x010 */

    /* VESA linear framebuffer parameters */
    uint16_t lfb_width;         /* 0x012 */
    uint16_t lfb_height;        /* 0x014 */
    uint16_t lfb_depth;         /* 0x016 */
    uint32_t lfb_base;          /* 0x018 */
    uint32_t lfb_size;          /* 0x01c */
    uint16_t cl_magic;          /* 0x020 */
#define CL_MAGIC_VALUE 0xA33F
    uint16_t cl_offset;         /* 0x022 */
    uint16_t lfb_linelength;    /* 0x024 */
    uint8_t  red_size;          /* 0x026 */
    uint8_t  red_pos;           /* 0x027 */
    uint8_t  green_size;        /* 0x028 */
    uint8_t  green_pos;         /* 0x029 */
    uint8_t  blue_size;         /* 0x02a */
    uint8_t  blue_pos;          /* 0x02b */
    uint8_t  rsvd_size;         /* 0x02c */
    uint8_t  rsvd_pos;          /* 0x02d */
    uint16_t vesapm_seg;        /* 0x02e */
    uint16_t vesapm_off;        /* 0x030 */
    uint16_t pages;             /* 0x032 */
    uint8_t  reserved_vid[12];  /* 0x034..0x03f */

    uint8_t  apm_bios_info[0x40];   /* 0x040 */
    uint8_t  drive_info[0x20];      /* 0x080 */
    uint8_t  sys_desc_table[0x140]; /* 0x0a0 */
    uint32_t alt_mem_k;             /* 0x1e0 */
    uint8_t  reserved5[4];          /* 0x1e4 */
    uint8_t  e820_entries;          /* 0x1e8 */
    uint8_t  reserved6[8];          /* 0x1e9..0x1f0 */

    struct linux_setup_header hdr;  /* 0x1f1..0x263 */
    uint8_t  reserved_hdr[0x2d0 - 0x1f1 - sizeof(struct linux_setup_header)];
    struct e820entry e820_table[E820MAX]; /* 0x2d0..0xccf */
    uint8_t  reserved_tail[0x1000 - 0x2d0 - sizeof(struct e820entry) * E820MAX];
} __attribute__((packed));

static uint64_t forced_memsize;
static ihandle_t file_ih;
static xt_t read_xt, seek_xt, tell_xt;

static int ll_open(const char *spec)
{
    ihandle_t ih = open_dev(spec);
    if (!ih)
        return -1;
    read_xt = find_ih_method("read", ih);
    seek_xt = find_ih_method("seek", ih);
    tell_xt = find_ih_method("tell", ih);
    if (!read_xt || !seek_xt) {
        close_dev(ih);
        read_xt = seek_xt = tell_xt = 0;
        return -1;
    }
    file_ih = ih;
    return 0;
}

static void ll_close(void)
{
    if (file_ih) {
        close_dev(file_ih);
        file_ih = 0;
        read_xt = seek_xt = tell_xt = 0;
    }
}

static int ll_read(void *buf, size_t cnt)
{
    ucell ret;
    if (!file_ih)
        return -1;
    PUSH(pointer2cell(buf));
    PUSH(cnt);
    call_package(read_xt, file_ih);
    ret = POP();
    if (!ret && cnt)
        return -1;
    return (int)ret;
}

static int ll_seek(long long offs)
{
    if (!file_ih)
        return -1;
    DPUSH(offs);
    call_package(seek_xt, file_ih);
    return (((cell)POP()) >= 0) ? 0 : -1;
}

static long long ll_tell(void)
{
    if (!file_ih || !tell_xt)
        return -1;
    call_package(tell_xt, file_ih);
    return DPOP();
}

static unsigned long file_size(void)
{
    long long fpos, fsize;

    fpos = ll_tell();
    ll_seek(-1);
    fsize = ll_tell();
    ll_seek(0);
    if (fpos > 0)
        ll_seek(fpos);

    return (unsigned long)fsize;
}

static uint64_t parse_mem_size(const char *s, const char **endp)
{
    char *ep = NULL;
    uint64_t val = (uint64_t)strtol(s, &ep, 0);

    if (ep && ep > s) {
        if (*ep == 'K' || *ep == 'k') {
            val <<= 10;
            ep++;
        } else if (*ep == 'M' || *ep == 'm') {
            val <<= 20;
            ep++;
        } else if (*ep == 'G' || *ep == 'g') {
            val <<= 30;
            ep++;
        }
    }
    if (endp)
        *endp = ep;
    return val;
}

static uint32_t e820_type(enum memrange_type type)
{
    switch (type) {
    case MEMRANGE_RAM:
    case MEMRANGE_FIRMWARE: /* OpenBIOS is gone once Linux runs */
        return E820_RAM;
    case MEMRANGE_ACPI:
        return E820_ACPI;
    case MEMRANGE_ACPI_NVS:
        return E820_NVS;
    case MEMRANGE_UNUSABLE:
        return E820_UNUSABLE;
    default:
        return E820_RESERVED;
    }
}

static void set_memory_size(struct linux_params *params,
                            const struct sys_info *info)
{
    int i, n = 0;
    uint64_t end;
    uint32_t ramtop = 0;

    for (i = 0; i < info->n_memranges; i++) {
        const struct memrange *r = &info->memrange[i];
        struct e820entry *e = &params->e820_table[n];
        uint32_t type = e820_type(r->type);

        end = r->base + r->size;
        if (n && e[-1].type == type && e[-1].addr + e[-1].size == r->base) {
            e[-1].size += r->size;
        } else if (n < E820MAX) {
            e->addr = r->base;
            e->size = r->size;
            e->type = type;
            n++;
        }

        if (type == E820_RAM && end < (1ULL << 32) && end > ramtop)
            ramtop = (uint32_t)end;
    }

    params->e820_entries = (uint8_t)n;
    for (i = 0; i < n; i++)
        debug("e820[%d]: %016llx + %016llx type %u\n", i,
              (unsigned long long)params->e820_table[i].addr,
              (unsigned long long)params->e820_table[i].size,
              (unsigned int)params->e820_table[i].type);

    if (ramtop > (1U << 20))
        params->alt_mem_k = (ramtop - (1U << 20)) >> 10;
    else
        params->alt_mem_k = 0;

    if (ramtop >= (64U << 20))
        params->ext_mem_k = (63U << 10);
    else
        params->ext_mem_k = (uint16_t)params->alt_mem_k;

    debug("ramtop=%#x ext_mem_k=%u alt_mem_k=%u\n",
          ramtop, params->ext_mem_k, params->alt_mem_k);
}

/*
 * Parse bootargs: extract initrd=<of-path> (consumed by loader) and
 * mem=<size>[K|M|G] (used by loader and forwarded to kernel).
 */
static char *parse_command_line(const char *orig_cmdline, char *kern_cmdline)
{
    const char *start, *sep, *end, *val;
    char name[64];
    int len;
    int k_len = 0;
    int to_kern;
    char *initrd = NULL;
    int toolong = 0;

    forced_memsize = 0;

    if (!orig_cmdline || !orig_cmdline[0]) {
        *kern_cmdline = 0;
        return NULL;
    }

    start = orig_cmdline;
    while (*start == ' ')
        start++;

    while (*start) {
        end = strchr(start, ' ');
        if (!end)
            end = start + strlen(start);
        sep = strchr(start, '=');
        if (!sep || sep > end)
            sep = end;

        len = (int)(sep - start);
        if (len >= (int)sizeof(name))
            len = (int)sizeof(name) - 1;
        memcpy(name, start, len);
        name[len] = 0;

        if (*sep == '=') {
            val = sep + 1;
            len = (int)(end - val);
        } else {
            val = NULL;
            len = 0;
        }

        if (strcmp(name, "initrd") == 0) {
            if (!val || !len) {
                printf("Missing filename for initrd parameter\n");
            } else {
                free(initrd);
                initrd = malloc(len + 1);
                if (initrd) {
                    memcpy(initrd, val, len);
                    initrd[len] = 0;
                    debug("initrd=%s\n", initrd);
                }
            }
            to_kern = 0;
        } else if (strcmp(name, "mem") == 0) {
            if (!val || !len) {
                printf("Missing value for mem parameter\n");
            } else {
                const char *ep = NULL;
                forced_memsize = parse_mem_size(val, &ep);
                if (forced_memsize == 0 || ep != end) {
                    printf("Invalid mem option, ignored\n");
                    forced_memsize = 0;
                }
            }
            to_kern = 1;
        } else {
            to_kern = 1;
        }

        if (to_kern) {
            if (k_len != 0 && k_len < COMMAND_LINE_MAX - 1)
                kern_cmdline[k_len++] = ' ';
            len = (int)(end - start);
            if (k_len + len >= COMMAND_LINE_MAX) {
                len = COMMAND_LINE_MAX - k_len - 1;
                if (!toolong) {
                    printf("Kernel command line truncated to %d bytes\n",
                           COMMAND_LINE_MAX - 1);
                    toolong = 1;
                }
            }
            if (len > 0) {
                memcpy(kern_cmdline + k_len, start, len);
                k_len += len;
            }
        }

        start = end;
        while (*start == ' ')
            start++;
    }
    kern_cmdline[k_len] = 0;
    debug("kernel command line (%d bytes): \"%s\"\n", k_len, kern_cmdline);

    return initrd;
}

static int load_initrd(const struct linux_setup_header *hdr,
                       uint32_t kern_end, struct linux_params *params,
                       const char *initrd_file)
{
    uint32_t max_addr, end, start, size;
    uint32_t safe_top;

    if (ll_open(initrd_file) != 0) {
        printf("Can't open initrd: %s\n", initrd_file);
        return -1;
    }

    size = (uint32_t)file_size();
    if (size == 0) {
        printf("Initrd is empty: %s\n", initrd_file);
        ll_close();
        return -1;
    }

    if (hdr->version >= 0x203 && hdr->initrd_addr_max)
        max_addr = hdr->initrd_addr_max;
    else
        max_addr = 0x37ffffffU;

    /* Place initrd safely below OpenBIOS's firmware heap and relocated image. */
    safe_top = (uint32_t)(x86_heap_phys_base ? x86_heap_phys_base
                                             : virt_to_phys(&_start));
    end = safe_top;
    if (end > max_addr)
        end = max_addr;

    if (forced_memsize) {
        uint64_t forced = forced_memsize;
        if (forced > max_addr)
            forced = max_addr;
        if (forced <= end)
            end = (uint32_t)forced;
    }

    if (end <= size) {
        printf("Initrd is too big to fit in memory\n");
        ll_close();
        return -1;
    }

    start = (end - size) & ~0xfffU;
    if (start < kern_end) {
        printf("Initrd (%u bytes) overlaps kernel (end=%#x, top=%#x)\n",
               size, kern_end, end);
        ll_close();
        return -1;
    }

    printf("Loading initrd (%u bytes at %#x)... ", size, start);
    if (ll_read(phys_to_virt(start), size) != (int)size) {
        printf("failed\n");
        ll_close();
        return -1;
    }
    printf("ok\n");

    params->hdr.ramdisk_image = start;
    params->hdr.ramdisk_size = size;

    ll_close();
    return 0;
}

static void hardware_setup(void)
{
    /* Disable NMI */
    outb(0x80, 0x70);

    /* Reset x87 coprocessor */
    outb(0, 0xf0);
    outb(0, 0xf1);

    /* Reprogram 8259A PICs to vectors 0x20-0x2f and mask IRQs */
    outb(0x11, 0x20);
    outb(0x11, 0xA0);

    outb(0x20, 0x21);
    outb(0x28, 0xA1);

    outb(0x04, 0x21);
    outb(0x02, 0xA1);

    outb(0x01, 0x21);
    outb(0x01, 0xA1);

    outb(0xFF, 0xA1);
    outb(0xFB, 0x21);
}

#ifdef CONFIG_AMD64
/* The 64-bit entry point. Paging, GDT and segments are already set up the
 * way the Linux boot protocol asks for. */
static unsigned int start_linux(uint32_t kern_addr, struct linux_params *params)
{
    struct context *ctx;

    ctx = init_context(phys_to_virt(STACK_LOC), 4096, 0);
    ctx->rsi = virt_to_phys(params);
    ctx->rip = kern_addr + 0x200UL;

    debug("Jumping to 64-bit Linux at %#lx (boot_params=%#lx)...\n",
          ctx->rip, ctx->rsi);

    ctx = switch_to(ctx);

    printf("Linux returned with rax=%#lx\n", ctx->rax);
    return ctx->rax;
}
#else
static unsigned int start_linux(uint32_t kern_addr, struct linux_params *params)
{
    struct segment_desc *linux_gdt;
    struct context *ctx;

    ctx = init_context(phys_to_virt(STACK_LOC), 4096, 0);

    /* Linux expects GDT in low memory with flat code/data at 0x10/0x18 */
    linux_gdt = phys_to_virt(GDT_LOC);
    memset(linux_gdt, 0, 14 * sizeof(struct segment_desc));
    linux_gdt[2] = gdt[FLAT_CODE];
    linux_gdt[3] = gdt[FLAT_DATA];
    linux_gdt[12] = gdt[FLAT_CODE];
    linux_gdt[13] = gdt[FLAT_DATA];

    ctx->gdt_base = GDT_LOC;
    ctx->gdt_limit = 14 * 8 - 1;
    ctx->cs = 0x10;
    ctx->ds = 0x18;
    ctx->es = 0x18;
    ctx->fs = 0x18;
    ctx->gs = 0x18;
    ctx->ss = 0x18;
    ctx->esp = virt_to_phys(ESP_LOC(ctx));
    ctx->return_addr = virt_to_phys(__exit_context);
    ctx->eflags = 0; /* IF=0 per Linux x86 Boot Protocol */

    /* Zero-page physical address in %esi; %ebp=%edi=%ebx=0 */
    ctx->esi = virt_to_phys(params);
    ctx->eip = kern_addr;

    debug("Jumping to Linux bzImage at %#x (boot_params=%#x)...\n",
          kern_addr, ctx->esi);

    ctx = switch_to(ctx);

    printf("Linux returned with eax=%#x\n", ctx->eax);
    return ctx->eax;
}
#endif

static void get_chosen_bootargs(char *buf, size_t bufsz)
{
    phandle_t chosen;
    int len = 0;
    char *prop;

    buf[0] = '\0';
    chosen = find_dev("/chosen");
    if (!chosen)
        return;
    prop = get_property(chosen, "bootargs", &len);
    if (!prop || len <= 0)
        return;
    if ((size_t)len >= bufsz)
        len = (int)bufsz - 1;
    memcpy(buf, prop, len);
    buf[len] = '\0';
}

/*
 * Prepare a Linux bzImage/zImage already loaded at load-base for `go`.
 * Bound to Forth word `(x86-bzimage-init)` and called by packages/bzimage-loader.fs.
 */
void x86_bzimage_init(void)
{
    uint8_t *img;
    size_t img_size;
    struct linux_setup_header hdr;
    struct linux_params *params;
    uint32_t setup_sects, kern_offset, kern_size, kern_addr, kern_end;
    size_t hdr_end;
    char bootargs[COMMAND_LINE_MAX];
    char *initrd_file = NULL;

    feval("load-base");
    img = (uint8_t *)(uintptr_t)POP();
    feval("load-size");
    img_size = (size_t)POP();

    if (!img || img_size < 0x230)
        return;

    memcpy(&hdr, img + 0x1f1, sizeof(hdr));
    if (hdr.boot_flag != 0xaa55 || memcmp(hdr.header, "HdrS", 4) != 0 ||
        hdr.version < 0x200)
        return;

#ifdef CONFIG_AMD64
    if (hdr.version < 0x20c || !(hdr.xloadflags & 1)) {
        printf("This kernel has no 64-bit entry point\n");
        return;
    }
#endif

    setup_sects = hdr.setup_sects ? hdr.setup_sects : 4;
    kern_offset = (setup_sects + 1) * 512U;
    if (kern_offset >= img_size) {
        printf("bzImage truncated (offset %#x >= size %#lx)\n",
               kern_offset, (unsigned long)img_size);
        return;
    }
    kern_size = (uint32_t)(img_size - kern_offset);

    if (hdr.loadflags & LOADFLAG_LOADED_HIGH) {
        kern_addr = hdr.code32_start ? hdr.code32_start : 0x100000U;
    } else {
        kern_addr = 0x1000U;
    }

    printf("Found Linux%s (protocol %d.%02d, %s",
           (hdr.version >= 0x20c && (hdr.xloadflags & 1)) ? " x86-64" : " x86",
           hdr.version >> 8, hdr.version & 0xff,
           (hdr.loadflags & LOADFLAG_LOADED_HIGH) ? "bzImage" : "zImage");
    if (hdr.kernel_version) {
        size_t kv_off = (size_t)hdr.kernel_version + 0x200;
        if (kv_off < kern_offset) {
            char kver[128];
            size_t avail = kern_offset - kv_off;
            if (avail >= sizeof(kver))
                avail = sizeof(kver) - 1;
            memcpy(kver, img + kv_off, avail);
            kver[avail] = '\0';
            printf(", %s", kver);
        }
    }
    printf(")\n");

    /* Build 4096-byte boot_params at 0x90000 */
    params = phys_to_virt(LINUX_PARAM_LOC);
    memset(params, 0, sizeof(*params));

    /* Copy full setup_header verbatim so modern 32-bit/64-bit kernels see all fields */
    hdr_end = 0x202 + img[0x201];
    if (hdr_end < 0x230)
        hdr_end = 0x230;
    if (hdr_end > 0x2d0)
        hdr_end = 0x2d0;
    if (hdr_end > img_size)
        hdr_end = img_size;
    memcpy((uint8_t *)params + 0x1f1, img + 0x1f1, hdr_end - 0x1f1);

    /* Video parameters: forward coreboot linear framebuffer if present,
     * otherwise default to standard 80x25 VGA text mode. */
    if (sys_info.cb.has_fb && sys_info.cb.fb_phys &&
        sys_info.cb.fb_width && sys_info.cb.fb_height) {
        const struct coreboot_info *cb = &sys_info.cb;
        params->orig_video_isVGA = 0x23; /* VIDEO_TYPE_VLFB */
        params->lfb_width = (uint16_t)cb->fb_width;
        params->lfb_height = (uint16_t)cb->fb_height;
        params->lfb_depth = (uint16_t)cb->fb_bpp;
        params->lfb_base = (uint32_t)cb->fb_phys;
        params->lfb_linelength = (uint16_t)cb->fb_stride;
        params->lfb_size = ((cb->fb_stride * cb->fb_height) + 65535U) >> 16;
        params->red_size = cb->fb_red_size;
        params->red_pos = cb->fb_red_pos;
        params->green_size = cb->fb_green_size;
        params->green_pos = cb->fb_green_pos;
        params->blue_size = cb->fb_blue_size;
        params->blue_pos = cb->fb_blue_pos;
    } else {
        params->orig_video_mode = 3;
        params->orig_video_cols = 80;
        params->orig_video_lines = 25;
        params->orig_video_isVGA = 1;
        params->orig_video_points = 16;
    }

    params->hdr.type_of_loader = 0xff;
    params->hdr.code32_start = kern_addr;
    params->hdr.ramdisk_image = 0;
    params->hdr.ramdisk_size = 0;
    if (hdr.version >= 0x201) {
        params->hdr.loadflags |= LOADFLAG_CAN_USE_HEAP;
        params->hdr.heap_end_ptr = 0xe000 - 0x200;
    }

    set_memory_size(params, &sys_info);

    get_chosen_bootargs(bootargs, sizeof(bootargs));
    initrd_file = parse_command_line(bootargs, phys_to_virt(COMMAND_LINE_LOC));
    if (hdr.version >= 0x202) {
        params->hdr.cmd_line_ptr = COMMAND_LINE_LOC;
    } else {
        params->cl_magic = CL_MAGIC_VALUE;
        params->cl_offset = (uint16_t)(COMMAND_LINE_LOC - LINUX_PARAM_LOC);
    }

    /* Relocate protected-mode kernel payload (overlap-safe) */
    debug("Relocating kernel: %u bytes -> %#x\n", kern_size, kern_addr);
    memmove(phys_to_virt(kern_addr), img + kern_offset, kern_size);

    kern_end = kern_addr + kern_size;
    if (hdr.version >= 0x20a && hdr.init_size > kern_size) {
        uint32_t init_end = kern_addr + hdr.init_size;
        uint32_t safe_top = (uint32_t)(x86_heap_phys_base ? x86_heap_phys_base
                                                          : virt_to_phys(&_start));
        if (init_end < safe_top)
            kern_end = init_end;
    }

    if (initrd_file) {
        int rc = load_initrd(&hdr, kern_end, params, initrd_file);
        free(initrd_file);
        if (rc != 0)
            return;
    }

    /* Mark image valid for IEEE 1275 `go` */
    PUSH(kern_addr);
    feval("load-state >ls.entry !");
    PUSH(14); /* bzimage */
    feval("load-state >ls.file-type !");
    PUSH(LINUX_PARAM_LOC);
    feval("load-state >ls.param !");
    feval("1 state-valid !");
}

unsigned int x86_bzimage_go(void)
{
    uint32_t entry, param;

    feval("load-state >ls.entry @");
    entry = (uint32_t)POP();
    feval("load-state >ls.param @");
    param = (uint32_t)POP();

    hardware_setup();
    return start_linux(entry, phys_to_virt(param));
}
