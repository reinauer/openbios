# Freestanding C library

LIBC_OBJS := \
	$(ODIR)/target/libc/ctype.o \
	$(ODIR)/target/libc/misc.o \
	$(ODIR)/target/libc/string.o \
	$(ODIR)/target/libc/vsprintf.o

$(eval $(call add-target-lib,libc,$(LIBC_OBJS)))
