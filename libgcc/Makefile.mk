# Freestanding compiler runtime helpers (linked without --whole-archive)

libgcc-y := \
	ashldi3.o \
	ashrdi3.o \
	__lshrdi3.o \
	__divdi3.o \
	__udivdi3.o \
	__udivmoddi4.o \
	__umoddi3.o

libgcc-$(CONFIG_PPC) += crtsavres.o

libgcc-ti := \
	__divti3.o \
	__udivti3.o \
	__udivmodti4.o \
	__umodti3.o \
	multi3.o \
	__negti2.o

libgcc-$(CONFIG_SPARC64) += $(libgcc-ti)
libgcc-$(CONFIG_RISCV64) += $(libgcc-ti)
libgcc-$(CONFIG_ARM64)   += $(libgcc-ti)

LIBGCC_OBJS := $(addprefix $(ODIR)/target/libgcc/,$(libgcc-y))

$(eval $(call add-target-lib,gcc,$(LIBGCC_OBJS)))
