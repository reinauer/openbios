-include config-host.mak

all: info build

info:
	@echo "Building OpenBIOS for $(TARGETS)"

clean:
	@echo "Cleaning up..."
	@for dir in $(ODIRS); do \
		$(MAKE) -C $$dir clean; \
	done

build: start-build
	@failed=; for dir in $(ODIRS); do \
		$(MAKE) -C $$dir > $$dir/build.log 2>&1 && echo "ok." || \
		{ echo "error:"; tail -15 $$dir/build.log; failed="$$failed $$dir"; }; \
	done; \
	if [ -n "$$failed" ]; then echo "These failed:$$failed"; exit 1; fi

SUBDIR_RULES := $(patsubst %,subdir-%,$(TARGETS))
SUBDIR_MAKEFLAGS := $(if $(V),,--no-print-directory)

quiet-command = $(if $(V),$1,$(if $(2),@echo $2 && $1, @$1))

build-verbose: start-build $(SUBDIR_RULES)

subdir-%:
	$(call quiet-command,$(MAKE) $(SUBDIR_MAKEFLAGS) -C obj-$* V="$(V)" all,)

start-build:
	@echo "Building..."

%_defconfig:
	@sh config/scripts/switch-arch $*

check:
	@python3 tests/run.py $(CHECKFLAGS)

run:
	@echo "Running..."
	@for dir in $(ODIRS); do \
		$$dir/openbios-unix; \
	done

# The CD starts with the first of the x86 targets
ISO_ODIR := $(firstword $(filter %/obj-x86 %/obj-amd64,$(ODIRS)))

ifneq ($(ISO_ODIR),)
# mkisofs writes the boot information into the boot loader, so use a copy
$(ISO_ODIR)/openbios.iso: $(ISO_ODIR)/openbios-builtin.elf
	@rm -rf $(ISO_ODIR)/iso && cp -R utils/iso $(ISO_ODIR)/iso
	@mkisofs -input-charset UTF-8 -r -b boot/grub/stage2_eltorito -no-emul-boot \
	-boot-load-size 4 -boot-info-table -o $@ $(ISO_ODIR)/iso $^

runiso: $(ISO_ODIR)/openbios.iso
	qemu-system-x86_64 -cdrom $^
else
runiso:
	@echo "Configure x86 or amd64 first"; exit 1
endif

.PHONY: all info clean build build-verbose start-build check run runiso
