# SPARC32 architecture build rules

FORTH_INCDIRS += $(SRCDIR)/arch/sparc32

ifeq ($(CONFIG_SUN4C),y)
OPENBIOS_SPARC32_DICT_SRCS := \
	arch/sparc32/cpu.fs \
	arch/sparc32/bus.fs \
	arch/sparc32/tree-sun4c.fs \
	arch/sparc32/init.fs \
	arch/common/sparc.fs \
	arch/sparc32/platform-sun4c.fs
else
OPENBIOS_SPARC32_DICT_SRCS := \
	arch/sparc32/cpu.fs \
	arch/sparc32/bus.fs \
	arch/sparc32/tree.fs \
	arch/sparc32/init.fs \
	arch/common/sparc.fs \
	arch/sparc32/platform.fs
endif

$(eval $(call add-dict,openbios-sparc32,openbios,$(OPENBIOS_SPARC32_DICT_SRCS)))

SPARC32_OBJS := \
	$(ODIR)/target/arch/sparc32/common.o \
	$(ODIR)/target/arch/sparc32/lib.o \
	$(ODIR)/target/arch/sparc32/boot.o \
	$(ODIR)/target/arch/sparc32/context.o \
	$(ODIR)/target/arch/sparc32/switch.o \
	$(ODIR)/target/arch/sparc32/udiv.o \
	$(ODIR)/target/arch/sparc32/sys_info.o \
	$(ODIR)/target/arch/sparc32/ofmem_sparc32.o \
	$(ODIR)/target/arch/sparc32/romvec.o \
	$(ODIR)/target/arch/sparc32/call-romvec.o \
	$(ODIR)/target/arch/sparc32/entry.o \
	$(ODIR)/target/arch/sparc32/vectors.o

ifeq ($(CONFIG_SUN4C),y)
SPARC32_OBJS += \
	$(ODIR)/target/arch/sparc32/sun4c.o \
	$(ODIR)/target/arch/sparc32/mul-v7.o \
	$(ODIR)/target/arch/sparc32/mmu-sun4c.o
else
SPARC32_OBJS += \
	$(ODIR)/target/arch/sparc32/openbios.o \
	$(ODIR)/target/arch/sparc32/iommu.o \
	$(ODIR)/target/arch/sparc32/console.o \
	$(ODIR)/target/arch/sparc32/mmu-srmmu.o
endif

$(eval $(call add-target-lib,sparc32,$(SPARC32_OBJS)))

SPARC32_LIBS := \
	$(ODIR)/libsparc32.a \
	$(ODIR)/libbootstrap.a \
	$(ODIR)/libopenbios.a

ifeq ($(CONFIG_SUN4C),y)

# A ROM image: a starter that finds the memory and unpacks the firmware and
# its Forth part there
SUN4C_ROM_SIZE := 262144
SUN4C_ROM := $(ODIR)/target/arch/sparc32/rom
SUN4C_ROM_OBJS := $(addprefix $(SUN4C_ROM)/,start-sun4c.o sun4c.o lzma.o payload.o)

$(ODIR)/openbios-sun4c.elf: $(SPARC32_LIBS) $(ODIR)/librt.a $(SRCDIR)/arch/sparc32/ldscript
	$(call quiet-command,$(LD) --warn-common -N --defsym=IMAGE_SPAN=0x40000 -T $(SRCDIR)/arch/sparc32/ldscript -o $@ --whole-archive $(SPARC32_LIBS) --no-whole-archive $(ODIR)/librt.a,"  LINK  $(TARGET_DIR)$@")
	$(call quiet-command,$(NM) $@ | sort > $(ODIR)/openbios-sun4c.syms,"  GEN   $(TARGET_DIR)$@.syms")

$(ODIR)/sun4c-image.bin: $(ODIR)/openbios-sun4c.elf
	$(call quiet-command,$(OBJCOPY) -O binary --pad-to=$$(( ($$($(NM) $< | sed -n 's/^\([0-9a-f]*\) . _bss$$/0x\1/p') + 7) & ~7 )) $< $@,"  GEN   $(TARGET_DIR)$@")

$(ODIR)/sun4c-payload.lzma: $(ODIR)/sun4c-image.bin $(ODIR)/openbios-sparc32.vtf
	$(call quiet-command,cat $^ | xz --format=lzma -9e > $@,"  LZMA  $(TARGET_DIR)$@")

$(SUN4C_ROM)/rom-sizes.h: $(ODIR)/sun4c-image.bin $(ODIR)/openbios-sparc32.vtf
	@mkdir -p $(@D)
	@echo "#define IMAGE_SIZE $$(($$(wc -c < $<)))" > $@
	@echo "#define PAYLOAD_SIZE $$(($$(cat $^ | wc -c)))" >> $@

$(SUN4C_ROM)/sun4c.o: $(SUN4C_ROM)/rom-sizes.h
$(SUN4C_ROM)/sun4c.o: CFLAGS += -I$(SUN4C_ROM)

$(SUN4C_ROM)/payload.o: $(ODIR)/sun4c-payload.lzma

$(ODIR)/openbios-sun4c.rom: $(SUN4C_ROM_OBJS) $(ODIR)/librt.a $(SRCDIR)/arch/sparc32/rom/ldscript
	$(call quiet-command,$(LD) -N --defsym=ROM_VA=0xfe000000 --defsym=RAM_VA=0xfe080000 -T $(SRCDIR)/arch/sparc32/rom/ldscript -o $(ODIR)/sun4c-rom.elf $(SUN4C_ROM_OBJS) $(ODIR)/librt.a,"  LINK  $(TARGET_DIR)$@")
	$(call quiet-command,$(OBJCOPY) -O binary --gap-fill=0xff --pad-to=$$((0xfe000000 + $(SUN4C_ROM_SIZE))) $(ODIR)/sun4c-rom.elf $@,"  GEN   $(TARGET_DIR)$@")
	@size=$$(($$(wc -c < $@))); test $$size -eq $(SUN4C_ROM_SIZE) || { echo "$@ has $$size bytes, more than the ROM" >&2; rm -f $@; exit 1; }

TARGET_EXECUTABLES += $(ODIR)/openbios-sun4c.rom

else ifeq ($(CONFIG_IMAGE_ELF_EMBEDDED),y)

$(ODIR)/target/include/static-dict.h: $(ODIR)/openbios-sparc32.vtf $(GEN_FORTH_BUNDLE)
	$(call quiet-command,$(GEN_FORTH_BUNDLE) --bin-to-c openbios_dict_data --compress -o $@ $<,"  GEN   $(TARGET_DIR)$@")

$(ODIR)/target/lib/builtin_dict.o: $(ODIR)/target/include/static-dict.h

$(ODIR)/openbios-builtin.elf: $(ODIR)/target/lib/builtin_dict.o $(SPARC32_LIBS) $(ODIR)/librt.a
	$(call quiet-command,$(LD) --warn-common -N --defsym=IMAGE_SPAN=0x200000 -T $(SRCDIR)/arch/sparc32/ldscript -o $@.nostrip $(ODIR)/target/lib/builtin_dict.o --whole-archive $(SPARC32_LIBS) --no-whole-archive $(ODIR)/librt.a,"  LINK  $(TARGET_DIR)$@")
	$(call quiet-command,$(NM) $@.nostrip | sort > $(ODIR)/openbios-builtin.syms,"  GEN   $(TARGET_DIR)$@.syms")
	$(call quiet-command,$(STRIP) $@.nostrip -o $@,"  STRIP $(TARGET_DIR)$@")

TARGET_EXECUTABLES += $(ODIR)/openbios-builtin.elf

endif
