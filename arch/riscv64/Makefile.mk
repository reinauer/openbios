# RISC-V 64-bit architecture and board build rules

SBI_BASE := 0x80200000
ifeq ($(CONFIG_BOARD_VISIONFIVE2),y)
BOARD_DIR := arch/riscv64/boards/visionfive2
SBI_BASE := 0x40200000
else ifeq ($(CONFIG_BOARD_RISCV_SERVER_REF),y)
BOARD_DIR := arch/riscv64/boards/riscv-server-ref
else
BOARD_DIR := arch/riscv64/boards/qemu-virt
BOARD_FS := arch/common/qemu-virt.fs
endif

FORTH_INCDIRS += $(SRCDIR)/arch/riscv64 $(SRCDIR)/$(BOARD_DIR)

OPENBIOS_RISCV64_DICT_SRCS := \
	$(BOARD_DIR)/tree.fs \
	arch/common/pci-ecam.fs \
	$(BOARD_DIR)/init.fs \
	$(BOARD_FS)

$(eval $(call add-dict,openbios-riscv64,openbios,$(OPENBIOS_RISCV64_DICT_SRCS) $(HYPE_FS)))

riscv64-y := \
	arch/riscv64/entry.o \
	arch/riscv64/arch.o \
	$(BOARD_DIR)/board.o

riscv64-$(CONFIG_EFI) += arch/riscv64/efi.o arch/riscv64/efi_entry.o

RISCV64_OBJS := $(addprefix $(ODIR)/target/,$(riscv64-y)) $(HYPE_OBJS)

$(ODIR)/target/arch/riscv64/%.o: EXTRA_CFLAGS := -I$(SRCDIR)/arch/riscv64

$(eval $(call add-target-lib,riscv64,$(RISCV64_OBJS)))

RISCV64_LIBS := \
	$(ODIR)/libriscv64.a \
	$(ODIR)/libbootstrap.a \
	$(ODIR)/libopenbios.a

$(ODIR)/target/include/static-dict.h: $(ODIR)/openbios-riscv64.dict $(GEN_FORTH_BUNDLE)
	$(call quiet-command,$(GEN_FORTH_BUNDLE) --bin-to-c openbios_dict_data --compress -o $@ $<,"  GEN   $(TARGET_DIR)$@")

$(ODIR)/target/lib/builtin_dict.o: $(ODIR)/target/include/static-dict.h

RISCV64_LINK = $(LD) --warn-common -z noexecstack -N $(1) -T $(SRCDIR)/arch/riscv64/ldscript -o $@.nostrip $(ODIR)/target/lib/builtin_dict.o --whole-archive $(RISCV64_LIBS) --no-whole-archive $(ODIR)/librt.a
RISCV64_DEPS := $(SRCDIR)/arch/riscv64/ldscript \
	$(ODIR)/target/lib/builtin_dict.o $(RISCV64_LIBS) $(ODIR)/librt.a

# For S-mode, where OpenSBI starts the next stage
$(ODIR)/openbios-sbi.elf: $(RISCV64_DEPS)
	$(call quiet-command,$(call RISCV64_LINK,--defsym=FW_BASE=$(SBI_BASE)),"  LINK  $(TARGET_DIR)$@")
	$(call quiet-command,$(STRIP) $@.nostrip -o $@,"  STRIP $(TARGET_DIR)$@")

TARGET_EXECUTABLES += $(ODIR)/openbios-sbi.elf
ifeq ($(CONFIG_RISCV_SMODE_ONLY),y)
$(ODIR)/openbios-sbi.bin: $(ODIR)/openbios-sbi.elf
	$(call quiet-command,$(TARGET)objcopy -O binary $< $@,"  BIN   $(TARGET_DIR)$@")
TARGET_EXECUTABLES += $(ODIR)/openbios-sbi.bin
else
# For M-mode, at the start of the RAM
$(ODIR)/openbios-builtin.elf: $(RISCV64_DEPS)
	$(call quiet-command,$(call RISCV64_LINK),"  LINK  $(TARGET_DIR)$@")
	$(call quiet-command,$(NM) $@.nostrip | sort > $(ODIR)/openbios-builtin.syms,"  GEN   $(TARGET_DIR)$@.syms")
	$(call quiet-command,$(STRIP) $@.nostrip -o $@,"  STRIP $(TARGET_DIR)$@")

TARGET_EXECUTABLES += $(ODIR)/openbios-builtin.elf
endif

# Optional second stage for U-Boot SPL. Use the DTBs from the board build.
ifeq ($(CONFIG_BOARD_VISIONFIVE2),y)
OPENSBI_DIR ?= opensbi/platform/generic/firmware
DTB_DIR ?= .
VF2_DTC_FLAGS := -I dts -O dtb -i $(OPENSBI_DIR) -i $(DTB_DIR) -i .
VF2_DTBS := $(addprefix $(DTB_DIR)/jh7110-starfive-visionfive-2-,v1.2a.dtb v1.3b.dtb)
$(ODIR)/visionfive2.itb: $(SRCDIR)/$(BOARD_DIR)/fit.its $(ODIR)/openbios-sbi.bin \
		$(OPENSBI_DIR)/fw_dynamic.bin $(VF2_DTBS)
	$(call quiet-command,mkimage -D "$(VF2_DTC_FLAGS)" -f $< $@,"  FIT   $(TARGET_DIR)$@")
endif
