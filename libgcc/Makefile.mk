# Freestanding compiler runtime helpers (linked without --whole-archive)

libgcc-y := \
	__udivdi3.o \
	__udivmoddi4.o \
	__umoddi3.o

libgcc-$(CONFIG_PPC) += crtsavres.o

libgcc-ti := \
	__udivti3.o \
	__udivmodti4.o \
	__umodti3.o \
	multi3.o

libgcc-$(CONFIG_SPARC64) += $(libgcc-ti)
libgcc-$(CONFIG_RISCV64) += $(libgcc-ti)
libgcc-$(CONFIG_ARM64)   += $(libgcc-ti)

LIBGCC_OBJS := $(addprefix $(ODIR)/target/libgcc/,$(libgcc-y))

$(eval $(call add-target-lib,gcc,$(LIBGCC_OBJS)))
