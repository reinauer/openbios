/*
 *   derived from mol/mol.c,
 *   Copyright (C) 2003, 2004 Samuel Rydh (samuel@ibrium.se)
 *
 *   This program is free software; you can redistribute it and/or
 *   modify it under the terms of the GNU General Public License
 *   version 2
 *
 */

#include "config.h"
#include "arch/common/nvram.h"
#include "packages/nvram.h"
#include "libopenbios/bindings.h"
#include "libc/byteorder.h"
#include "libc/vsprintf.h"

#include "drivers/drivers.h"
#include "macio.h"
#include "escc.h"
#include "drivers/pci.h"

#define OW_IO_NVRAM_SIZE   0x00020000
#define OW_IO_NVRAM_OFFSET 0x00060000
#define OW_IO_NVRAM_SHIFT  4

#define NW_IO_NVRAM_SIZE   0x00004000
#define NW_IO_NVRAM_OFFSET 0xfff04000

#define IO_OPENPIC_SIZE    0x00040000
#define IO_OPENPIC_OFFSET  0x00040000

static char *nvram;

static int macio_nvram_shift(void)
{
	int nvram_flat;

        if (is_oldworld())
                return OW_IO_NVRAM_SHIFT;

	nvram_flat = fw_cfg_read_i32(FW_CFG_PPC_NVRAM_FLAT);
	return nvram_flat ? 0 : 1;
}

int
macio_get_nvram_size(void)
{
	int shift = macio_nvram_shift();
        if (is_oldworld())
                return OW_IO_NVRAM_SIZE >> shift;
        else
                return NW_IO_NVRAM_SIZE >> shift;
}

static unsigned long macio_nvram_offset(void)
{
	unsigned long r;

	/* Hypervisor tells us where NVRAM lies */
	r = fw_cfg_read_i32(FW_CFG_PPC_NVRAM_ADDR);
	if (r)
		return r;

	/* Fall back to hardcoded addresses */
	if (is_oldworld())
		return OW_IO_NVRAM_OFFSET;

	return NW_IO_NVRAM_OFFSET;
}

static unsigned long macio_nvram_size(void)
{
	if (is_oldworld())
		return OW_IO_NVRAM_SIZE;
	else
		return NW_IO_NVRAM_SIZE;
}

void macio_nvram_init(const char *path, phys_addr_t addr)
{
	phandle_t chosen, aliases;
	phandle_t dnode;
	int props[2];
	char buf[64];
        unsigned long nvram_size, nvram_offset;

        nvram_offset = macio_nvram_offset();
        nvram_size = macio_nvram_size();

	nvram = (char*)addr + nvram_offset;
	nvconf_init();
	snprintf(buf, sizeof(buf), "%s", path);
	dnode = nvram_init(buf);
	set_int_property(dnode, "#bytes", arch_nvram_size() );
	props[0] = __cpu_to_be32(nvram_offset);
	props[1] = __cpu_to_be32(nvram_size);
	set_property(dnode, "reg", (char *)&props, sizeof(props));
	set_property(dnode, "device_type", "nvram", 6);
	NEWWORLD(set_property(dnode, "compatible", "nvram,flash", 12));

	chosen = find_dev("/chosen");
	snprintf(buf, sizeof(buf), "%s", get_path_from_ph(dnode));
	push_str(buf);
	fword("open-dev");
	set_int_property(chosen, "nvram", POP());

	aliases = find_dev("/aliases");
	set_property(aliases, "nvram", buf, strlen(buf) + 1);
}

#ifdef DUMP_NVRAM
static void
dump_nvram(void)
{
  int i, j;
  for (i = 0; i < 10; i++)
    {
      for (j = 0; j < 16; j++)
      printk ("%02x ", nvram[(i*16+j)<<4]);
      printk (" ");
      for (j = 0; j < 16; j++)
        if (isprint(nvram[(i*16+j)<<4]))
            printk("%c", nvram[(i*16+j)<<4]);
        else
          printk(".");
      printk ("\n");
      }
}
#endif


void
macio_nvram_put(char *buf)
{
	int i;
        unsigned int it_shift = macio_nvram_shift();

	for (i=0; i < arch_nvram_size(); i++)
		nvram[i << it_shift] = buf[i];
#ifdef DUMP_NVRAM
	printk("new nvram:\n");
	dump_nvram();
#endif
}

