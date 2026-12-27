/*
 * UEFI types, tables and the interface between the files in lib/efi
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 *
 * Written from the UEFI specification, version 2.10.
 */

#ifndef _H_EFI
#define _H_EFI

#include "asm/types.h"
#include "libopenbios/efi.h"

#ifdef __x86_64__
#define EFIAPI		__attribute__((ms_abi))
#define EFI_VA_LIST	__builtin_ms_va_list
#define EFI_VA_START	__builtin_ms_va_start
#define EFI_VA_END	__builtin_ms_va_end
#define EFI_MACHINE	0x8664
#define EFI_BOOT_FILE	u"\\EFI\\BOOT\\BOOTX64.EFI"
#elif defined(__aarch64__)
#define EFIAPI
#define EFI_VA_LIST	__builtin_va_list
#define EFI_VA_START	__builtin_va_start
#define EFI_VA_END	__builtin_va_end
#define EFI_MACHINE	0xaa64
#define EFI_BOOT_FILE	u"\\EFI\\BOOT\\BOOTAA64.EFI"
#elif defined(__riscv) && __riscv_xlen == 64
#define EFIAPI
#define EFI_VA_LIST	__builtin_va_list
#define EFI_VA_START	__builtin_va_start
#define EFI_VA_END	__builtin_va_end
#define EFI_MACHINE	0x5064
#define EFI_BOOT_FILE	u"\\EFI\\BOOT\\BOOTRISCV64.EFI"
#else
#error "No UEFI support for this architecture"
#endif

#define EFI_STACK_SIZE	(256 * 1024UL)	/* at least 128 KiB */

#define EFI_PAGE_SHIFT	12
#define EFI_PAGE_SIZE	(1UL << EFI_PAGE_SHIFT)
#define EFI_PAGES(n)	(((n) + EFI_PAGE_SIZE - 1) >> EFI_PAGE_SHIFT)

typedef uintptr_t efi_status_t;
typedef uintptr_t efi_uintn_t;
typedef uint8_t efi_bool_t;
typedef uint16_t efi_char16_t;
typedef uintptr_t efi_tpl_t;
typedef struct efi_object *efi_handle_t;
typedef struct efi_event *efi_event_t;

#define EFI_ERROR(n)		((1ULL << 63) | (n))
#define EFI_SUCCESS		0
#define EFI_WARN_UNKNOWN_GLYPH	1
#define EFI_LOAD_ERROR		EFI_ERROR(1)
#define EFI_INVALID_PARAMETER	EFI_ERROR(2)
#define EFI_UNSUPPORTED		EFI_ERROR(3)
#define EFI_BAD_BUFFER_SIZE	EFI_ERROR(4)
#define EFI_BUFFER_TOO_SMALL	EFI_ERROR(5)
#define EFI_NOT_READY		EFI_ERROR(6)
#define EFI_DEVICE_ERROR	EFI_ERROR(7)
#define EFI_WRITE_PROTECTED	EFI_ERROR(8)
#define EFI_OUT_OF_RESOURCES	EFI_ERROR(9)
#define EFI_VOLUME_FULL		EFI_ERROR(11)
#define EFI_MEDIA_CHANGED	EFI_ERROR(13)
#define EFI_NOT_FOUND		EFI_ERROR(14)
#define EFI_ACCESS_DENIED	EFI_ERROR(15)
#define EFI_SECURITY_VIOLATION	EFI_ERROR(26)
#define EFI_NOT_STARTED		EFI_ERROR(19)
#define EFI_ALREADY_STARTED	EFI_ERROR(20)

typedef struct {
	uint32_t a;
	uint16_t b, c;
	uint8_t d[8];
} efi_guid_t;

typedef struct {
	uint64_t signature;
	uint32_t revision;
	uint32_t header_size;
	uint32_t crc32;
	uint32_t reserved;
} efi_table_hdr_t;

#define EFI_SYSTEM_TABLE_SIGNATURE	0x5453595320494249ULL
#define EFI_BOOT_SERVICES_SIGNATURE	0x56524553544f4f42ULL
#define EFI_RUNTIME_SERVICES_SIGNATURE	0x56524553544e5552ULL
#define EFI_REVISION			((2 << 16) | 100)

