/*
 * Modern coreboot table parser and Open Firmware device-tree integration
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "sysinclude.h"

#ifndef offsetof
#define offsetof(type, member) __builtin_offsetof(type, member)
#endif
#include "asm/types.h"
#include "asm/io.h"
#include "libc/string.h"
#include "libc/vsprintf.h"
#include "libopenbios/bindings.h"
#include "libopenbios/coreboot_tables.h"
#include "libopenbios/ipchecksum.h"
#include "libopenbios/sys_info.h"

#ifdef CONFIG_DEBUG_BOOT
#define debug printk
#else
#define debug(x...)
#endif

#define CB_MAX_FORWARD_DEPTH 4

static int validate_cb_header(const struct cb_header *head)
{
	const unsigned char *base = (const unsigned char *)head;
	const unsigned char *rec_ptr, *rec_end;
	uint32_t count = 0;

	if (!head)
		return 0;
	if (head->signature[0] != 'L' || head->signature[1] != 'B' ||
	    head->signature[2] != 'I' || head->signature[3] != 'O')
		return 0;
	if (head->header_bytes != sizeof(*head))
		return 0;
	if (ipchksum((const uint16_t *)head, sizeof(*head)) != 0)
		return 0;
	if (ipchksum((const uint16_t *)(base + sizeof(*head)),
		     head->table_bytes) != head->table_checksum)
		return 0;

	rec_ptr = base + sizeof(*head);
	rec_end = rec_ptr + head->table_bytes;
	while (rec_ptr + sizeof(struct cb_record) <= rec_end) {
		const struct cb_record *rec = (const struct cb_record *)rec_ptr;
		if (rec->size < sizeof(struct cb_record))
			return 0;
		if (rec_ptr + rec->size > rec_end)
			return 0;
		count++;
		rec_ptr += rec->size;
	}
	if (count != head->table_entries)
		return 0;

	return 1;
}

static void parse_cb_memory(const struct cb_memory *cbmem, struct sys_info *info)
{
	size_t body, count, i;

	if (cbmem->size < sizeof(*cbmem))
		return;
	body = cbmem->size - sizeof(*cbmem);
	count = body / sizeof(struct cb_memory_range);
	if (!count)
		return;

	info->n_memranges = 0;
	for (i = 0; i < count; i++) {
		debug("cb mem: %#016llx %#016llx type %u\n",
		      (unsigned long long)cbmem->map[i].start,
		      (unsigned long long)cbmem->map[i].size,
		      (unsigned int)cbmem->map[i].type);
		memmap_add(info, cbmem->map[i].start, cbmem->map[i].size,
			   memmap_e820_type(cbmem->map[i].type));
	}
}

static const char *copy_cb_cstr(const uint8_t *buf, size_t maxlen)
{
	size_t len = 0;
	char *out;

	while (len < maxlen && buf[len] != '\0')
		len++;
	out = malloc(len + 1);
	if (!out)
		return NULL;
	memcpy(out, buf, len);
	out[len] = '\0';
	return out;
}

static int parse_cb_table_depth(const struct cb_header *head,
				struct sys_info *info, int depth)
{
	const unsigned char *base, *rec_ptr, *rec_end;
	struct coreboot_info *cb = &info->cb;

	if (depth > CB_MAX_FORWARD_DEPTH || !validate_cb_header(head))
		return 0;

	base = (const unsigned char *)head;
	rec_ptr = base + sizeof(*head);
	rec_end = rec_ptr + head->table_bytes;

	while (rec_ptr + sizeof(struct cb_record) <= rec_end) {
		const struct cb_record *rec = (const struct cb_record *)rec_ptr;

		switch (rec->tag) {
		case CB_TAG_FORWARD:
			if (rec->size >= sizeof(struct cb_forward)) {
				const struct cb_forward *fwd =
					(const struct cb_forward *)rec;
				const void *target =
					phys_to_virt((uintptr_t)fwd->forward);
				debug("coreboot: following CB_TAG_FORWARD -> %#llx\n",
				      (unsigned long long)fwd->forward);
				return parse_cb_table_depth(
					(const struct cb_header *)target,
					info, depth + 1);
			}
			return 0;

		case CB_TAG_MEMORY:
			parse_cb_memory((const struct cb_memory *)rec, info);
			break;

		case CB_TAG_MAINBOARD:
			if (rec->size > sizeof(struct cb_mainboard)) {
				const struct cb_mainboard *mb =
					(const struct cb_mainboard *)rec;
				size_t slen = rec->size - sizeof(*mb);
				if (mb->vendor_idx < slen)
					cb->vendor = copy_cb_cstr(
						mb->strings + mb->vendor_idx,
						slen - mb->vendor_idx);
				if (mb->part_number_idx < slen)
					cb->part_number = copy_cb_cstr(
						mb->strings + mb->part_number_idx,
						slen - mb->part_number_idx);
			}
			break;

		case CB_TAG_VERSION:
			if (rec->size > sizeof(struct cb_string)) {
				const struct cb_string *s =
					(const struct cb_string *)rec;
				cb->version = copy_cb_cstr(
					s->string, rec->size - sizeof(*s));
			}
			break;

		case CB_TAG_EXTRA_VERSION:
			if (rec->size > sizeof(struct cb_string)) {
				const struct cb_string *s =
					(const struct cb_string *)rec;
				cb->extra_version = copy_cb_cstr(
					s->string, rec->size - sizeof(*s));
			}
			break;

		case CB_TAG_SERIALNO:
			if (rec->size > sizeof(struct cb_string)) {
				const struct cb_string *s =
					(const struct cb_string *)rec;
				cb->serialno = copy_cb_cstr(
					s->string, rec->size - sizeof(*s));
			}
			break;

		case CB_TAG_SERIAL:
			if (rec->size >= offsetof(struct cb_serial, baseaddr)) {
				const struct cb_serial *ser =
					(const struct cb_serial *)rec;
				cb->has_serial = 1;
				cb->serial_type = ser->type;
				cb->serial_baud = ser->baud;
				cb->serial_regwidth = ser->regwidth;
				cb->serial_input_hertz = ser->input_hertz;
				if (rec->size >= sizeof(struct cb_serial) &&
				    ser->baseaddr)
					cb->serial_base = ser->baseaddr;
				else
					cb->serial_base = ser->baseaddr_deprecated;
			}
			break;

		case CB_TAG_FRAMEBUFFER:
			if (rec->size >= offsetof(struct cb_framebuffer, orientation)) {
				const struct cb_framebuffer *fb =
					(const struct cb_framebuffer *)rec;
				cb->has_fb = 1;
				cb->fb_phys = fb->physical_address;
				cb->fb_width = fb->x_resolution;
				cb->fb_height = fb->y_resolution;
				cb->fb_stride = fb->bytes_per_line;
				cb->fb_bpp = fb->bits_per_pixel;
				cb->fb_red_pos = fb->red_mask_pos;
				cb->fb_red_size = fb->red_mask_size;
				cb->fb_green_pos = fb->green_mask_pos;
				cb->fb_green_size = fb->green_mask_size;
				cb->fb_blue_pos = fb->blue_mask_pos;
				cb->fb_blue_size = fb->blue_mask_size;
			}
			break;

		case CB_TAG_CBMEM_CONSOLE:
			if (rec->size >= sizeof(struct cb_cbmem_ref)) {
				const struct cb_cbmem_ref *ref =
					(const struct cb_cbmem_ref *)rec;
				cb->cbmem_console = ref->cbmem_addr;
			}
			break;

		case CB_TAG_TIMESTAMPS:
			if (rec->size >= sizeof(struct cb_cbmem_ref)) {
				const struct cb_cbmem_ref *ref =
					(const struct cb_cbmem_ref *)rec;
				cb->timestamps = ref->cbmem_addr;
			}
			break;

		case CB_TAG_ACPI_RSDP:
			if (rec->size >= sizeof(struct cb_cbmem_ref)) {
				const struct cb_cbmem_ref *ref =
					(const struct cb_cbmem_ref *)rec;
				cb->acpi_rsdp = ref->cbmem_addr;
			}
			break;

		case CB_TAG_MAC_ADDRS:
			if (rec->size >= sizeof(struct cb_macs) +
					 sizeof(struct cb_mac_address)) {
				const struct cb_macs *macs =
					(const struct cb_macs *)rec;
				if (macs->count > 0) {
					cb->has_mac = 1;
					memcpy(cb->mac_addr,
					       macs->mac_addrs[0].mac_addr, 6);
				}
			}
			break;

		case CB_TAG_PCIE:
			if (rec->size >= sizeof(struct cb_pcie)) {
				const struct cb_pcie *pcie =
					(const struct cb_pcie *)rec;
				cb->pcie_ecam_base = pcie->ctrl_base;
			}
			break;

		case CB_TAG_TSC_INFO:
			if (rec->size >= sizeof(struct cb_tsc_info)) {
				const struct cb_tsc_info *tsc =
					(const struct cb_tsc_info *)rec;
				cb->tsc_khz = tsc->freq_khz;
			}
			break;

		case CB_TAG_BOOT_MEDIA_PARAMS:
			if (rec->size >= sizeof(struct cb_boot_media_params)) {
				const struct cb_boot_media_params *media =
					(const struct cb_boot_media_params *)rec;
				if (media->boot_media_size <= 0x80000000 &&
				    media->fmap_offset < media->boot_media_size) {
					cb->flash_size = media->boot_media_size;
					cb->fmap_offset = media->fmap_offset;
				}
			}
			break;

		case CB_TAG_SPI_FLASH:
			if (rec->size >= offsetof(struct cb_spi_flash, window_count)) {
				const struct cb_spi_flash *flash =
					(const struct cb_spi_flash *)rec;
				cb->flash_erase_size = flash->sector_size;
				cb->flash_erase_command = flash->erase_cmd;
				/* The last window has the flash map and CBFS */
				if (rec->size >= sizeof(*flash) &&
				    flash->window_count &&
				    flash->window_count <=
				    (rec->size - sizeof(*flash)) /
				    sizeof(flash->windows[0])) {
					const struct cb_flash_window *w =
						&flash->windows[flash->window_count - 1];
					cb->window_offset = w->flash_base;
					cb->window_size = w->size;
					cb->window_phys = w->host_base;
				}
			}
			break;

		case CB_TAG_TPM_FIFO:
			if (rec->size >= sizeof(struct cb_tpm_fifo)) {
				const struct cb_tpm_fifo *tpm =
					(const struct cb_tpm_fifo *)rec;
				if (tpm->link == CB_TPM_FIFO_I2C &&
				    tpm->ready == CB_TPM_READY_IO) {
					cb->tpm_ready_port = tpm->ready_addr;
					cb->tpm_ready_mask = tpm->ready_mask;
				}
			}
			break;

		case CB_TAG_SMMSTOREV2: {
			const struct cb_smmstore *s =
				(const struct cb_smmstore *)rec;

			if (rec->size >= sizeof(*s) && s->com_buffer &&
			    s->com_buffer_size >= s->block_size)
				cb->smmstore = *s;
			break;
		}

		case CB_TAG_CFR_ROOT:
			/* The setup screen reads the records of the options */
			cb->options = virt_to_phys((void *)(uintptr_t)rec);
			break;

		default:
			break;
		}

		rec_ptr += rec->size;
	}