void
macio_nvram_get(char *buf)
{
	int i;
        unsigned int it_shift = macio_nvram_shift();

	for (i=0; i< arch_nvram_size(); i++)
                buf[i] = nvram[i << it_shift];

#ifdef DUMP_NVRAM
	printk("current nvram:\n");
	dump_nvram();
#endif
}

static void
openpic_init(const char *path, phys_addr_t addr)
{
        phandle_t dnode;
        int props[2];
        char buf[128];

        fword("new-device");
        push_str("interrupt-controller");
        fword("device-name");

        snprintf(buf, sizeof(buf), "%s/interrupt-controller", path);
        dnode = find_dev(buf);
        set_property(dnode, "device_type", "open-pic", 9);
        set_property(dnode, "compatible", "chrp,open-pic", 14);
        set_property(dnode, "built-in", "", 0);
        props[0] = __cpu_to_be32(IO_OPENPIC_OFFSET);
        props[1] = __cpu_to_be32(IO_OPENPIC_SIZE);
        set_property(dnode, "reg", (char *)&props, sizeof(props));
        set_int_property(dnode, "#interrupt-cells", 2);
        set_int_property(dnode, "#address-cells", 0);
        set_property(dnode, "interrupt-controller", "", 0);
        set_int_property(dnode, "clock-frequency", 4166666);

        fword("finish-device");
}

DECLARE_UNNAMED_NODE(ob_macio, 0, sizeof(int));

/* ( str len -- addr ) */

static void
ob_macio_decode_unit(void *private)
{
	ucell addr;

	const char *arg = pop_fstr_copy();

	addr = strtol(arg, NULL, 16);

	free((char*)arg);

	PUSH(addr);
}

/*  ( addr -- str len ) */

static void
ob_macio_encode_unit(void *private)
{
	char buf[8];

	ucell addr = POP();

	snprintf(buf, sizeof(buf), "%x", addr);

	push_str(buf);
}

static void
ob_macio_dma_alloc(int *idx)
{
    call_parent_method("dma-alloc");
}

static void
ob_macio_dma_free(int *idx)
{
    call_parent_method("dma-free");
}

static void
ob_macio_dma_map_in(int *idx)
{
    call_parent_method("dma-map-in");
}

static void
ob_macio_dma_map_out(int *idx)
{
    call_parent_method("dma-map-out");
}

static void
ob_macio_dma_sync(int *idx)
{
    call_parent_method("dma-sync");
}

NODE_METHODS(ob_macio) = {
        { "decode-unit",	ob_macio_decode_unit	},
        { "encode-unit",	ob_macio_encode_unit	},
        { "dma-alloc",		ob_macio_dma_alloc	},
        { "dma-free",		ob_macio_dma_free		},
        { "dma-map-in",		ob_macio_dma_map_in	},
        { "dma-map-out",	ob_macio_dma_map_out	},
        { "dma-sync",		ob_macio_dma_sync		},
};

void
ob_unin_init(void)
{
        phandle_t dnode;
        int props[2];

        fword("new-device");
        push_str("uni-n");
        fword("device-name");

        dnode = find_dev("/uni-n");
        set_property(dnode, "device_type", "memory-controller", 18);
        set_property(dnode, "compatible", "uni-north", 10);
        set_int_property(dnode, "device-rev", 7);
        props[0] = __cpu_to_be32(0xf8000000);
        props[1] = __cpu_to_be32(0x1000000);
        set_property(dnode, "reg", (char *)&props, sizeof(props));

        fword("finish-device");
}

