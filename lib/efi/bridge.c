/*
 * Connection between the UEFI services and Forth
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 *
 * No other file in this directory calls Forth. Forth exceptions are caught
 * here. Nothing here may run after ExitBootServices().
 */

#include "config.h"
#include "libc/stdlib.h"
#include "libc/string.h"
#include "libc/vsprintf.h"
#include "libopenbios/bindings.h"
#include "libopenbios/efi.h"
#include "libopenbios/pkcs7.h"
#include "efi.h"

void efi_putchar(int c)
{
	PUSH(c);
	eword("emit", 1);
}

int efi_getchar(void)
{
	if (eword("key?", 0) || !POP())
		return -1;
	if (eword("key", 0))
		return -1;
	return POP() & 0xff;
}

uint64_t efi_msecs(void)
{
	if (eword("get-msecs", 0))
		return 0;
	return POP();
}

int efi_secure_wanted(void)
{
	return !eword("secure-boot?", 0) && POP() != 0;
}

/* See drivers/flash/nor-flash.fs */
int efi_settings_lost(void)
{
	feval("\" (nvram-lost?)\" $find if execute else 2drop false then");
	return POP() != 0;
}

#ifdef CONFIG_DRIVER_TPM
int efi_tpm_there(void)
{
	feval("\" (tpm-command)\" $find if drop true else 2drop false then");
	return POP() != 0;
}

/* See drivers/tpm/tpm-fifo.fs */
uint32_t efi_tpm_command(const void *cmd, uint32_t len, void *answer,
			 uint32_t max)
{
	PUSH(pointer2cell(cmd));
	PUSH(len);
	PUSH(pointer2cell(answer));
	PUSH(max);
	if (eword("(tpm-command)", 4))
		return 0;
	return POP();
}

const void *efi_tpm_log(uint32_t *len)
{
	ucell addr;

	if (eword("(tpm-log)", 0))
		return NULL;
	*len = POP();
	addr = POP();
	return *len ? cell2pointer(addr) : NULL;
}

/* Linux looks for the log in the ACPI table first */
void efi_set_tpm_log(const void *log, uint32_t len)
{
	PUSH(pointer2cell(log));
	PUSH(len);
	eword("(tpm-log!)", 2);
}

static void lock_tpm(void)
{
	if (efi_tpm_there())
		eword("(tpm-lock)", 0);
}
#else
static void lock_tpm(void) {}
#endif

/* Read a file from QEMU. The caller frees it. */
void *efi_read_fw_cfg(const char *name, uint32_t *size)
{
	push_str(name);
	if (eword("fw-cfg-read-file", 2) || !POP())
		return NULL;
	*size = POP();
	return cell2pointer(POP());
}

/* See nor-efi-region in drivers/flash/nor-flash.fs. Returns nonzero if there is a
 * place for the variables, but it can not be used. */
int efi_find_flash(struct efi_flash *flash)
{
	uint32_t type;

	feval("\" (efi-flash)\" $find");
	if (!POP()) {
		POP();
		POP();
		return 0;
	}
	POP();
	if (eword("(efi-flash)", 0))
		return -1;
	if (!POP())
		return 0;
	flash->block = POP();
	flash->size = POP();
	flash->offset = POP();
	type = POP();
	flash->regs = POP();
	flash->type = type;
	if (flash->type == EFI_FLASH_SMM) {
		uint32_t store = (type >> 16) * flash->block;

		flash->smi_command = type >> 8;
		flash->buffer = flash->regs;
		flash->offset -= store;
		if (!eword("(efi-append)", 0)) {
			flash->append_size = POP();
			flash->append = POP() - store;
		}
		return 0;
	}
	flash->erase_command = type >> 8;
	flash->bank_width = type >> 8;
	flash->device_width = type >> 16;
	if (flash->type == EFI_FLASH_CFI)
		flash->regs += flash->offset;
	return 0;
}

void efi_quiesce(void)
{
	eword("quiesce", 0);
}

/* Methods of an instance, called with exceptions caught. Returns nonzero if
 * there is no such method or it failed. */
static int call_method(const char *name, unsigned long ih, int nargs)
{
	push_str(name);
	PUSH(ih);
	return eword("$call-method", nargs + 3);
}

