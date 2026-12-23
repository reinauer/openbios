# RISC-V 64-bit architecture and board build rules

BOARD_DIR := arch/riscv64/boards/qemu-virt

FORTH_INCDIRS += $(SRCDIR)/arch/riscv64 $(SRCDIR)/$(BOARD_DIR)

OPENBIOS_RISCV64_DICT_SRCS := \
	arch/riscv64/cpu.fs \
	$(BOARD_DIR)/tree.fs \
	$(BOARD_DIR)/init.fs

$(eval $(call add-dict,openbios-riscv64,openbios,$(OPENBIOS_RISCV64_DICT_SRCS)))

riscv64-y := \
	arch/riscv64/entry.o \
	arch/riscv64/arch.o \
	$(BOARD_DIR)/board.o

RISCV64_OBJS := $(addprefix $(ODIR)/target/,$(riscv64-y))

$(ODIR)/target/arch/riscv64/%.o: EXTRA_CFLAGS := -I$(SRCDIR)/arch/riscv64

$(eval $(call add-target-lib,riscv64,$(RISCV64_OBJS)))

RISCV64_LIBS := \
	$(ODIR)/libriscv64.a \
	$(ODIR)/libbootstrap.a \
	$(ODIR)/libopenbios.a \
	$(ODIR)/liblibc.a

$(ODIR)/target/include/static-dict.h: $(ODIR)/openbios-riscv64.dict $(ODIR)/forthstrap
	$(call quiet-command,$(ODIR)/forthstrap -x -D $@ -d $< </dev/null,"  GEN   $(TARGET_DIR)$@")

$(ODIR)/target/libopenbios/builtin_dict.o: $(ODIR)/target/include/static-dict.h

$(ODIR)/openbios-builtin.elf: $(ODIR)/target/libopenbios/builtin_dict.o $(RISCV64_LIBS) $(ODIR)/libgcc.a
	$(call quiet-command,$(LD) --warn-common -z noexecstack -N -T $(SRCDIR)/$(BOARD_DIR)/ldscript -o $@.nostrip $(ODIR)/target/libopenbios/builtin_dict.o --whole-archive $(RISCV64_LIBS) --no-whole-archive $(ODIR)/libgcc.a,"  LINK  $(TARGET_DIR)$@")
	$(call quiet-command,$(NM) $@.nostrip | sort > $(ODIR)/openbios-builtin.syms,"  GEN   $(TARGET_DIR)$@.syms")
	$(call quiet-command,$(STRIP) $@.nostrip -o $@,"  STRIP $(TARGET_DIR)$@")

TARGET_EXECUTABLES += $(ODIR)/openbios-builtin.elf
