/*
 * Modern coreboot table ABI definitions (CB_* tags & structs)
 *
 * Derived from coreboot commonlib/coreboot_tables.h and libpayload
 * coreboot_tables.h (GPL-2.0-only / BSD-3-Clause).
 */

#ifndef _H_LIBOPENBIOS_COREBOOT_TABLES
#define _H_LIBOPENBIOS_COREBOOT_TABLES

#include "asm/types.h"

enum {
	CB_TAG_UNUSED               = 0x0000,
	CB_TAG_MEMORY               = 0x0001,
	CB_TAG_HWRPB                = 0x0002,
	CB_TAG_MAINBOARD            = 0x0003,
	CB_TAG_VERSION              = 0x0004,
	CB_TAG_EXTRA_VERSION        = 0x0005,
	CB_TAG_BUILD                = 0x0006,
	CB_TAG_COMPILE_TIME         = 0x0007,
	CB_TAG_COMPILE_BY           = 0x0008,
	CB_TAG_COMPILE_HOST         = 0x0009,
	CB_TAG_COMPILE_DOMAIN       = 0x000a,
	CB_TAG_COMPILER             = 0x000b,
	CB_TAG_LINKER               = 0x000c,
	CB_TAG_ASSEMBLER            = 0x000d,
	CB_TAG_SERIAL               = 0x000f,
	CB_TAG_CONSOLE              = 0x0010,
	CB_TAG_FORWARD              = 0x0011,
	CB_TAG_FRAMEBUFFER          = 0x0012,
	CB_TAG_GPIO                 = 0x0013,
	CB_TAG_TIMESTAMPS           = 0x0016,
	CB_TAG_CBMEM_CONSOLE        = 0x0017,
	CB_TAG_MRC_CACHE            = 0x0018,
	CB_TAG_VBNV                 = 0x0019,
	CB_TAG_X86_ROM_MTRR         = 0x0021,
	CB_TAG_DMA                  = 0x0022,
	CB_TAG_RAM_OOPS             = 0x0023,
	CB_TAG_ACPI_GNVS            = 0x0024,
	CB_TAG_VERSION_TIMESTAMP    = 0x0026,
	CB_TAG_SPI_FLASH            = 0x0029,
	CB_TAG_SERIALNO             = 0x002a,
	CB_TAG_VPD                  = 0x002c,
	CB_TAG_BOOT_MEDIA_PARAMS    = 0x0030,
	CB_TAG_CBMEM_ENTRY          = 0x0031,
	CB_TAG_TSC_INFO             = 0x0032,
	CB_TAG_MAC_ADDRS            = 0x0033,
	CB_TAG_MMC_INFO             = 0x0035,
	CB_TAG_FMAP                 = 0x0037,
	CB_TAG_SMMSTOREV2           = 0x0039,
	CB_TAG_BOARD_CONFIG         = 0x0040,
	CB_TAG_ACPI_CNVS            = 0x0041,
	CB_TAG_ACPI_RSDP            = 0x0043,
	CB_TAG_PCIE                 = 0x0044,
	CB_TAG_CFR_ROOT             = 0x0047,
	CB_TAG_TPM_FIFO			= 0x004c,
	CB_TAG_CMOS_OPTION_TABLE    = 0x00c8,
};

#define CB_ENTRY_ALIGN 4
typedef uint64_t cb_uint64_t __attribute__((aligned(CB_ENTRY_ALIGN)));

struct cb_header {
	uint8_t  signature[4]; /* "LBIO" */
	uint32_t header_bytes;
	uint32_t header_checksum;
	uint32_t table_bytes;
	uint32_t table_checksum;
	uint32_t table_entries;
};

struct cb_record {
	uint32_t tag;
	uint32_t size;
};

#define CB_MEM_RAM           1
#define CB_MEM_RESERVED      2
#define CB_MEM_ACPI          3
#define CB_MEM_NVS           4
#define CB_MEM_UNUSABLE      5
#define CB_MEM_VENDOR_RSVD   6
#define CB_MEM_TABLE         16
#define CB_MEM_SOFT_RESERVED 0xefffffff

struct cb_memory_range {
	cb_uint64_t start;
	cb_uint64_t size;
	uint32_t    type;
};

struct cb_memory {
	uint32_t tag;
	uint32_t size;
	struct cb_memory_range map[];
};

struct cb_forward {
	uint32_t    tag;
	uint32_t    size;
	cb_uint64_t forward;
};

struct cb_mainboard {
	uint32_t tag;
	uint32_t size;
	uint8_t  vendor_idx;
	uint8_t  part_number_idx;
	uint8_t  strings[];
};

struct cb_string {
	uint32_t tag;
	uint32_t size;
	uint8_t  string[];
};

#define CB_SERIAL_TYPE_IO_MAPPED     1
#define CB_SERIAL_TYPE_MEMORY_MAPPED 2