int efi_open_next_disk(struct efi_disk_info *info)
{
	phandle_t ph = info->device;
	ihandle_t ih;
	char *name;

	while ((ph = dt_iterate_type(ph, "block"))) {
		/* open-dev takes a path */
		PUSH_ph(ph);
		if (eword("get-package-path", 1))
			continue;
		if (eword("open-dev", 2))
			continue;
		ih = POP_ih();
		if (!ih)
			continue;

		info->device = ph;
		info->disk = ih;
		name = get_property(ph, "name", NULL);
		info->removable = name && !strcmp(name, "cdrom");
		if (!call_method("block-size", ih, 0)) {
			info->block_size = POP();
			if (!call_method("#blocks", ih, 0)) {
				info->blocks = POP();
				if (info->block_size && info->blocks &&
				    info->blocks != (ucell)-1)
					return 1;
			}
		}
		close_dev(ih);
	}
	return 0;
}

static int transfer(const char *method, unsigned long disk, uint64_t block,
		    uint64_t count, const void *buf)
{
	PUSH(pointer2cell(buf));
	PUSH(block);
	PUSH(count);
	if (call_method(method, disk, 3))
		return -1;
	return POP() == count ? 0 : -1;
}

int efi_read_disk(unsigned long disk, uint64_t block, uint64_t count, void *buf)
{
	return transfer("read-blocks", disk, block, count, buf);
}

int efi_write_disk(unsigned long disk, uint64_t block, uint64_t count,
		   const void *buf)
{
	return transfer("write-blocks", disk, block, count, buf);
}

int efi_next_net(struct efi_net_info *info)
{
	phandle_t ph = info->device;

	while ((ph = dt_iterate_type(ph, "network"))) {
		PUSH_ph(ph);
		if (eword("(net-address)", 1) || !POP())
			continue;
		memcpy(info->mac, cell2pointer(POP()), sizeof(info->mac));
		info->device = ph;
		return 1;
	}
	return 0;
}

int efi_net_open(struct efi_net_info *info)
{
	PUSH_ph(info->device);
	if (eword("get-package-path", 1) || eword("open-dev", 2))
		return 0;
	info->net = POP_ih();
	return info->net != 0;
}

void efi_net_close(struct efi_net_info *info)
{
	close_dev(info->net);
	info->net = 0;
}

long efi_net_read(unsigned long net, void *buf, unsigned long size)
{
	PUSH(pointer2cell(buf));
	PUSH(size);
	if (call_method("read", net, 2))
		return -1;
	return (cell)POP();
}

int efi_net_write(unsigned long net, const void *buf, unsigned long size)
{
	PUSH(pointer2cell(buf));
	PUSH(size);
	if (call_method("write", net, 2))
		return -1;
	return POP() == size ? 0 : -1;
}

static uint32_t display_int(phandle_t ph, const char *name)
{
	int ok;
	uint32_t val = get_int_property(ph, name, &ok);

	return ok ? val : 0;
}

/* An address above 4 GiB has two cells */
static uint64_t display_address(phandle_t ph, const char *name)
{
	const uint8_t *prop;
	uint64_t addr = 0;
	int i, len;

	prop = (const uint8_t *)get_property(ph, name, &len);
	if (!prop || (len != 4 && len != 8))
		return 0;
	for (i = 0; i < len; i++)
		addr = addr << 8 | prop[i];
	return addr;
}

static void read_display(struct efi_display_info *info)
{
	phandle_t ph = info->device;

	info->framebuffer = display_address(ph, "phys-address");
	if (!info->framebuffer)
		info->framebuffer = display_address(ph, "address");
	info->width = display_int(ph, "width");
	info->height = display_int(ph, "height");
	info->depth = display_int(ph, "depth");
	info->stride = display_int(ph, "linebytes");
	/* Only a coreboot framebuffer can have another order than BGR */
	info->red_first = get_property(ph, "fb-red-mask-pos", NULL) &&
			  !display_int(ph, "fb-red-mask-pos");
}