/* Memory */
enum efi_memory_type {
	EFI_RESERVED_MEMORY,
	EFI_LOADER_CODE,
	EFI_LOADER_DATA,
	EFI_BOOT_SERVICES_CODE,
	EFI_BOOT_SERVICES_DATA,
	EFI_RUNTIME_SERVICES_CODE,
	EFI_RUNTIME_SERVICES_DATA,
	EFI_CONVENTIONAL_MEMORY,
	EFI_UNUSABLE_MEMORY,
	EFI_ACPI_RECLAIM_MEMORY,
	EFI_ACPI_MEMORY_NVS,
	EFI_MEMORY_MAPPED_IO,
	EFI_MEMORY_MAPPED_IO_PORT_SPACE,
	EFI_PAL_CODE,
	EFI_PERSISTENT_MEMORY,
	EFI_UNACCEPTED_MEMORY,
	EFI_MAX_MEMORY_TYPE
};

enum efi_allocate_type {
	EFI_ALLOCATE_ANY_PAGES,
	EFI_ALLOCATE_MAX_ADDRESS,
	EFI_ALLOCATE_ADDRESS,
};

#define EFI_MEMORY_UC		0x1ULL
#define EFI_MEMORY_WC		0x2ULL
#define EFI_MEMORY_WT		0x4ULL
#define EFI_MEMORY_WB		0x8ULL
#define EFI_MEMORY_RUNTIME	0x8000000000000000ULL

typedef struct {
	uint32_t type;
	uint32_t pad;
	uint64_t physical_start;
	uint64_t virtual_start;
	uint64_t number_of_pages;
	uint64_t attribute;
} efi_memory_desc_t;

/* Events and task priorities */
#define EFI_TPL_APPLICATION	4
#define EFI_TPL_CALLBACK	8
#define EFI_TPL_NOTIFY		16
#define EFI_TPL_HIGH_LEVEL	31

#define EVT_TIMER				0x80000000
#define EVT_RUNTIME				0x40000000
#define EVT_NOTIFY_WAIT				0x00000100
#define EVT_NOTIFY_SIGNAL			0x00000200
#define EVT_SIGNAL_EXIT_BOOT_SERVICES		0x00000201
#define EVT_SIGNAL_VIRTUAL_ADDRESS_CHANGE	0x60000202

typedef void (EFIAPI *efi_notify_t)(efi_event_t event, void *context);

enum efi_timer_delay { EFI_TIMER_CANCEL, EFI_TIMER_PERIODIC, EFI_TIMER_RELATIVE };

/* Protocols */
#define EFI_OPEN_BY_HANDLE_PROTOCOL	0x01
#define EFI_OPEN_GET_PROTOCOL		0x02
#define EFI_OPEN_TEST_PROTOCOL		0x04
#define EFI_OPEN_BY_CHILD_CONTROLLER	0x08
#define EFI_OPEN_BY_DRIVER		0x10
#define EFI_OPEN_EXCLUSIVE		0x20

enum efi_locate_type { EFI_ALL_HANDLES, EFI_BY_REGISTER_NOTIFY, EFI_BY_PROTOCOL };

typedef struct {
	efi_handle_t agent_handle;
	efi_handle_t controller_handle;
	uint32_t attributes;
	uint32_t open_count;
} efi_open_info_t;

typedef struct {
	uint8_t type;
	uint8_t subtype;
	uint8_t length[2];
} efi_device_path_t;

#define EFI_DP_LENGTH(dp)	((dp)->length[0] | (dp)->length[1] << 8)
#define EFI_DP_HARDWARE		0x01
#define EFI_DP_VENDOR		0x04
#define EFI_DP_MESSAGING	0x03
#define EFI_DP_MAC		0x0b
#define EFI_DP_URI		0x18
#define EFI_DP_MEDIA		0x04
#define EFI_DP_HARDDRIVE	0x01
#define EFI_DP_CDROM		0x02
#define EFI_DP_MEDIA_VENDOR	0x03
#define EFI_DP_FILE		0x04
#define EFI_DP_END		0x7f
#define EFI_DP_END_ENTIRE	0xff

/* Console */
typedef struct {
	uint16_t scan_code;
	efi_char16_t unicode_char;
} efi_input_key_t;

typedef struct efi_text_input {
	efi_status_t (EFIAPI *reset)(struct efi_text_input *, efi_bool_t);
	efi_status_t (EFIAPI *read_key)(struct efi_text_input *, efi_input_key_t *);
	efi_event_t wait_for_key;
} efi_text_input_t;

typedef struct {
	int32_t max_mode;
	int32_t mode;
	int32_t attribute;
	int32_t cursor_column;
	int32_t cursor_row;
	efi_bool_t cursor_visible;
} efi_text_output_mode_t;

