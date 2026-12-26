# ARM 32-bit (ARMv7-A) architecture and board build rules

BOARD_DIR := arch/arm/boards/qemu-virt

FORTH_INCDIRS += $(SRCDIR)/arch/arm $(SRCDIR)/$(BOARD_DIR)

OPENBIOS_ARM_DICT_SRCS := \
	$(BOARD_DIR)/tree.fs \
	$(BOARD_DIR)/init.fs \
	arch/common/pci-ecam.fs \
	arch/common/qemu-virt.fs

$(eval $(call add-dict,openbios-arm,openbios,$(OPENBIOS_ARM_DICT_SRCS)))

arm-y := \
	arch/arm/entry.o \
	arch/arm/arch.o \
	$(BOARD_DIR)/board.o

ARM_OBJS := $(addprefix $(ODIR)/target/,$(arm-y))

$(ODIR)/target/arch/arm/%.o: EXTRA_CFLAGS := -I$(SRCDIR)/arch/arm

$(eval $(call add-target-lib,arm,$(ARM_OBJS)))

ARM_LIBS := \
	$(ODIR)/libarm.a \
	$(ODIR)/libbootstrap.a \
	$(ODIR)/libopenbios.a

$(ODIR)/target/include/static-dict.h: $(ODIR)/openbios-arm.dict $(GEN_FORTH_BUNDLE)
	$(call quiet-command,$(GEN_FORTH_BUNDLE) --bin-to-c openbios_dict_data --compress -o $@ $<,"  GEN   $(TARGET_DIR)$@")

$(ODIR)/target/lib/builtin_dict.o: $(ODIR)/target/include/static-dict.h

$(ODIR)/openbios-builtin.elf: $(ODIR)/target/lib/builtin_dict.o $(ARM_LIBS) $(ODIR)/librt.a
	$(call quiet-command,$(LD) --warn-common -z noexecstack -N -T $(SRCDIR)/$(BOARD_DIR)/ldscript -o $@.nostrip $(ODIR)/target/lib/builtin_dict.o --whole-archive $(ARM_LIBS) --no-whole-archive $(ODIR)/librt.a,"  LINK  $(TARGET_DIR)$@")
	$(call quiet-command,$(NM) $@.nostrip | sort > $(ODIR)/openbios-builtin.syms,"  GEN   $(TARGET_DIR)$@.syms")
	$(call quiet-command,$(STRIP) $@.nostrip -o $@,"  STRIP $(TARGET_DIR)$@")

TARGET_EXECUTABLES += $(ODIR)/openbios-builtin.elf