int efi_open_display(struct efi_display_info *info)
{
	phandle_t ph = find_dev("screen");

	if (!ph)
		ph = dt_iterate_type(0, "display");
	if (!ph)
		return 0;
	PUSH_ph(ph);
	if (eword("get-package-path", 1) || eword("open-dev", 2))
		return 0;
	info->display = POP_ih();
	if (!info->display)
		return 0;
	info->pci_address = display_int(ph, "vendor-id") ? display_int(ph, "reg") : 0;
	info->device = ph;
	read_display(info);
	return info->framebuffer != 0;
}

int efi_display_mode_ok(struct efi_display_info *info, uint32_t width,
			uint32_t height)
{
	PUSH(width);
	PUSH(height);
	PUSH(32);
	return !call_method("mode-ok?", info->display, 3) && POP();
}

int efi_set_display_mode(struct efi_display_info *info, uint32_t width,
			 uint32_t height)
{
	PUSH(width);
	PUSH(height);
	PUSH(32);
	if (call_method("set-mode", info->display, 3) || !POP())
		return -1;
	read_display(info);
	return 0;
}

unsigned long efi_open_fat(unsigned long disk, uint64_t offset, const char *path)
{
	char number[17];

	snprintf(number, sizeof(number), "%lx", (unsigned long)offset);
	push_str(path);
	push_str(number);
	PUSH(disk);
	if (eword("efi-open-file", 5))
		return 0;
	return POP();
}

void efi_close_fat(unsigned long file)
{
	PUSH(file);
	eword("efi-close-file", 1);
}

/* ( size attr date time -- ) */
static void pop_dirent(struct efi_dirent *d)
{
	d->time = POP();
	d->date = POP();
	d->attr = POP();
	d->size = POP();
}

void efi_stat_fat(unsigned long file, struct efi_dirent *d)
{
	memset(d, 0, sizeof(*d));
	if (!call_method("file-info", file, 0))
		pop_dirent(d);
}

int efi_readdir_fat(unsigned long dir, unsigned long index, struct efi_dirent *d)
{
	ucell len;

	PUSH(index);
	if (call_method("dir-entry", dir, 1) || !POP())
		return 0;
	pop_dirent(d);
	len = POP();
	if (len > sizeof(d->name) - 1)
		len = sizeof(d->name) - 1;
	memcpy(d->name, cell2pointer(POP()), len);
	d->name[len] = 0;
	return 1;
}

long efi_read_fat(unsigned long file, uint64_t pos, void *buf, efi_uintn_t size)
{
	PUSH(pos);
	PUSH(0);
	if (call_method("seek", file, 2) || POP())
		return -1;
	PUSH(pointer2cell(buf));
	PUSH(size);
	if (call_method("read", file, 2))
		return -1;
	return POP();
}

long efi_write_fat(unsigned long file, uint64_t pos, const void *buf,
		   efi_uintn_t size)
{
	PUSH(pos);
	PUSH(0);
	if (call_method("seek", file, 2) || POP())
		return -1;
	PUSH(pointer2cell(buf));
	PUSH(size);
	if (call_method("write", file, 2))
		return -1;
	return POP();
}

int efi_truncate_fat(unsigned long file, uint64_t size)
{
	PUSH(size);
	return !call_method("truncate", file, 1) && POP();
}

int efi_set_info_fat(unsigned long file, const struct efi_dirent *d)
{
	PUSH(d->attr);
	PUSH(d->date);
	PUSH(d->time);
	return !call_method("set-file-info", file, 3) && POP();
}

int efi_create_fat(unsigned long dir, const struct efi_dirent *d)
{
	push_str(d->name);
	PUSH(d->attr);
	PUSH(d->date);
	PUSH(d->time);
	return !call_method("create-file", dir, 5) && POP();
}

int efi_remove_fat(unsigned long file)
{
	return !call_method("remove-file", file, 0) && POP();
}

int efi_rename_fat(unsigned long file, unsigned long dir, const char *name)
{
	ucell cluster;

	if (call_method("first-cluster", dir, 0))
		return 0;
	cluster = POP();
	push_str(name);
	PUSH(cluster);
	return !call_method("rename-file", file, 3) && POP();
}

int efi_same_fat(unsigned long file1, unsigned long file2)
{
	ucell dir, off;

	if (call_method("file-id", file1, 0))
		return 0;
	off = POP();
	dir = POP();
	if (call_method("file-id", file2, 0))
		return 0;
	off -= POP();
	dir -= POP();
	return !off && !dir;
}