typedef struct efi_text_output {
	efi_status_t (EFIAPI *reset)(struct efi_text_output *, efi_bool_t);
	efi_status_t (EFIAPI *output_string)(struct efi_text_output *,
					     const efi_char16_t *);
	efi_status_t (EFIAPI *test_string)(struct efi_text_output *,
					   const efi_char16_t *);
	efi_status_t (EFIAPI *query_mode)(struct efi_text_output *, efi_uintn_t,
					  efi_uintn_t *, efi_uintn_t *);
	efi_status_t (EFIAPI *set_mode)(struct efi_text_output *, efi_uintn_t);
	efi_status_t (EFIAPI *set_attribute)(struct efi_text_output *, efi_uintn_t);
	efi_status_t (EFIAPI *clear_screen)(struct efi_text_output *);
	efi_status_t (EFIAPI *set_cursor)(struct efi_text_output *, efi_uintn_t,
					  efi_uintn_t);
	efi_status_t (EFIAPI *enable_cursor)(struct efi_text_output *, efi_bool_t);
	efi_text_output_mode_t *mode;
} efi_text_output_t;

/* Tables */
typedef struct {
	efi_guid_t guid;
	void *table;
} efi_config_table_t;

typedef struct efi_boot_services {
	efi_table_hdr_t hdr;

	efi_tpl_t (EFIAPI *raise_tpl)(efi_tpl_t);
	void (EFIAPI *restore_tpl)(efi_tpl_t);

	efi_status_t (EFIAPI *allocate_pages)(uint32_t, uint32_t, efi_uintn_t,
					      uint64_t *);
	efi_status_t (EFIAPI *free_pages)(uint64_t, efi_uintn_t);
	efi_status_t (EFIAPI *get_memory_map)(efi_uintn_t *, efi_memory_desc_t *,
					      efi_uintn_t *, efi_uintn_t *,
					      uint32_t *);
	efi_status_t (EFIAPI *allocate_pool)(uint32_t, efi_uintn_t, void **);
	efi_status_t (EFIAPI *free_pool)(void *);

	efi_status_t (EFIAPI *create_event)(uint32_t, efi_tpl_t, efi_notify_t,
					    void *, efi_event_t *);
	efi_status_t (EFIAPI *set_timer)(efi_event_t, uint32_t, uint64_t);
	efi_status_t (EFIAPI *wait_for_event)(efi_uintn_t, efi_event_t *,
					      efi_uintn_t *);
	efi_status_t (EFIAPI *signal_event)(efi_event_t);
	efi_status_t (EFIAPI *close_event)(efi_event_t);
	efi_status_t (EFIAPI *check_event)(efi_event_t);

	efi_status_t (EFIAPI *install_protocol)(efi_handle_t *, const efi_guid_t *,
						uint32_t, void *);
	efi_status_t (EFIAPI *reinstall_protocol)(efi_handle_t, const efi_guid_t *,
						  void *, void *);
	efi_status_t (EFIAPI *uninstall_protocol)(efi_handle_t, const efi_guid_t *,
						  void *);
	efi_status_t (EFIAPI *handle_protocol)(efi_handle_t, const efi_guid_t *,
					       void **);
	void *reserved;
	efi_status_t (EFIAPI *register_protocol_notify)(const efi_guid_t *,
							efi_event_t, void **);
	efi_status_t (EFIAPI *locate_handle)(uint32_t, const efi_guid_t *, void *,
					     efi_uintn_t *, efi_handle_t *);
	efi_status_t (EFIAPI *locate_device_path)(const efi_guid_t *,
						  efi_device_path_t **,
						  efi_handle_t *);
	efi_status_t (EFIAPI *install_config_table)(const efi_guid_t *, void *);

	efi_status_t (EFIAPI *load_image)(efi_bool_t, efi_handle_t,
					  efi_device_path_t *, void *,
					  efi_uintn_t, efi_handle_t *);
	efi_status_t (EFIAPI *start_image)(efi_handle_t, efi_uintn_t *,
					   efi_char16_t **);
	efi_status_t (EFIAPI *exit)(efi_handle_t, efi_status_t, efi_uintn_t,
				    efi_char16_t *);
	efi_status_t (EFIAPI *unload_image)(efi_handle_t);
	efi_status_t (EFIAPI *exit_boot_services)(efi_handle_t, efi_uintn_t);

	efi_status_t (EFIAPI *get_next_monotonic_count)(uint64_t *);
	efi_status_t (EFIAPI *stall)(efi_uintn_t);
	efi_status_t (EFIAPI *set_watchdog_timer)(efi_uintn_t, uint64_t,
						  efi_uintn_t, efi_char16_t *);

	efi_status_t (EFIAPI *connect_controller)(efi_handle_t, efi_handle_t *,
						  efi_device_path_t *, efi_bool_t);
	efi_status_t (EFIAPI *disconnect_controller)(efi_handle_t, efi_handle_t,
						     efi_handle_t);
	efi_status_t (EFIAPI *open_protocol)(efi_handle_t, const efi_guid_t *,
					     void **, efi_handle_t, efi_handle_t,
					     uint32_t);
	efi_status_t (EFIAPI *close_protocol)(efi_handle_t, const efi_guid_t *,
					      efi_handle_t, efi_handle_t);
	efi_status_t (EFIAPI *open_protocol_information)(efi_handle_t,
							 const efi_guid_t *,
							 efi_open_info_t **,
							 efi_uintn_t *);
	efi_status_t (EFIAPI *protocols_per_handle)(efi_handle_t, efi_guid_t ***,
						    efi_uintn_t *);
	efi_status_t (EFIAPI *locate_handle_buffer)(uint32_t, const efi_guid_t *,
						    void *, efi_uintn_t *,
						    efi_handle_t **);
	efi_status_t (EFIAPI *locate_protocol)(const efi_guid_t *, void *, void **);
	efi_status_t (EFIAPI *install_multiple)(efi_handle_t *, ...);
	efi_status_t (EFIAPI *uninstall_multiple)(efi_handle_t, ...);

	efi_status_t (EFIAPI *calculate_crc32)(const void *, efi_uintn_t,
					       uint32_t *);
	void (EFIAPI *copy_mem)(void *, const void *, efi_uintn_t);
	void (EFIAPI *set_mem)(void *, efi_uintn_t, uint8_t);
	efi_status_t (EFIAPI *create_event_ex)(uint32_t, efi_tpl_t, efi_notify_t,
					       const void *, const efi_guid_t *,
					       efi_event_t *);
} efi_boot_services_t;

