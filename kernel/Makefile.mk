# Host forthstrap tool and target Forth bootstrap library

FORTHSTRAP_OBJS := \
	$(ODIR)/host/kernel/dict.o \
	$(ODIR)/host/kernel/bootstrap.o \
	$(ODIR)/host/kernel/forth.o \
	$(ODIR)/host/kernel/stack.o

$(ODIR)/forthstrap: $(FORTHSTRAP_OBJS)
	$(call quiet-command,$(HOSTCC) $(HOSTCFLAGS) -o $@ $^," HOSTCC $(TARGET_DIR)$@")

HOST_EXECUTABLES += $(ODIR)/forthstrap

BOOTSTRAP_OBJS := \
	$(ODIR)/target/kernel/dict.o \
	$(ODIR)/target/kernel/forth.o \
	$(ODIR)/target/kernel/stack.o

$(eval $(call add-target-lib,bootstrap,$(BOOTSTRAP_OBJS)))
