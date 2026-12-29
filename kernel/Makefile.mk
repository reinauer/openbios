# Host VTForth compiler and target VTForth C-ABI bridge library

VTFORTH_DIR := $(SRCDIR)/kernel/vtforth
VTFORTH_SRCS := $(wildcard $(VTFORTH_DIR)/*.fs)

# Map OpenBIOS ARCH to VTForth --arch name
ifeq ($(ARCH),arm64)
VTF_ARCH := aarch64
else ifeq ($(ARCH),x86)
VTF_ARCH := i386
else ifeq ($(CONFIG_SPARC32),y)
VTF_ARCH := sparc
else ifeq ($(CONFIG_RISCV64),y)
VTF_ARCH := riscv64
else
VTF_ARCH := $(ARCH)
endif

# Detect host VTForth target for self-hosting stage1
HOST_UNAME_SM := $(shell uname -sm)
ifeq ($(HOST_UNAME_SM),Darwin arm64)
VTF_HOST_TARGET := s" aarch64" s" macos" set-target
else ifeq ($(HOST_UNAME_SM),Linux aarch64)
VTF_HOST_TARGET := s" aarch64" s" linux" set-target
else ifeq ($(HOST_UNAME_SM),Linux arm64)
VTF_HOST_TARGET := s" aarch64" s" linux" set-target
else ifeq ($(HOST_UNAME_SM),Linux riscv64)
VTF_HOST_TARGET := s" riscv64" s" linux" set-target
else
VTF_HOST_TARGET := s" amd64" s" linux" set-target
endif

VTF_BOOT_BIN := $(ODIR)/host/vtforth/vtforth_boot
VTF_HOST_BIN := $(ODIR)/host/vtforth/vtforth
VTF_KERNEL_IMG := $(ODIR)/openbios-kernel.vtf
GEN_FORTH_BUNDLE := $(ODIR)/host/gen-forth-bundle

$(GEN_FORTH_BUNDLE): $(SRCDIR)/kernel/gen_forth_bundle.c
	@mkdir -p $(dir $@)
	$(call quiet-command,$(HOSTCC) -std=c99 -O2 -Wall -Wextra -Werror $< -o $@," HOSTCC $(TARGET_DIR)$@")

$(VTF_BOOT_BIN): $(VTFORTH_DIR)/boot/vtforth_boot.c
	@mkdir -p $(dir $@)
	$(call quiet-command,$(HOSTCC) -std=c99 -O2 -Wall -Wextra -Werror $< -o $@," HOSTCC $(TARGET_DIR)$@")

$(VTF_HOST_BIN): $(VTF_BOOT_BIN) $(VTFORTH_SRCS)
	@mkdir -p $(dir $@)
	@rm -f $@
	$(call quiet-command,cd $(VTFORTH_DIR) && $(abspath $(VTF_BOOT_BIN)) vtforth.fs -e '$(VTF_HOST_TARGET) s" $(abspath $@)" build-self bye',"  VTF   $(TARGET_DIR)$@")

$(VTF_KERNEL_IMG): $(VTF_HOST_BIN) $(VTFORTH_SRCS)
	@mkdir -p $(dir $@)
	$(call quiet-command,cd $(VTFORTH_DIR) && $(abspath $(VTF_HOST_BIN)) --profile firmware --pie --arch $(VTF_ARCH) --os openbios $(if $(CONFIG_SMALL_FORTH),--small) --build-self -o $(abspath $@),"  VTF   $(TARGET_DIR)$@")

# Loads the sources of a dictionary, to find unknown words
DICTCHECK := $(ODIR)/host/dictcheck

$(DICTCHECK): $(SRCDIR)/kernel/dictcheck.fs $(VTF_HOST_BIN) $(VTFORTH_SRCS)
	@cat $< $(VTFORTH_DIR)/openbios_boot.fs > $(abspath $@).fs
	$(call quiet-command,cd $(VTFORTH_DIR) && $(abspath $(VTF_HOST_BIN)) --native-only --profile firmware --full --entry DICT-CHECK -o $(abspath $@) $(abspath $@).fs,"  VTF   $(TARGET_DIR)$@")

HOST_EXECUTABLES += $(VTF_HOST_BIN)

BOOTSTRAP_OBJS := \
	$(ODIR)/target/kernel/bridge.o

ifeq ($(CONFIG_HOST_UNIX),y)
$(ODIR)/target/kernel/bridge.o: EXTRA_CFLAGS := -DBOOTSTRAP
endif

$(eval $(call add-target-lib,bootstrap,$(BOOTSTRAP_OBJS)))