typedef struct {
	efi_table_hdr_t hdr;
	const efi_char16_t *firmware_vendor;
	uint32_t firmware_revision;
	efi_handle_t con_in_handle;
	efi_text_input_t *con_in;
	efi_handle_t con_out_handle;
	efi_text_output_t *con_out;
	efi_handle_t std_err_handle;
	efi_text_output_t *std_err;
	void *runtime_services;		/* efi_runtime_services_t */
	efi_boot_services_t *boot_services;
	efi_uintn_t number_of_table_entries;
	efi_config_table_t *configuration_table;
} efi_system_table_t;

typedef struct {
	uint32_t revision;
	efi_handle_t parent_handle;
	efi_system_table_t *system_table;
	efi_handle_t device_handle;
	efi_device_path_t *file_path;
	void *reserved;
	uint32_t load_options_size;
	void *load_options;
	void *image_base;
	uint64_t image_size;
	uint32_t image_code_type;
	uint32_t image_data_type;
	efi_status_t (EFIAPI *unload)(efi_handle_t);
} efi_loaded_image_t;

/* Graphics */
enum { EFI_PIXEL_RGBX, EFI_PIXEL_BGRX, EFI_PIXEL_BITMASK, EFI_PIXEL_BLT_ONLY };
enum { EFI_BLT_FILL, EFI_BLT_FROM_VIDEO, EFI_BLT_TO_VIDEO, EFI_BLT_MOVE, EFI_BLT_MAX };

typedef struct {
	uint32_t version;
	uint32_t horizontal, vertical;
	uint32_t pixel_format;
	uint32_t red_mask, green_mask, blue_mask, reserved_mask;
	uint32_t pixels_per_line;
} efi_graphics_info_t;

typedef struct {
	uint32_t max_mode;
	uint32_t mode;
	efi_graphics_info_t *info;
	efi_uintn_t info_size;
	uint64_t framebuffer;
	efi_uintn_t framebuffer_size;
} efi_graphics_mode_t;

typedef struct efi_graphics {
	efi_status_t (EFIAPI *query_mode)(struct efi_graphics *, uint32_t,
					  efi_uintn_t *, efi_graphics_info_t **);
	efi_status_t (EFIAPI *set_mode)(struct efi_graphics *, uint32_t);
	efi_status_t (EFIAPI *blt)(struct efi_graphics *, uint32_t *, uint32_t,
				   efi_uintn_t, efi_uintn_t, efi_uintn_t,
				   efi_uintn_t, efi_uintn_t, efi_uintn_t,
				   efi_uintn_t);
	efi_graphics_mode_t *mode;
} efi_graphics_t;

/* Block devices */
typedef struct {
	uint32_t media_id;
	efi_bool_t removable_media;
	efi_bool_t media_present;
	efi_bool_t logical_partition;
	efi_bool_t read_only;
	efi_bool_t write_caching;
	uint32_t block_size;
	uint32_t io_align;
	uint64_t last_block;
} efi_block_io_media_t;