static void macio_gpio_init(const char *path)
{
    fword("new-device");

    push_str("gpio");
    fword("device-name");

    push_str("gpio");
    fword("device-type");

    PUSH(1);
    fword("encode-int");
    push_str("#address-cells");
    fword("property");

    PUSH(0);
    fword("encode-int");
    push_str("#size-cells");
    fword("property");

    push_str("mac-io-gpio");
    fword("encode-string");
    push_str("compatible");
    fword("property");

    PUSH(0x50);
    fword("encode-int");
    PUSH(0x30);
    fword("encode-int");
    fword("encode+");
    push_str("reg");
    fword("property");

    /* Build the extint-gpio1 for the PMU */
    fword("new-device");
    push_str("extint-gpio1");
    fword("device-name");
    PUSH(0x2f);
    fword("encode-int");
    PUSH(0x1);
    fword("encode-int");
    fword("encode+");
    push_str("interrupts");
    fword("property");
    PUSH(0x9);
    fword("encode-int");
    push_str("reg");
    fword("property");
    push_str("keywest-gpio1");
    fword("encode-string");
    push_str("gpio");
    fword("encode-string");
    fword("encode+");
    push_str("compatible");
    fword("property");
    fword("finish-device");

    /* Build the programmer-switch */
    fword("new-device");
    push_str("programmer-switch");
    fword("device-name");
    push_str("programmer-switch");
    fword("encode-string");
    push_str("device_type");
    fword("property");
    PUSH(0x37);
    fword("encode-int");
    PUSH(0x0);
    fword("encode-int");
    fword("encode+");
    push_str("interrupts");
    fword("property");
    fword("finish-device");

    fword("finish-device");
}

static void
macio_escc_add_channel(const char *path, const char *node, phys_addr_t addr,
                       int esnum)
{
    char buf[64], tty[32];
    phandle_t dnode, aliases;

    cell props[10];
    ucell offset;
    int index;
    int legacy;

    static const int dbdma_offsets[2][2] = {
        { 0x6, 0x7 },
        { 0x4, 0x5 }
    };

    static const int reg_offsets[2][2][3] = {
        {
            { 0x00, 0x10, 0x40 },
            { 0x20, 0x30, 0x50 }
        }, {
            { 0x0, 0x4, 0x8 },
            { 0x2, 0x6, 0xa }
        }
    };

    switch (esnum) {
        case 2: index = 1; legacy = 0; break;
        case 3: index = 0; legacy = 0; break;
        case 4: index = 1; legacy = 1; break;
        case 5: index = 0; legacy = 1; break;
        default: return;
    }

    fword("new-device");

    snprintf(buf, sizeof(buf), "ch-%s", node);
    push_str(buf);
    fword("device-name");

    if (!legacy) {
        aliases = find_dev("/aliases");

        snprintf(buf, sizeof(buf), "%s/ch-%s", path, node);
        OLDWORLD(snprintf(tty, sizeof(tty), "tty%s", node));
        OLDWORLD(set_property(aliases, tty, buf, strlen(buf) + 1));
        snprintf(tty, sizeof(tty), "scc%s", node);
        set_property(aliases, tty, buf, strlen(buf) + 1);
    }

    dnode = get_cur_dev();
    set_property(dnode, "device_type", "serial", strlen("serial") + 1);

    snprintf(buf, sizeof(buf), "chrp,es%d", esnum);
    set_property(dnode, "compatible", buf, 9);

    offset = legacy ? IO_ESCC_LEGACY_OFFSET : IO_ESCC_OFFSET;

    props[0] = offset + reg_offsets[legacy][index][0];
    props[1] = 0x1;
    props[2] = offset + reg_offsets[legacy][index][1];
    props[3] = 0x1;
    props[4] = offset + reg_offsets[legacy][index][2];
    props[5] = 0x1;
    props[6] = 0x8000 + dbdma_offsets[index][0] * 0x100;
    props[7] = 0x100;
    props[8] = 0x8000 + dbdma_offsets[index][1] * 0x100;
    props[9] = 0x100;
    set_property(dnode, "reg", (char *)&props, 10 * sizeof(cell));

    set_int_property(dnode, "address",
                     addr + offset + reg_offsets[legacy][index][0]);

    props[0] = addr + offset + reg_offsets[legacy][index][0];
    OLDWORLD(set_property(dnode, "AAPL,address",
            (char *)&props, 1 * sizeof(cell)));

    props[0] = 0x10 - index;
    OLDWORLD(set_property(dnode, "AAPL,interrupts",
            (char *)&props, 1 * sizeof(cell)));

    props[0] = (0x24) + index;
    props[1] = 0x1;
    props[2] = dbdma_offsets[index][0];
    props[3] = 0x0;
    props[4] = dbdma_offsets[index][1];
    props[5] = 0x0;
    NEWWORLD(set_property(dnode, "interrupts",
             (char *)&props, 6 * sizeof(cell)));

    set_int_property(dnode, "slot-names", 0);

    feval("\" escc\" eval-fcode-module");

    fword("finish-device");
}