#ifdef CONFIG_X86
	/* PCs have the last 16 MiB of the flash below 4 GiB */
	if (!cb->window_size && cb->flash_size) {
		cb->window_size = cb->flash_size < 0x1000000 ?
				  cb->flash_size : 0x1000000;
		cb->window_offset = cb->flash_size - cb->window_size;
		cb->window_phys = 0x100000000ULL - cb->window_size;
	}
#endif
	cb->present = 1;
	info->firmware = "coreboot";
	return 1;
}

int coreboot_parse_table(const void *table_addr, struct sys_info *info)
{
	return parse_cb_table_depth((const struct cb_header *)table_addr,
				    info, 0);
}

#ifdef CONFIG_X86
static const struct cb_header *find_cb_table(const void *start, const void *end)
{
	const unsigned char *ptr;

	for (ptr = (const unsigned char *)start;
	     ptr + sizeof(struct cb_header) <= (const unsigned char *)end;
	     ptr += 16) {
		const struct cb_header *head = (const struct cb_header *)ptr;
		if (validate_cb_header(head))
			return head;
	}
	return NULL;
}
#endif

void collect_coreboot_info(struct sys_info *info)
{
	const struct cb_header *table = NULL;

	debug("Searching for coreboot tables...\n");

	/* Direct table pointer passed by bootloader/coreboot (ARM/RISC-V/etc.) */
	if (info->boot_arg) {
		const void *cand = phys_to_virt(info->boot_arg);
		if (validate_cb_header((const struct cb_header *)cand))
			table = (const struct cb_header *)cand;
	}

#ifdef CONFIG_X86
	if (!table)
		table = find_cb_table(phys_to_virt(0x00000),
				      phys_to_virt(0x01000));
	if (!table)
		table = find_cb_table(phys_to_virt(0xf0000),
				      phys_to_virt(0x100000));
#endif

	if (!table)
		return;

	debug("Found coreboot table at %p\n", table);
	coreboot_parse_table(table, info);
}