typedef struct efi_block_io {
	uint64_t revision;
	efi_block_io_media_t *media;
	efi_status_t (EFIAPI *reset)(struct efi_block_io *, efi_bool_t);
	efi_status_t (EFIAPI *read_blocks)(struct efi_block_io *, uint32_t,
					   uint64_t, efi_uintn_t, void *);
	efi_status_t (EFIAPI *write_blocks)(struct efi_block_io *, uint32_t,
					    uint64_t, efi_uintn_t, void *);
	efi_status_t (EFIAPI *flush_blocks)(struct efi_block_io *);
} efi_block_io_t;

typedef struct efi_disk_io {
	uint64_t revision;
	efi_status_t (EFIAPI *read_disk)(struct efi_disk_io *, uint32_t,
					 uint64_t, efi_uintn_t, void *);
	efi_status_t (EFIAPI *write_disk)(struct efi_disk_io *, uint32_t,
					  uint64_t, efi_uintn_t, void *);
} efi_disk_io_t;

/* Files */
typedef struct {
	uint16_t year;
	uint8_t month, day, hour, minute, second, pad1;
	uint32_t nanosecond;
	int16_t time_zone;
	uint8_t daylight, pad2;
} efi_time_t;

#define EFI_UNSPECIFIED_TIMEZONE	0x7ff

typedef struct {
	uint64_t size;
	uint64_t file_size;
	uint64_t physical_size;
	efi_time_t create_time;
	efi_time_t last_access_time;
	efi_time_t modification_time;
	uint64_t attribute;
	efi_char16_t file_name[];
} efi_file_info_t;

typedef struct {
	uint64_t size;
	efi_bool_t read_only;
	uint64_t volume_size;
	uint64_t free_space;
	uint32_t block_size;
	efi_char16_t volume_label[];
} efi_file_system_info_t;

#define EFI_FILE_MODE_READ	1ULL
#define EFI_FILE_MODE_WRITE	2ULL
#define EFI_FILE_MODE_CREATE	(1ULL << 63)
#define EFI_FILE_READ_ONLY	0x01
#define EFI_FILE_ARCHIVE	0x20
#define EFI_FILE_VALID_ATTR	0x37
#define EFI_FILE_DIRECTORY	0x10

typedef struct efi_file {
	uint64_t revision;
	efi_status_t (EFIAPI *open)(struct efi_file *, struct efi_file **,
				    const efi_char16_t *, uint64_t, uint64_t);
	efi_status_t (EFIAPI *close)(struct efi_file *);
	efi_status_t (EFIAPI *delete)(struct efi_file *);
	efi_status_t (EFIAPI *read)(struct efi_file *, efi_uintn_t *, void *);
	efi_status_t (EFIAPI *write)(struct efi_file *, efi_uintn_t *, void *);
	efi_status_t (EFIAPI *get_position)(struct efi_file *, uint64_t *);
	efi_status_t (EFIAPI *set_position)(struct efi_file *, uint64_t);
	efi_status_t (EFIAPI *get_info)(struct efi_file *, const efi_guid_t *,
					efi_uintn_t *, void *);
	efi_status_t (EFIAPI *set_info)(struct efi_file *, const efi_guid_t *,
					efi_uintn_t, void *);
	efi_status_t (EFIAPI *flush)(struct efi_file *);
} efi_file_t;

typedef struct efi_file_system {
	uint64_t revision;
	efi_status_t (EFIAPI *open_volume)(struct efi_file_system *, efi_file_t **);
} efi_file_system_t;

/* Runtime services */
typedef struct {
	uint32_t resolution;
	uint32_t accuracy;
	efi_bool_t sets_to_zero;
} efi_time_caps_t;

enum efi_reset_type { EFI_RESET_COLD, EFI_RESET_WARM, EFI_RESET_SHUTDOWN };

typedef struct {
	efi_table_hdr_t hdr;
	efi_status_t (EFIAPI *get_time)(efi_time_t *, efi_time_caps_t *);
	efi_status_t (EFIAPI *set_time)(efi_time_t *);
	efi_status_t (EFIAPI *get_wakeup_time)(efi_bool_t *, efi_bool_t *,
					       efi_time_t *);
	efi_status_t (EFIAPI *set_wakeup_time)(efi_bool_t, efi_time_t *);
	efi_status_t (EFIAPI *set_virtual_address_map)(efi_uintn_t, efi_uintn_t,
						       uint32_t, efi_memory_desc_t *);
	efi_status_t (EFIAPI *convert_pointer)(efi_uintn_t, void **);
	efi_status_t (EFIAPI *get_variable)(const efi_char16_t *, const efi_guid_t *,
					    uint32_t *, efi_uintn_t *, void *);
	efi_status_t (EFIAPI *get_next_variable_name)(efi_uintn_t *, efi_char16_t *,
						      efi_guid_t *);
	efi_status_t (EFIAPI *set_variable)(const efi_char16_t *, const efi_guid_t *,
					    uint32_t, efi_uintn_t, const void *);
	efi_status_t (EFIAPI *get_next_high_monotonic_count)(uint32_t *);
	void (EFIAPI *reset_system)(uint32_t, efi_status_t, efi_uintn_t, void *);
	efi_status_t (EFIAPI *update_capsule)(void **, efi_uintn_t, uint64_t);
	efi_status_t (EFIAPI *query_capsule_capabilities)(void **, efi_uintn_t,
							  uint64_t *, uint32_t *);
	efi_status_t (EFIAPI *query_variable_info)(uint32_t, uint64_t *, uint64_t *,
						   uint64_t *);
} efi_runtime_services_t;

