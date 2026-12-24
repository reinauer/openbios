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

#ifdef __x86_64__
#define EFIAPI		__attribute__((ms_abi))
#define EFI_VA_LIST	__builtin_ms_va_list
#define EFI_VA_START	__builtin_ms_va_start
#define EFI_VA_END	__builtin_ms_va_end
#define EFI_MACHINE	0x8664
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
#define EFI_NOT_FOUND		EFI_ERROR(14)
#define EFI_ACCESS_DENIED	EFI_ERROR(15)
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
	void *runtime_services;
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

/* boottime.c */
extern int efi_exited;			/* ExitBootServices() was successful */
extern efi_boot_services_t efi_bs;
extern efi_system_table_t efi_st;
extern const efi_guid_t efi_guid_loaded_image;
extern const efi_guid_t efi_guid_loaded_image_device_path;
extern const efi_guid_t efi_guid_device_path;
extern const efi_guid_t efi_guid_text_input;
extern const efi_guid_t efi_guid_text_output;

void efi_boottime_init(void);
void efi_update_crc(efi_table_hdr_t *hdr);
int efi_guid_equal(const efi_guid_t *a, const efi_guid_t *b);
int efi_valid_handle(efi_handle_t handle);
void *efi_get_protocol(efi_handle_t handle, const efi_guid_t *guid);
void efi_signal_group(uint32_t type);

/* memory.c */
void efi_memory_init(void);
efi_status_t efi_reserve(uint64_t base, uint64_t size, uint32_t type);
efi_uintn_t efi_memory_map_key(void);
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

/* console.c */
void efi_console_init(void);

/* bridge.c, the only file that calls Forth */
void efi_putchar(int c);
int efi_getchar(void);			/* -1 if there is none */
uint64_t efi_msecs(void);
void efi_quiesce(void);

/* Entry and exit of images, in assembly. efi_enter() returns the status of
 * the image, which either returns or ends up in efi_leave(). */
efi_status_t efi_enter(void **frame, void *entry, efi_handle_t handle,
		       efi_system_table_t *st, void *stack);
void efi_leave(void *frame, efi_status_t status) __attribute__((noreturn));

#endif /* _H_EFI */