void coreboot_dt_init(const struct sys_info *info)
{
	const struct coreboot_info *cb = &info->cb;
	phandle_t root, openprom;
	char buf[128];

	if (!cb->present)
		return;

	/* coreboot has assigned all PCI resources */
	feval("true to keep-pci-allocation?");

	root = find_dev("/");
	if (root) {
		if (cb->vendor && cb->part_number) {
			snprintf(buf, sizeof(buf), "%s,%s",
				 cb->vendor, cb->part_number);
			set_property(root, "model", buf, strlen(buf) + 1);
			snprintf(buf, sizeof(buf), "%s %s",
				 cb->vendor, cb->part_number);
			set_property(root, "banner-name", buf, strlen(buf) + 1);
		}
		if (cb->serialno)
			set_property(root, "serial-number", cb->serialno,
				     strlen(cb->serialno) + 1);
		if (cb->has_mac)
			set_property(root, "local-mac-address",
				     (const char *)cb->mac_addr, 6);
	}

	openprom = find_dev("/openprom");
	if (openprom && cb->version)
		set_property(openprom, "coreboot-version", cb->version,
			     strlen(cb->version) + 1);

	/* Expose coreboot firmware hierarchy under /firmware/coreboot;
	 * drivers/platform/coreboot.fs builds child nodes (framebuffer, cbmem-console,
	 * timestamps, acpi) and registers display + diagnostic commands. */
	if (find_dev("/firmware")) {
		push_str("/firmware");
		fword("find-device");
	} else {
		push_str("/");
		fword("find-device");
		fword("new-device");
		push_str("firmware");
		fword("device-name");
		fword("is-open");
		fword("finish-device");
		push_str("/firmware");
		fword("find-device");
	}

	fword("new-device");
	push_str("coreboot");
	fword("device-name");
	set_property(get_cur_dev(), "compatible", "coreboot", 9);
	if (cb->version)
		set_property(get_cur_dev(), "version", cb->version,
			     strlen(cb->version) + 1);
	if (cb->pcie_ecam_base)
		set_int_property(get_cur_dev(), "pcie-ecam",
				 (ucell)cb->pcie_ecam_base);
	if (cb->tsc_khz)
		set_int_property(get_cur_dev(), "tsc-khz",
				 (ucell)cb->tsc_khz);
	if (cb->cbmem_console) {
		set_int_property(get_cur_dev(), "cbmem-console",
				 (ucell)(uintptr_t)phys_to_virt(cb->cbmem_console));
		set_int_property(get_cur_dev(), "cbmem-console-phys",
				 (ucell)cb->cbmem_console);
	}
	if (cb->timestamps) {
		set_int_property(get_cur_dev(), "timestamps",
				 (ucell)(uintptr_t)phys_to_virt(cb->timestamps));
		set_int_property(get_cur_dev(), "timestamps-phys",
				 (ucell)cb->timestamps);
	}
	if (cb->acpi_rsdp) {
		set_int_property(get_cur_dev(), "acpi-rsdp",
				 (ucell)(uintptr_t)phys_to_virt(cb->acpi_rsdp));
		set_int_property(get_cur_dev(), "acpi-rsdp-phys",
				 (ucell)cb->acpi_rsdp);
	}
	if (cb->tpm_ready_mask) {
		set_int_property(get_cur_dev(), "tpm-ready-port",
				 cb->tpm_ready_port);
		set_int_property(get_cur_dev(), "tpm-ready-mask",
				 cb->tpm_ready_mask);
	}
	if (cb->smmstore.size) {
		set_int_property(get_cur_dev(), "smmstore-blocks",
				 cb->smmstore.num_blocks);
		set_int_property(get_cur_dev(), "smmstore-block-size",
				 cb->smmstore.block_size);
		set_int_property(get_cur_dev(), "smmstore-buffer-phys",
				 cb->smmstore.com_buffer);
		set_int_property(get_cur_dev(), "smmstore-command",
				 cb->smmstore.apm_cmd);
	}
	if (cb->options)
		set_int_property(get_cur_dev(), "options",
				 (ucell)(uintptr_t)phys_to_virt(cb->options));
	if (cb->flash_size) {
		set_int_property(get_cur_dev(), "flash-size", cb->flash_size);
		set_int_property(get_cur_dev(), "fmap-offset", cb->fmap_offset);
	}
	if (cb->flash_erase_size && cb->flash_erase_command) {
		set_int_property(get_cur_dev(), "flash-erase-size",
				 cb->flash_erase_size);
		set_int_property(get_cur_dev(), "flash-erase-command",
				 cb->flash_erase_command);
	}
	if (cb->window_size) {
		set_int_property(get_cur_dev(), "flash-window",
				 (ucell)(uintptr_t)phys_to_virt((uintptr_t)cb->window_phys));
		set_int_property(get_cur_dev(), "flash-window-offset",
				 cb->window_offset);
		set_int_property(get_cur_dev(), "flash-window-size",
				 cb->window_size);
	}
	if (cb->has_fb && cb->fb_phys && cb->fb_width && cb->fb_height) {
		set_int_property(get_cur_dev(), "fb-address",
				 (ucell)(uintptr_t)phys_to_virt(cb->fb_phys));
		set_int_property(get_cur_dev(), "fb-phys-address",
				 (ucell)cb->fb_phys);
		set_int_property(get_cur_dev(), "fb-width", cb->fb_width);
		set_int_property(get_cur_dev(), "fb-height", cb->fb_height);
		set_int_property(get_cur_dev(), "fb-depth", cb->fb_bpp);
		set_int_property(get_cur_dev(), "fb-linebytes", cb->fb_stride);
		set_int_property(get_cur_dev(), "fb-red-mask-pos",
				 cb->fb_red_pos);
		set_int_property(get_cur_dev(), "fb-red-mask-size",
				 cb->fb_red_size);
		set_int_property(get_cur_dev(), "fb-green-mask-pos",
				 cb->fb_green_pos);
		set_int_property(get_cur_dev(), "fb-green-mask-size",
				 cb->fb_green_size);
		set_int_property(get_cur_dev(), "fb-blue-mask-pos",
				 cb->fb_blue_pos);
		set_int_property(get_cur_dev(), "fb-blue-mask-size",
				 cb->fb_blue_size);
	}
	feval("\" eval-fcode-module\" $find");
	if (POP()) {
		ucell xt = POP();
		push_str("coreboot");
		PUSH(xt);
		fword("execute");
	} else {
		POP();
		POP();
	}
	fword("finish-device");

	/* The table does not tell the type of the UART. Boards with another one
	 * do not have the pc-serial driver, and create the node themselves. */
#ifdef CONFIG_DRIVER_PC_SERIAL
	if (cb->has_serial && cb->serial_base) {
		uint32_t shift = 0;

		if (cb->serial_regwidth == 2)
			shift = 1;
		else if (cb->serial_regwidth >= 4)
			shift = 2;

		push_str("/");
		fword("find-device");
		fword("new-device");
		push_str("serial");
		fword("device-name");
		push_str("serial");
		fword("device-type");
		set_int_property(get_cur_dev(), "mmio?",
				 cb->serial_type == CB_SERIAL_TYPE_MEMORY_MAPPED ? 1 : 0);
		if (cb->serial_type == CB_SERIAL_TYPE_MEMORY_MAPPED)
			set_int_property(get_cur_dev(), "address",
					 (ucell)cb->serial_base);
		else
			set_int_property(get_cur_dev(), "io-base",
					 (ucell)cb->serial_base);
		if (shift)
			set_int_property(get_cur_dev(), "reg-shift", shift);
		/* Such registers may not accept accesses of single bytes */
		if (cb->serial_regwidth == 4)
			set_int_property(get_cur_dev(), "reg-io-width", 4);
		if (cb->serial_baud)
			set_int_property(get_cur_dev(), "baud",
					 cb->serial_baud);
		if (cb->serial_input_hertz)
			set_int_property(get_cur_dev(), "clock-frequency",
					 cb->serial_input_hertz);
		feval("\" eval-fcode-module\" $find");
		if (POP()) {
			ucell xt = POP();
			push_str("pc-serial");
			PUSH(xt);
			fword("execute");
		} else {
			POP();
			POP();
		}
		/* This makes it the console */
		feval("active-package get-package-path finish-device "
		      "\" /aliases\" find-device "
		      "encode-string \" ttya\" property");
	}
#endif

	device_end();
}