/* For variables that belong to the firmware alone */
#define EFI_GUID_OPENBIOS \
	{ 0x97e640aa, 0xd376, 0x45b5, \
	  { 0xaa, 0x07, 0x13, 0xca, 0x21, 0x7f, 0x86, 0xff } }

#define EFI_MAX_CONFIG_TABLES	16

/* The part of the runtime image that the boot services use as well */
struct efi_rt_data {
	efi_system_table_t st;
	efi_char16_t vendor[16];
	efi_config_table_t config_tables[EFI_MAX_CONFIG_TABLES];
	struct efi_platform platform;
	int at_runtime;			/* boot services are gone */
	int variables_lost;		/* some of them could not be read */
	void (*load_variables)(void);	/* when platform is set */

	/* Secure Boot, see secureboot.c. The runtime image leaves changes of
	 * its variables to secure_write. store_variable does not ask it, and
	 * the data for ATTR_AUTH starts with the time. */
	efi_status_t (EFIAPI *secure_write)(const efi_char16_t *name,
					    const efi_guid_t *vendor,
					    uint32_t attributes,
					    efi_uintn_t size, const void *buf);
	efi_status_t (*store_variable)(const efi_char16_t *name,
				       const efi_guid_t *vendor,
				       uint32_t attributes, efi_uintn_t size,
				       const void *buf);
	/* What the last operating system has left. The buffer is for one of
	 * the changes at a time. */
	void (*merge_changes)(void *buf, uint32_t size);
	/* After this, changes wait for the next start */
	void (*lock_variables)(void);
	/* Returns 0 if it has none */
	int (*variable_time)(const efi_char16_t *name, const efi_guid_t *vendor,
			     efi_time_t *time);
};

/* runtime_load.c */
extern struct efi_rt_data *efi_rt;
#define efi_st	(efi_rt->st)
int efi_runtime_init(void);

/* boottime.c */
extern int efi_exited;			/* ExitBootServices() was successful */
extern efi_boot_services_t efi_bs;
extern const efi_guid_t efi_guid_loaded_image;
extern const efi_guid_t efi_guid_loaded_image_device_path;
extern const efi_guid_t efi_guid_device_path;
extern const efi_guid_t efi_guid_text_input;
extern const efi_guid_t efi_guid_text_output;
extern const efi_guid_t efi_guid_block_io;
extern const efi_guid_t efi_guid_disk_io;
extern const efi_guid_t efi_guid_file_system;
extern const efi_guid_t efi_guid_network;

void efi_boottime_init(void);
void efi_use_dtb(int on);

/* riscv.c */
void efi_riscv_init(void);
void efi_update_crc(efi_table_hdr_t *hdr);
int efi_guid_equal(const efi_guid_t *a, const efi_guid_t *b);
int efi_valid_handle(efi_handle_t handle);
void *efi_get_protocol(efi_handle_t handle, const efi_guid_t *guid);
efi_uintn_t efi_device_path_size(const efi_device_path_t *dp);
/* Copy of a device path with one node added */
efi_device_path_t *efi_append_node(const efi_device_path_t *dp, uint8_t type,
				   uint8_t subtype, const void *data,
				   efi_uintn_t size);

/* memory.c */
void efi_memory_init(void);
efi_status_t efi_reserve(uint64_t base, uint64_t size, uint32_t type);
efi_uintn_t efi_memory_map_key(void);
void efi_set_memory_type(uint64_t memory, efi_uintn_t pages, uint32_t type);
int efi_add_runtime_mmio(uint64_t addr, efi_uintn_t pages);	/* 0: ok */
int efi_find_flash(struct efi_flash *flash);	/* bridge.c, 0: ok */
void *efi_alloc(efi_uintn_t size);	/* zeroed boot services data */
void efi_free(void *p);
efi_status_t EFIAPI efi_allocate_pages(uint32_t how, uint32_t type,
				       efi_uintn_t pages, uint64_t *memory);