uint64_t efi_free_fat(unsigned long file)
{
	if (call_method("free-bytes", file, 0))
		return 0;
	POP();		/* the upper cell */
	return POP();
}

/* As much as the variables need */
static int init_variables(void)
{
	static int done;

	if (done)
		return 1;
	efi_memory_init();
	if (efi_runtime_init()) {
		printk("No memory for the EFI runtime services\n");
		return 0;
	}
	done = 1;
	efi_boottime_init();
	efi_secure_init();
	return 1;
}

/* The services keep their state, so that drivers can stay in memory */
static int init_once(void)
{
	static int done;

	if (done)
		return 1;
	if (!init_variables())
		return 0;
	done = 1;
	efi_secure_start();
#ifdef __riscv
	efi_riscv_init();
#endif
	efi_console_init();
	efi_graphics_init();
	efi_disk_init();
	efi_network_init();
	efi_tcg2_init();
	return 1;
}

/* ( -- flag ) Do programs need a signature? */
static void secure(void)
{
	PUSH(efi_secure_wanted() && (!init_once() || efi_secure_enforced()) ? -1 : 0);
}

/* ( -- #pk #kek #db #dbx stored? started? enforced? true | false ) */
static void secure_state(void)
{
	int i;

	if (!init_variables()) {
		PUSH(0);
		return;
	}
	efi_secure_remember();
	for (i = 0; i < 4; i++)
		PUSH(efi_secure_count(i));
	PUSH(efi_rt->platform.flash.type ? -1 : 0);
	PUSH(efi_secure_started() ? -1 : 0);
	PUSH(efi_secure_enforced() ? -1 : 0);
	PUSH(-1);
}

/* ( -- ) Before anything can start. The user can still change the setting. */
static void secure_restore(void)
{
	if (efi_settings_lost() && init_variables() && efi_secure_remembered())
		feval("\" true\" \" secure-boot?\" ($setenv)");
}

/* ( pk$ kek$ db$ dbx$ -- ok? ) */
static void secure_install(void)
{
	const void *data[4];
	uint32_t size[4];
	int i;

	for (i = 3; i >= 0; i--) {
		size[i] = POP();
		data[i] = cell2pointer(POP());
	}
	PUSH(init_variables() && !efi_secure_install(data, size) ? -1 : 0);
}

/* ( -- ok? ) */
static void secure_clear(void)
{
	PUSH(init_variables() && !efi_secure_clear() ? -1 : 0);
}

/* ( -- ) Called by the pe-loader package */
static void init_program(void)
{
	PUSH(LS_PE);
	feval("load-state >ls.file-type !");
	feval("0 load-state >ls.entry ! 0 load-state >ls.param ! 1 state-valid !");
}

/* ( addr len -- ok? ) The RAM disk for the kernel that go starts next */
static void set_initrd(void)
{
	ucell size = POP();
	ucell addr = POP();

	PUSH(init_once() && !efi_set_initrd(addr, size) ? -1 : 0);
}

/* The program that go starts next needs the device tree, not ACPI */
static void set_dtb(void)
{
	if (init_once())
		efi_use_dtb(1);
}

/* The next program may be another one */
static void clear_settings(void)
{
	efi_clear_initrd();
	efi_use_dtb(0);
}

/* The rest of the boot command is for the program */
static void set_options(efi_handle_t handle)
{
	efi_loaded_image_t *image = efi_get_protocol(handle,
						     &efi_guid_loaded_image);
	phandle_t chosen = find_dev("/chosen");
	efi_char16_t *options;
	char *args;
	int i, len;

	args = chosen ? get_property(chosen, "bootargs", &len) : NULL;
	if (!image || !args || len < 2)
		return;
	options = efi_alloc(len * sizeof(*options));
	if (!options)
		return;
	for (i = 0; i < len; i++)
		options[i] = (uint8_t)args[i];
	image->load_options = options;
	image->load_options_size = len * sizeof(*options);
}

