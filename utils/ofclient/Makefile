PROGRAM := ofclient
OBJECTS := of1275.o of1275_io.o ofclient.o

ARCH ?= ppc
CC   := $(CROSS_COMPILE)gcc
LD   := $(CROSS_COMPILE)ld

# The sources are older than C99
CFLAGS  := -m32 -std=gnu89 -ffreestanding -fno-stack-protector -O2
LDFLAGS := -s -N -Ttext 0x200000 -e _start

ifeq ($(ARCH),x86)
CFLAGS  += -fno-pic
LDFLAGS += -melf_i386
else
CFLAGS  += -msoft-float
LDFLAGS += -melf32ppc
endif

$(PROGRAM): $(OBJECTS)
	$(LD) $(LDFLAGS) -Map $(PROGRAM).map -o $(PROGRAM) $(OBJECTS)

clean:
	rm -f $(OBJECTS)

distclean: clean
	rm -f $(PROGRAM) $(PROGRAM).map
