# ARM64 (AArch64) architecture and board build rules

BOARD_DIR := arch/arm64/boards/qemu-virt

FORTH_INCDIRS += $(SRCDIR)/arch/arm64 $(SRCDIR)/$(BOARD_DIR)

OPENBIOS_ARM64_DICT_SRCS := \
	arch/arm64/cpu.fs \
	$(BOARD_DIR)/tree.fs \
	$(BOARD_DIR)/init.fs

$(eval $(call add-dict,openbios-arm64,openbios,$(OPENBIOS_ARM64_DICT_SRCS)))

arm64-y := \
	arch/arm64/entry.o \
	arch/arm64/arch.o \
	$(BOARD_DIR)/board.o

ARM64_OBJS := $(addprefix $(ODIR)/target/,$(arm64-y))

$(ODIR)/target/arch/arm64/%.o: EXTRA_CFLAGS := -I$(SRCDIR)/arch/arm64

$(eval $(call add-target-lib,arm64,$(ARM64_OBJS)))

ARM64_LIBS := \
	$(ODIR)/libarm64.a \
	$(ODIR)/libbootstrap.a \
	$(ODIR)/libopenbios.a \
	$(ODIR)/liblibc.a

$(ODIR)/target/include/static-dict.h: $(ODIR)/openbios-arm64.dict $(ODIR)/forthstrap
	$(call quiet-command,$(ODIR)/forthstrap -x -D $@ -d $< </dev/null,"  GEN   $(TARGET_DIR)$@")

$(ODIR)/target/libopenbios/builtin_dict.o: $(ODIR)/target/include/static-dict.h

$(ODIR)/openbios-builtin.elf: $(ODIR)/target/libopenbios/builtin_dict.o $(ARM64_LIBS) $(ODIR)/libgcc.a
	$(call quiet-command,$(LD) --warn-common -z noexecstack -N -T $(SRCDIR)/$(BOARD_DIR)/ldscript -o $@.nostrip $(ODIR)/target/libopenbios/builtin_dict.o --whole-archive $(ARM64_LIBS) --no-whole-archive $(ODIR)/libgcc.a,"  LINK  $(TARGET_DIR)$@")
	$(call quiet-command,$(NM) $@.nostrip | sort > $(ODIR)/openbios-builtin.syms,"  GEN   $(TARGET_DIR)$@.syms")
	$(call quiet-command,$(STRIP) $@.nostrip -o $@,"  STRIP $(TARGET_DIR)$@")

TARGET_EXECUTABLES += $(ODIR)/openbios-builtin.elf
