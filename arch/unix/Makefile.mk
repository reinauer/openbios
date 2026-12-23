# Hosted Unix target build rules

FORTH_INCDIRS += $(SRCDIR)/arch/unix

OPENBIOS_UNIX_DICT_SRCS := arch/unix/tree.fs

$(eval $(call add-dict,openbios-unix,openbios,$(OPENBIOS_UNIX_DICT_SRCS)))

$(ODIR)/target/arch/unix/%.o: EXTRA_CFLAGS := -DBOOTSTRAP

unix-y := \
	unix.o \
	boot.o \
	blk.o

unix-$(CONFIG_PLUGINS) += plugins.o

UNIX_OBJS := $(addprefix $(ODIR)/target/arch/unix/,$(unix-y))

UNIX_LIBS := \
	$(ODIR)/libbootstrap.a \
	$(ODIR)/libopenbios.a \
	$(ODIR)/liblibc.a

$(ODIR)/openbios-unix: $(UNIX_OBJS) $(UNIX_LIBS)
	$(call quiet-command,$(CC) $(CFLAGS) -rdynamic $(LIBDL_LDFLAGS) -o $@ $^,"  LINK  $(TARGET_DIR)$@")

TARGET_EXECUTABLES += $(ODIR)/openbios-unix