efi_status_t EFIAPI efi_free_pages(uint64_t memory, efi_uintn_t pages);
efi_status_t EFIAPI efi_get_memory_map(efi_uintn_t *size, efi_memory_desc_t *map,
				       efi_uintn_t *key, efi_uintn_t *desc_size,
				       uint32_t *desc_version);
efi_status_t EFIAPI efi_allocate_pool(uint32_t type, efi_uintn_t size, void **buf);
efi_status_t EFIAPI efi_free_pool(void *buf);

/* image.c */
efi_status_t EFIAPI efi_load_image(efi_bool_t boot_policy, efi_handle_t parent,
				   efi_device_path_t *path, void *source,
				   efi_uintn_t source_size, efi_handle_t *handle);
efi_status_t EFIAPI efi_start_image(efi_handle_t handle, efi_uintn_t *data_size,
				    efi_char16_t **data);
efi_status_t EFIAPI efi_exit(efi_handle_t handle, efi_status_t status,
			     efi_uintn_t data_size, efi_char16_t *data);
efi_status_t EFIAPI efi_unload_image(efi_handle_t handle);

#define EFI_SUBSYSTEM_APPLICATION	10
#define EFI_SUBSYSTEM_BOOT_DRIVER	11
#define EFI_SUBSYSTEM_RUNTIME_DRIVER	12

/* Call update for all parts of a PE file that its signature covers. Returns
 * nonzero if the file is not valid. */
int efi_hash_image(const void *file, efi_uintn_t size,
		   void (*update)(void *, const void *, efi_uintn_t),
		   void *context);
/* The signatures in it. The length is 0 if there are none. */
const uint8_t *efi_signature_table(const void *file, efi_uintn_t size,
				   uint32_t *len);

/* secureboot.c */
void efi_secure_init(void);
int efi_secure_enforced(void);
void efi_secure_start(void);
int efi_secure_started(void);
/* A copy of the setting secure-boot? is next to the keys, for a start where
 * the settings can not be read */
void efi_secure_remember(void);
int efi_secure_remembered(void);
/* For PK, KEK, db and dbx, in this order. The last two return 0 if ok. The
 * first one returns -1 if the list is damaged, and -2 if the variables could
 * not be read. */
int efi_secure_count(int which);
int efi_secure_clear(void);
int efi_secure_install(const void *const data[4], const uint32_t size[4]);
efi_status_t efi_check_program(const void *file, efi_uintn_t size);
/* Call measure for the variables that decide about programs */
void efi_secure_state(void (*measure)(const efi_guid_t *vendor,
				      const efi_char16_t *name,
				      const void *data, uint32_t len));

/* tcg2.c */
enum { EFI_EXIT_CALLED, EFI_EXIT_FAILED, EFI_EXIT_DONE };
#ifdef CONFIG_DRIVER_TPM
void efi_tcg2_init(void);
/* A program that has just been loaded from the file */
void efi_measure_image(const void *file, efi_uintn_t size,
		       const efi_loaded_image_t *image, uint64_t link_base,
		       uint32_t subsystem, const efi_device_path_t *path);
void efi_measure_exit(int step);
/* An entry of db that let a program start */
void efi_measure_authority(const efi_guid_t *vendor, const efi_char16_t *name,
			   const void *data, uint32_t len);
#else
static inline void efi_tcg2_init(void) {}
static inline void efi_measure_image(const void *file, efi_uintn_t size,
				     const efi_loaded_image_t *image,
				     uint64_t link_base, uint32_t subsystem,
				     const efi_device_path_t *path) {}
static inline void efi_measure_exit(int step) {}
static inline void efi_measure_authority(const efi_guid_t *vendor,
					 const efi_char16_t *name,
					 const void *data, uint32_t len) {}
#endif

/* bootmgr.c */
/* Start the entries of BootNext and BootOrder that are on the device, or on
 * any if it is 0. Returns nonzero if one was successful. */
int efi_boot_entries(unsigned long device);
efi_device_path_t *efi_loaded_path(const void *program, efi_uintn_t size);
void efi_no_fallback_reset(void);

/* disk.c */
void efi_disk_init(void);
/* The next volume with a file system on the device, or on any if it is 0 */
efi_handle_t efi_next_volume(efi_handle_t last, unsigned long device);

/* file.c */
efi_file_system_t *efi_mount(unsigned long disk, uint64_t offset, uint64_t size,
			     uint32_t block_size, int read_only);
efi_status_t efi_read_file(efi_handle_t volume, const efi_char16_t *path,
			   void **data, efi_uintn_t *size);

