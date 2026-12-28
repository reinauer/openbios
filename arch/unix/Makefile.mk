# Hosted Unix target build rules

FORTH_INCDIRS += $(SRCDIR)/arch/unix

OPENBIOS_UNIX_DICT_SRCS := arch/unix/tree.fs

$(eval $(call add-dict,openbios-unix,openbios,$(OPENBIOS_UNIX_DICT_SRCS)))

$(ODIR)/target/include/unix-dict.h: $(ODIR)/openbios-unix.dict $(GEN_FORTH_BUNDLE)
	$(call quiet-command,$(GEN_FORTH_BUNDLE) --bin-to-c openbios_dict_data --compress -o $@ $<,"  GEN   $(TARGET_DIR)$@")

$(ODIR)/target/arch/unix/unix.o: $(ODIR)/target/include/unix-dict.h
$(ODIR)/target/arch/unix/%.o: EXTRA_CFLAGS := -DBOOTSTRAP

unix-y := \
	unix.o \
	boot.o \
	blk.o

unix-$(CONFIG_PLUGINS) += plugins.o

UNIX_OBJS := $(addprefix $(ODIR)/target/arch/unix/,$(unix-y))

UNIX_LIBS := \
	$(ODIR)/libbootstrap.a \
	$(ODIR)/libopenbios.a

UNAME_S := $(shell uname -s)
ifeq ($(UNAME_S),Darwin)
LIBDL_LDFLAGS ?=
PLUGIN_EXT := .dylib
PLUGIN_SO_FLAGS := -dynamiclib -undefined dynamic_lookup
else
LIBDL_LDFLAGS ?= -ldl
PLUGIN_EXT := .so
PLUGIN_SO_FLAGS := -shared
endif

$(ODIR)/openbios-unix: $(UNIX_OBJS) $(UNIX_LIBS)
	$(call quiet-command,$(CC) $(CFLAGS) -rdynamic $(LIBDL_LDFLAGS) -o $@ $^,"  LINK  $(TARGET_DIR)$@")

TARGET_EXECUTABLES += $(ODIR)/openbios-unix

ifeq ($(CONFIG_PLUGINS),y)
$(ODIR)/plugins/plugin_pci$(PLUGIN_EXT): $(SRCDIR)/arch/unix/plugins/plugin_pci/plugin_pci.c
	@mkdir -p $(dir $@)
	$(call quiet-command,$(CC) $(CFLAGS) $(INCLUDES) -fPIC $(PLUGIN_SO_FLAGS) -o $@ $<,"  PLUG  $(TARGET_DIR)$@")

TARGET_EXECUTABLES += $(ODIR)/plugins/plugin_pci$(PLUGIN_EXT)
endif

QMAKE ?= $(shell command -v qmake6 2>/dev/null || command -v qmake 2>/dev/null)

$(ODIR)/plugins/qt/qt_rom.fc: $(SRCDIR)/arch/unix/plugins/plugin_qt/qt_rom.fs
	@mkdir -p $(dir $@)
	$(call quiet-command,$(TOKE) -o $@ $<,"  TOKE  $(TARGET_DIR)$@")

$(ODIR)/plugins/qt/qbuild/fcode.h: $(ODIR)/plugins/qt/qt_rom.fc
	@mkdir -p $(dir $@)
	@echo "  GEN   $(TARGET_DIR)$@"
	@printf "static const unsigned char qt_fcode[] = {\n" > $@
	@od -An -tx1 -v $< | awk '{ for (i = 1; i <= NF; i++) printf " 0x%s,", $$i; printf "\n"; }' >> $@
	@printf "};\n" >> $@

plugin-qt: $(ODIR)/plugins/qt/qbuild/fcode.h
	@test -n "$(QMAKE)" || (echo "Error: qmake6/qmake not found"; exit 1)
	@mkdir -p $(ODIR)/plugins/qt/qbuild
	TOPDIR="$(SRCDIR)" ABSOINC="$(abspath $(ODIR)/target/include)" $(QMAKE) -o $(ODIR)/plugins/qt/Makefile.qmake $(SRCDIR)/arch/unix/plugins/plugin_qt/plugin_qt.pro
	$(MAKE) -C $(ODIR)/plugins/qt -f Makefile.qmake
	@mkdir -p $(ODIR)/plugins
	@rm -f "$(ODIR)/plugins/plugin_qt$(PLUGIN_EXT)"
	@if [ -f "$(ODIR)/plugins/qt/qbuild/libplugin_qt$(PLUGIN_EXT)" ]; then \
		cp -f "$(ODIR)/plugins/qt/qbuild/libplugin_qt$(PLUGIN_EXT)" "$(ODIR)/plugins/plugin_qt$(PLUGIN_EXT)"; \
	elif [ -f "$(ODIR)/plugins/qt/libplugin_qt.1.0.0$(PLUGIN_EXT)" ]; then \
		cp -f "$(ODIR)/plugins/qt/libplugin_qt.1.0.0$(PLUGIN_EXT)" "$(ODIR)/plugins/plugin_qt$(PLUGIN_EXT)"; \
	elif [ -f "$(ODIR)/plugins/qt/libplugin_qt$(PLUGIN_EXT)" ]; then \
		cp -f "$(ODIR)/plugins/qt/libplugin_qt$(PLUGIN_EXT)" "$(ODIR)/plugins/plugin_qt$(PLUGIN_EXT)"; \
	elif [ -f "$(ODIR)/plugins/qt/qbuild/libplugin_qt.so.1.0.0" ]; then \
		cp -f "$(ODIR)/plugins/qt/qbuild/libplugin_qt.so.1.0.0" "$(ODIR)/plugins/plugin_qt$(PLUGIN_EXT)"; \
	fi

.PHONY: plugin-qt
