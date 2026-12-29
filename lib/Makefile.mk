# Shared OpenBIOS C core library, minimal libc, and compiler runtime helpers

lib-y := \
	bindings.o \
	client.o \
	console.o \
	ctype.o \
	fcode_modules.o \
	hooks.o \
	init.o \
	ipchecksum.o \
	misc.o \
	string.o \
	vsprintf.o

lib-$(CONFIG_DRIVER_FW_CFG) += fw_cfg.o
lib-$(CONFIG_OFMEM)         += ofmem_common.o
lib-$(CONFIG_WIFI)          += $(addprefix wifi/,aes.o sae.o words.o)
lib-$(or $(CONFIG_WIFI),$(CONFIG_EFI)) += wifi/hash.o
ifneq ($(filter y,$(CONFIG_HYPE_SERIAL) $(CONFIG_ARM) $(CONFIG_ARM64) $(CONFIG_RISCV64)),)
lib-$(if $(CONFIG_HOST_UNIX),,y) += fdt.o startup.o
endif
ifeq ($(CONFIG_HOST_UNIX),)
lib-y                       += elf_info.o heap.o memmap.o runtime.o
lib-$(CONFIG_COREBOOT)      += coreboot_info.o
lib-$(CONFIG_EFI)           += $(addprefix efi/,bootmgr.o boottime.o bridge.o console.o disk.o file.o graphics.o image.o initrd.o memory.o network.o runtime_load.o secureboot.o)
lib-$(CONFIG_EFI)           += pkcs7.o rsa.o sha512.o
lib-$(if $(CONFIG_DRIVER_TPM),$(CONFIG_EFI)) += efi/tcg2.o
lib-$(if $(CONFIG_ARM64)$(CONFIG_RISCV64),$(CONFIG_EFI)) += efi/qemu_acpi.o
lib-$(if $(CONFIG_RISCV64),$(CONFIG_EFI)) += efi/riscv.o
endif

LIBOPENBIOS_OBJS := $(addprefix $(ODIR)/target/lib/,$(lib-y))

$(eval $(call add-target-lib,openbios,$(LIBOPENBIOS_OBJS)))

OPENBIOS_DICT_SRCS += \
	lib/clib.fs \
	lib/helpers.fs

# The UEFI runtime services outlive the firmware, so they are linked on their
# own. Undefined symbols are an error here. The architecture provides
# efi_runtime.c with the functions for its clock and reset.

EFI_RT_ARCH := $(if $(CONFIG_X86),x86,$(if $(CONFIG_RISCV64),riscv64,$(ARCH)))
EFI_RT_OBJS := $(addprefix $(ODIR)/target/lib/efi/runtime/,flash.o runtime.o varlog.o) \
	$(ODIR)/target/arch/$(EFI_RT_ARCH)/efi_runtime.o
# The linker for bare-metal RISC-V has no -pie. Relaxing could turn addresses
# relative to the code into absolute ones.
EFI_RT_LDFLAGS := $(if $(CONFIG_RISCV64),--no-relax --defsym=RT_ALIGN=65536,-pie --no-dynamic-linker -z norelro)
EFI_RT_LDS  := $(SRCDIR)/lib/efi/runtime/runtime.lds
EFI_RT_BIN  := $(ODIR)/efi-runtime.bin
EFI_RT_HDR  := $(ODIR)/target/include/efi-runtime.h

$(EFI_RT_BIN): $(EFI_RT_OBJS) $(EFI_RT_LDS)
	$(call quiet-command,$(LD) $(EFI_RT_LDFLAGS) -z noexecstack --no-warn-rwx-segments -T $(EFI_RT_LDS) -o $@.elf $(EFI_RT_OBJS) && $(TARGET)objcopy -O binary $@.elf $@,"  LINK  $(TARGET_DIR)$@")

$(EFI_RT_HDR): $(EFI_RT_BIN) $(GEN_FORTH_BUNDLE)
	$(call quiet-command,$(GEN_FORTH_BUNDLE) --bin-to-c efi_runtime_image -o $@ $<,"  GEN   $(TARGET_DIR)$@")

$(ODIR)/target/lib/efi/runtime_load.o: $(EFI_RT_HDR)

# Freestanding compiler runtime helpers (linked after --no-whole-archive)

rt-y := \
	__muldi3.o \
	__udivdi3.o \
	__udivmoddi4.o \
	__umoddi3.o

rt-$(CONFIG_PPC) += crtsavres.o

rt-ti := \
	__udivti3.o \
	__udivmodti4.o \
	__umodti3.o \
	multi3.o

rt-$(if $(CONFIG_HYPE_SERIAL),$(CONFIG_PPC64)) += $(rt-ti)
rt-$(CONFIG_SPARC64) += $(rt-ti)
rt-$(CONFIG_RISCV64) += $(rt-ti)
rt-$(CONFIG_ARM64)   += $(rt-ti)

RT_OBJS := $(addprefix $(ODIR)/target/lib/rt/,$(rt-y))

$(eval $(call add-target-lib,rt,$(RT_OBJS)))