/* console.c */
void efi_console_init(void);

/* graphics.c */
void efi_graphics_init(void);

/* network.c */
void efi_network_init(void);
void efi_network_close(void);

/* initrd.c */
int efi_set_initrd(uint64_t addr, uint64_t size);	/* 0: ok */
void efi_clear_initrd(void);

/* bridge.c, the only file that calls Forth */
void efi_putchar(int c);
int efi_getchar(void);			/* -1 if there is none */
uint64_t efi_msecs(void);
void efi_quiesce(void);
int efi_secure_wanted(void);		/* the setting secure-boot? */
int efi_settings_lost(void);		/* could they not be read? */
int efi_tpm_there(void);
/* Returns the length of the answer, or 0 */
uint32_t efi_tpm_command(const void *cmd, uint32_t len, void *answer,
			 uint32_t max);
const void *efi_tpm_log(uint32_t *len);
void efi_set_tpm_log(const void *log, uint32_t len);
void *efi_read_fw_cfg(const char *name, uint32_t *size);

struct efi_disk_info {
	unsigned long device;		/* phandle */
	unsigned long disk;		/* ihandle */
	uint32_t block_size;
	uint64_t blocks;
	int removable;
};

/* Open the next disk after info->device. Returns 0 if there is none. */
int efi_open_next_disk(struct efi_disk_info *info);
int efi_read_disk(unsigned long disk, uint64_t block, uint64_t count, void *buf);
int efi_write_disk(unsigned long disk, uint64_t block, uint64_t count,
		   const void *buf);

struct efi_net_info {
	unsigned long device;		/* phandle */
	unsigned long net;		/* ihandle, 0 if it is not open */
	uint8_t mac[6];
};

/* The next network device after info->device that has an address. Returns 0 if
 * there is none. */
int efi_next_net(struct efi_net_info *info);
const efi_device_path_t *efi_net_path(unsigned long device);
int efi_net_open(struct efi_net_info *info);	/* 0 on failure */
void efi_net_close(struct efi_net_info *info);
/* Returns the length of the frame, or 0 or less if there is none */
long efi_net_read(unsigned long net, void *buf, unsigned long size);
int efi_net_write(unsigned long net, const void *buf, unsigned long size); /* 0: ok */

struct efi_display_info {
	unsigned long device;		/* phandle */
	unsigned long display;		/* ihandle */
	uint32_t pci_address;		/* configuration address, or 0 */
	uint64_t framebuffer;
	uint32_t width, height, depth, stride;
	int red_first;			/* red is the lowest byte */
};

/* Open the display and read its current mode. Returns 0 if there is none. */
int efi_open_display(struct efi_display_info *info);
int efi_display_mode_ok(struct efi_display_info *info, uint32_t width,
			uint32_t height);
/* Change to a mode with 32 bits per pixel. Returns nonzero on failure. */
int efi_set_display_mode(struct efi_display_info *info, uint32_t width,
			 uint32_t height);

struct efi_dirent {
	char name[0x104 + 1];
	uint64_t size;
	unsigned int attr, date, time;	/* as in a FAT directory */
};

/* File handles are ihandles. Paths use backslashes. */
unsigned long efi_open_fat(unsigned long disk, uint64_t offset, const char *path);
void efi_close_fat(unsigned long file);
void efi_stat_fat(unsigned long file, struct efi_dirent *d);
int efi_readdir_fat(unsigned long dir, unsigned long index, struct efi_dirent *d);
long efi_read_fat(unsigned long file, uint64_t pos, void *buf, efi_uintn_t size);
/* Returns less than size if the volume is full, and -1 on errors */
long efi_write_fat(unsigned long file, uint64_t pos, const void *buf,
		   efi_uintn_t size);
/* These return 0 on failure */
int efi_truncate_fat(unsigned long file, uint64_t size);
int efi_set_info_fat(unsigned long file, const struct efi_dirent *d);
int efi_create_fat(unsigned long dir, const struct efi_dirent *d);
int efi_remove_fat(unsigned long file);
int efi_rename_fat(unsigned long file, unsigned long dir, const char *name);
int efi_same_fat(unsigned long file1, unsigned long file2);
uint64_t efi_free_fat(unsigned long file);	/* free bytes on the volume */

/* Entry and exit of images, in assembly. efi_enter() returns the status of
 * the image, which either returns or ends up in efi_leave(). */
efi_status_t efi_enter(void **frame, void *entry, efi_handle_t handle,
		       efi_system_table_t *st, void *stack);
void efi_leave(void *frame, efi_status_t status) __attribute__((noreturn));

#endif /* _H_EFI */
