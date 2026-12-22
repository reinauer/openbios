
include			../../config/Makefile.top

SUBDIRS			= 
BRIQ			= $(CONFIG_BRIQ:y=briq)
XTARGETS		= $(BRIQ) ppc
DICTIONARIES		= $(BRIQ)

INCLUDES		= -I../../kernel -I../../kernel/include \
			  -I$(ODIR)/include

#############################################################################

briq-OBJS		= briq/init.o briq/main.o briq/briq.o briq/vfd.o \
			  ofmem.o briq/methods.o briq/tree.o \
			  misc.o briq/kernel.o

ppc-OBJS		= $(KOBJS) $(MODULE_LIBS) \
			  $(FS_LIBS) $(DRIVER_LIBS) $(LIBC_LIBS)

all-$(CONFIG_BRIQ)	+= $(ODIR)/briq.image
all-$(CONFIG_MPC107)	+= $(ODIR)/mpc107.image


#############################################################################

briq-SRC		= ppc.fs briq/tree.fs briq/briq.fs $(ARCHDICT_SRC)

$(ODIR)/briq/kernel.o:	$(ODIR)/include/briq-dict.h

$(ODIR)/include/briq-dict.h: $(ODIR)/briq.dict
	test -d $(dir $@) || $(INSTALL) -d $(dir $@)
	@echo "static const char forth_dictionary[] = {" > $@
	@cat $< | hexdump -ve '1/0 "\t" 8/1 "0x%02x, " 1/0 "\n"' \
		| sed 's/0x  ,//g' >> $@
	@echo "};" >> $@

#############################################################################

$(ODIR)/briq.image: $(ODIR)/start.o $(ODIR)/timebase.o $(ODIR)/libbriq.a $(ODIR)/libppc.a
	@printf "= Building %-22s : " $@
	building=
	$(LD) -g -Ttext=0x01e01000 -Bstatic $^ $(LIBGCC) -o $@
	@nm $@ | sort > $(ODIR)/briq.syms
	#strip -g $@
	@echo "ok"

$(ODIR)/mpc107.image:
	@echo "BUILDING mpc107.image (not yet implemented)"

clean-local:
	$(RM) $(ODIR)/*.image $(ODIR)/*.syms

include			Makefile.asm
include			$(rules)/Rules.make
include			$(rules)/Rules.forth