unsigned int efi_go(void)
{
	uint64_t base;
	efi_uintn_t size;
	efi_device_path_t *path;
	efi_handle_t handle;
	efi_status_t status;

	feval("load-base");
	base = POP();
	feval("load-size");
	size = POP();

	if (!init_once())
		return 1;

	/* Keep the allocator away from the file while it is in use */
	status = efi_reserve(base, size, EFI_BOOT_SERVICES_DATA);
	if (status == EFI_SUCCESS) {
		path = efi_loaded_path((void *)base, size);
		status = efi_load_image(0, NULL, path, (void *)base, size, &handle);
		if (path)
			efi_free(path);
		efi_free_pages(base & ~(EFI_PAGE_SIZE - 1),
			       EFI_PAGES((base & (EFI_PAGE_SIZE - 1)) + size));
	}
	if (status != EFI_SUCCESS) {
		clear_settings();
		printk("Cannot load the EFI program, status %lx\n", status);
		return status;
	}
	set_options(handle);
	status = efi_start_image(handle, NULL, NULL);
	clear_settings();
	if (status != EFI_SUCCESS)
		printk("\nThe EFI program returned status %lx\n", status);
	return status;
}

/* ( dev-str dev-len -- ) */
static void boot_device(void)
{
	static const efi_char16_t path[] = EFI_BOOT_FILE;
	char *name = pop_fstr_copy();
	unsigned long device = 0;
	efi_handle_t volume = NULL, handle;
	efi_device_path_t *dp;
	efi_status_t status;
	int found = 0;

	if (name) {
		device = find_dev(name);
		if (!device)
			printk("No such device: %s\n", name);
		free(name);
		if (!device)
			return;
	}

	if (!init_once())
		return;
	lock_tpm();
	if (efi_boot_entries(device))
		return;
	efi_no_fallback_reset();
	while ((volume = efi_next_volume(volume, device))) {
		dp = efi_append_node(efi_get_protocol(volume, &efi_guid_device_path),
				     EFI_DP_MEDIA, EFI_DP_FILE, path, sizeof(path));
		if (!dp)
			return;
		status = efi_load_image(1, NULL, dp, NULL, 0, &handle);
		efi_free(dp);
		if (status == EFI_NOT_FOUND)
			continue;
		found = 1;
		if (status == EFI_SUCCESS)
			status = efi_start_image(handle, NULL, NULL);
		printk("\nThe EFI boot loader returned status %lx\n", status);
	}
	if (!found)
		printk("No EFI boot loader found\n");
}

/* ( addr len hash -- ) See forth/packages/http.fs */
static void sha256(void)
{
	uint8_t *out = cell2pointer(POP());
	ucell len = POP();
	const uint8_t *data = cell2pointer(POP());
	struct hash h;

	hash_init(&h, &hash_sha256);
	hash_update(&h, data, len);
	hash_final(&h, out);
}

/* ( data len sig key size sha512? -- ok? ) An RSA signature with the exponent
 * 65537. The signature and the modulus have the same size. */
static void rsa_check(void)
{
	static const uint8_t exponent[] = { 1, 0, 1 };
	enum digest_type type = POP() ? DIGEST_SHA512 : DIGEST_SHA256;
	uint32_t size = POP();
	const uint8_t *n = cell2pointer(POP());
	const uint8_t *sig = cell2pointer(POP());
	ucell len = POP();
	const uint8_t *data = cell2pointer(POP());
	struct rsa_key key = { { n, size }, { exponent, sizeof(exponent) } };
	uint8_t out[DIGEST_MAX];
	struct digest d;

	digest_init(&d, type);
	digest_update(&d, data, len);
	digest_final(&d, out);
	PUSH(rsa_verify(&key, (struct blob){ sig, size }, type, out) ? -1 : 0);
}

void efi_bind_forth(void)
{
	bind_func("(sha256)", sha256);
	bind_func("(rsa-verify)", rsa_check);
	PUSH_xt(bind_noname_func(boot_device));
	feval("to (efi-boot)");
	bind_func("(efi-init-program)", init_program);
	bind_func("(efi-initrd)", set_initrd);
	bind_func("(efi-dtb)", set_dtb);
	bind_func("(efi-secure?)", secure);
	bind_func("(secure-state)", secure_state);
	bind_func("(secure-restore)", secure_restore);
	bind_func("(secure-install)", secure_install);
	bind_func("(secure-clear)", secure_clear);
}