static void
macio_escc_init(const char *path, phys_addr_t addr)
{
    char buf[64];
    int props[2];
    phandle_t dnode;

    fword("new-device");

    push_str("escc");
    fword("device-name");

    dnode = get_cur_dev();
    set_int_property(dnode, "#address-cells", 1);
    props[0] = __cpu_to_be32(IO_ESCC_OFFSET);
    props[1] = __cpu_to_be32(IO_ESCC_SIZE);
    set_property(dnode, "reg", (char *)&props, sizeof(props));
    set_property(dnode, "device_type", "escc", strlen("escc") + 1);
    set_property(dnode, "compatible", "escc\0CHRP,es0", 14);
    set_property(dnode, "ranges", "", 0);
    fword("is-open");

    snprintf(buf, sizeof(buf), "%s/escc", path);
    macio_escc_add_channel(buf, "a", addr, 2);
    macio_escc_add_channel(buf, "b", addr, 3);

    fword("finish-device");

#if defined(CONFIG_DEBUG_CONSOLE_SERIAL) && defined(CONFIG_PPC)
    escc_set_early_base((uintptr_t)addr + IO_ESCC_OFFSET +
                        (CONFIG_SERIAL_PORT ? 0 : 0x20));
#endif

    fword("new-device");

    push_str("escc-legacy");
    fword("device-name");

    dnode = get_cur_dev();
    set_int_property(dnode, "#address-cells", 1);
    props[0] = __cpu_to_be32(IO_ESCC_LEGACY_OFFSET);
    props[1] = __cpu_to_be32(IO_ESCC_LEGACY_SIZE);
    set_property(dnode, "reg", (char *)&props, sizeof(props));
    set_property(dnode, "device_type", "escc-legacy", strlen("escc-legacy") + 1);
    set_property(dnode, "compatible", "chrp,es1", 9);
    set_property(dnode, "ranges", "", 0);
    fword("is-open");

    snprintf(buf, sizeof(buf), "%s/escc-legacy", path);
    macio_escc_add_channel(buf, "a", addr, 4);
    macio_escc_add_channel(buf, "b", addr, 5);

    fword("finish-device");
}

static void
macio_probe_ide_channels(phys_addr_t addr, int nb_channels)
{
#ifdef CONFIG_DRIVER_IDE
    int i;
    u32 props[8];
    phandle_t dnode;

    for (i = 0; i < nb_channels; i++) {
        fword("new-device");
        dnode = get_cur_dev();

        push_str("ata-3");
        fword("device-name");
        push_str("ide");
        fword("device-type");

        set_int_property(dnode, "#address-cells", 1);
        set_int_property(dnode, "#size-cells", 0);
        set_property(dnode, "compatible",
                     (is_oldworld() ? "heathrow-ata" : "keylargo-ata"), 13);
        set_property(dnode, "model", (i == 0 ? "ata-3" : "ata-4"), 6);
        set_property(dnode, "AAPL,connector", "ata", 4);
        set_int_property(dnode, "mmio?", 1);
        set_int_property(dnode, "reg-shift", 4);
        set_int_property(dnode, "AAPL,bus-id", i);

        props[0] = 0x00000526;
        props[1] = 0x00000085;
        props[2] = 0x00000025;
        props[3] = 0x00000025;
        props[4] = 0x00000025;
        props[5] = 0x00000000;
        props[6] = 0x00000000;
        props[7] = 0x00000000;
        set_property(dnode, "AAPL,pio-timing",
                     (char *)props, 8 * sizeof(props[0]));

        if (i == 0) {
            props[0] = 0x0000000d;
            props[2] = 0x00000002;
        } else {
            props[0] = 0x0000000e;
            props[2] = 0x00000003;
        }
        props[1] = 0x00000001;
        props[3] = 0x00000000;
        NEWWORLD(set_property(dnode, "interrupts",
                              (char *)props, 4 * sizeof(props[0])));
        NEWWORLD(set_int_property(dnode, "#interrupt-cells", 2));
        props[1] = props[2];
        OLDWORLD(set_property(dnode, "AAPL,interrupts",
                              (char *)props, 2 * sizeof(props[0])));

        props[0] = 0x00020000 + i * 0x00001000;
        props[1] = 0x00001000;
        props[2] = 0x00008b00 + i * 0x0200;
        props[3] = 0x0200;
        set_property(dnode, "reg", (char *)props, 4 * sizeof(props[0]));

        set_int_property(dnode, "address",
                         addr + 0x00020000 + i * 0x00001000);
        props[0] = addr + 0x00020000 + i * 0x00001000;
        props[1] = addr + 0x00008b00 + i * 0x0200;
        OLDWORLD(set_property(dnode, "AAPL,address",
                              (char *)props, 2 * sizeof(props[0])));

        feval("\" (ide-probe-chan)\" $find if execute else 2drop "
              "\" ide\" eval-fcode-module then");
        fword("finish-device");
    }
#endif
}