struct cb_serial {
	uint32_t    tag;
	uint32_t    size;
	uint32_t    type;
	uint32_t    baseaddr_deprecated;
	uint32_t    baud;
	uint32_t    regwidth;
	uint32_t    input_hertz;
	cb_uint64_t baseaddr;
};

struct cb_framebuffer {
	uint32_t    tag;
	uint32_t    size;
	cb_uint64_t physical_address;
	uint32_t    x_resolution;
	uint32_t    y_resolution;
	uint32_t    bytes_per_line;
	uint8_t     bits_per_pixel;
	uint8_t     red_mask_pos;
	uint8_t     red_mask_size;
	uint8_t     green_mask_pos;
	uint8_t     green_mask_size;
	uint8_t     blue_mask_pos;
	uint8_t     blue_mask_size;
	uint8_t     reserved_mask_pos;
	uint8_t     reserved_mask_size;
	uint8_t     orientation;
	uint8_t     flags;
	uint8_t     pad;
};

/* A TPM on an I2C bus can tell with a bit in an I/O port that it is ready.
 * Writing the bit clears it. */
#define CB_TPM_FIFO_I2C		1
#define CB_TPM_READY_IO		1

/* Flash that only the code in system management mode can write to */
struct cb_smmstore {
	uint32_t tag;
	uint32_t size;
	uint32_t num_blocks;
	uint32_t block_size;
	uint32_t mmap_low;
	uint32_t com_buffer;
	uint32_t com_buffer_size;
	uint8_t apm_cmd;
	uint8_t unused[3];
};

struct cb_tpm_fifo {
	uint32_t tag;
	uint32_t size;
	uint8_t link;
	uint8_t controller;
	uint8_t ready;
	uint8_t reserved;
	uint32_t mmio[2];
	uint32_t device;
	uint32_t ready_addr;
	uint32_t ready_mask;
};

struct cb_cbmem_ref {
	uint32_t    tag;
	uint32_t    size;
	cb_uint64_t cbmem_addr;
};

struct cb_mac_address {
	uint8_t mac_addr[6];
	uint8_t pad[2];
};

struct cb_macs {
	uint32_t tag;
	uint32_t size;
	uint32_t count;
	struct cb_mac_address mac_addrs[];
};

struct cb_pcie {
	uint32_t    tag;
	uint32_t    size;
	cb_uint64_t ctrl_base;
};

struct cb_tsc_info {
	uint32_t tag;
	uint32_t size;
	uint32_t freq_khz;
};

/* Parsed coreboot payload metadata */
struct cb_boot_media_params {
	uint32_t tag;
	uint32_t size;
	cb_uint64_t fmap_offset;
	cb_uint64_t cbfs_offset;
	cb_uint64_t cbfs_size;
	cb_uint64_t boot_media_size;
};

struct cb_flash_window {
	uint32_t flash_base;
	uint32_t host_base;
	uint32_t size;
};

struct cb_spi_flash {
	uint32_t tag;
	uint32_t size;
	uint32_t flash_size;
	uint32_t sector_size;
	uint8_t erase_cmd;
	uint8_t flags;
	uint16_t reserved;
	uint32_t window_count;
	struct cb_flash_window windows[];
};

struct coreboot_info {
	int present;

	const char *vendor;
	const char *part_number;
	const char *version;
	const char *extra_version;
	const char *serialno;

	int      has_serial;
	uint32_t serial_type;
	uint64_t serial_base;
	uint32_t serial_baud;
	uint32_t serial_regwidth;
	uint32_t serial_input_hertz;

	int      has_fb;
	uint64_t fb_phys;
	uint32_t fb_width;
	uint32_t fb_height;
	uint32_t fb_stride;
	uint8_t  fb_bpp;
	uint8_t  fb_red_pos;
	uint8_t  fb_red_size;
	uint8_t  fb_green_pos;
	uint8_t  fb_green_size;
	uint8_t  fb_blue_pos;
	uint8_t  fb_blue_size;

	int     has_mac;
	uint8_t mac_addr[6];

	uint64_t cbmem_console;
	uint64_t timestamps;
	uint64_t acpi_rsdp;
	uint64_t options;
	uint32_t tpm_ready_port;	/* tells when the TPM is ready */
	struct cb_smmstore smmstore;	/* size is 0 if it is not there */
	uint32_t tpm_ready_mask;
	uint64_t pcie_ecam_base;
	uint32_t tsc_khz;

	uint32_t flash_size;		/* of the boot medium, 0: unknown */
	uint32_t fmap_offset;		/* in the boot medium */
	uint32_t flash_erase_size;
	uint8_t  flash_erase_command;
	/* Where a part of the boot medium can be read in memory */
	uint32_t window_offset;
	uint32_t window_size;
	uint64_t window_phys;
};

struct sys_info;
int  coreboot_parse_table(const void *table_addr, struct sys_info *info);
void collect_coreboot_info(struct sys_info *info);
void coreboot_dt_init(const struct sys_info *info);

#endif /* _H_LIBOPENBIOS_COREBOOT_TABLES */