static void
macio_cuda_init(phys_addr_t addr)
{
    phandle_t ph;
    u32 props[2];

    fword("new-device");
    ph = get_cur_dev();

    push_str("via-cuda");
    fword("device-name");
    push_str("via-cuda");
    fword("device-type");
    set_property(ph, "compatible", "cuda", 5);
    set_int_property(ph, "#address-cells", 1);
    set_int_property(ph, "#size-cells", 0);

    props[0] = __cpu_to_be32(0x00016000);
    props[1] = __cpu_to_be32(0x00002000);
    set_property(ph, "reg", (char *)props, sizeof(props));
    set_int_property(ph, "address", addr + 0x00016000);

    props[0] = __cpu_to_be32(0x19);
    props[1] = __cpu_to_be32(0);
    NEWWORLD(set_property(ph, "interrupts", (char *)props, sizeof(props)));
    NEWWORLD(set_int_property(ph, "#interrupt-cells", 2));
    OLDWORLD(set_int_property(ph, "AAPL,interrupts", 0x12));

    feval("\" cuda\" eval-fcode-module");
    fword("finish-device");
}

static void
macio_pmu_init(phys_addr_t addr)
{
    phandle_t ph;
    u32 props[2];

    fword("new-device");
    ph = get_cur_dev();

    push_str("via-pmu");
    fword("device-name");
    push_str("via-pmu");
    fword("device-type");
    set_property(ph, "compatible", "pmu", 4);
    set_int_property(ph, "#address-cells", 1);
    set_int_property(ph, "#size-cells", 0);

    props[0] = __cpu_to_be32(0x00016000);
    props[1] = __cpu_to_be32(0x00002000);
    set_property(ph, "reg", (char *)props, sizeof(props));
    set_int_property(ph, "address", addr + 0x00016000);

    props[0] = __cpu_to_be32(0x19);
    props[1] = __cpu_to_be32(1);
    set_property(ph, "interrupts", (char *)props, sizeof(props));
    set_int_property(ph, "pmu-version", 0xd0330c);

    feval("\" pmu\" eval-fcode-module");
    fword("finish-device");
}

void
ob_macio_heathrow_init(const char *path, phys_addr_t addr)
{
    phandle_t aliases;

    BIND_NODE_METHODS(get_cur_dev(), ob_macio);

    macio_cuda_init(addr);
    macio_nvram_init(path, addr);
    macio_escc_init(path, addr);
    macio_probe_ide_channels(addr, 2);

    aliases = find_dev("/aliases");
    set_property(aliases, "mac-io", path, strlen(path) + 1);
}

void
ob_macio_keylargo_init(const char *path, phys_addr_t addr)
{
    phandle_t aliases;

    BIND_NODE_METHODS(get_cur_dev(), ob_macio);

    if (has_pmu()) {
        macio_gpio_init(path);
        macio_pmu_init(addr);
    } else {
        macio_cuda_init(addr);
    }

    macio_escc_init(path, addr);
    macio_probe_ide_channels(addr, 2);
    openpic_init(path, addr);

    aliases = find_dev("/aliases");
    set_property(aliases, "mac-io", path, strlen(path) + 1);
}
