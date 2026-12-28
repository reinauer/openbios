#!/bin/sh
# Build a Linux test kernel with a matching static BusyBox initramfs.
# See COPYING for license details.
set -eu
usage()
{
    echo "Usage: $0 arm64|riscv64|ppc64|sparc64 output-directory" >&2
    exit 2
}
[ "$#" = 2 ] || usage
case $1 in
    arm64|riscv64|ppc64|sparc64) ;;
    *) usage ;;
esac
mkdir -p "$2"
docker run --rm -i -e SUN4V_REAL="${SUN4V_REAL:-0}" -v "$(cd "$2" && pwd):/out" \
    -v "$(cd "$(dirname "$0")/../../hypervisor" && pwd):/hype:ro" \
    -v "$(cd "$(dirname "$0")" && pwd):/src:ro" debian:13 sh -es -- "$1" <<'BUILD'
export DEBIAN_FRONTEND=noninteractive
arch=$1
case $arch in
    sparc64) triple=sparc64 ;;
    arm64) triple=aarch64 ;;
    riscv64) triple=riscv64 ;;
    ppc64) triple=powerpc64le; arch=ppc64el ;;
esac
cross=
if [ "$(dpkg --print-architecture)" != "$arch" ]; then
    [ "$arch" = sparc64 ] || dpkg --add-architecture "$arch"
    cross=gcc-$triple-linux-gnu
fi
apt-get update -qq
apt-get install -y -qq --no-install-recommends linux-source-6.12 $cross \
    make gcc libc6-dev flex bison bc libssl-dev libelf-dev xz-utils perl cpio
cd /tmp
tar xf /usr/src/linux-source-6.12.tar.xz
dir=/tmp/build-$arch
mkdir -p "$dir"
if [ "$arch" = sparc64 ]; then
    # Debian 13 does not publish a sparc64 busybox-static package.
    sed -i 's/^Types: deb$/Types: deb deb-src/' /etc/apt/sources.list.d/debian.sources
    apt-get update -qq
    apt-get install -y -qq --no-install-recommends libc6-dev-sparc64-cross dpkg-dev bzip2
    apt-get source busybox
    (
        cd busybox-*/
        make defconfig
        # The old tc applet uses CBQ definitions absent from Linux 6.12.
        sed -i 's/^# CONFIG_STATIC is not set/CONFIG_STATIC=y/;s/^CONFIG_TC=y/# CONFIG_TC is not set/' .config
        make -j6 CROSS_COMPILE=sparc64-linux-gnu- </dev/null
        mkdir -p "$dir/busy/usr/bin"
        cp busybox "$dir/busy/usr/bin/"
    )
else
    apt-get download busybox-static:$arch
    dpkg-deb -x busybox-static*_${arch}.deb "$dir/busy"
fi
cat >"$dir/guest-init" <<'INIT'
#!/bin/sh
/bin/busybox --install -s /bin
mount -t proc proc /proc
mount -t sysfs sysfs /sys
mount -t devtmpfs devtmpfs /dev
echo 'OF Hype Linux ready'
exec /bin/sh -i
INIT
if [ "$arch" = sparc64 ]; then
    # Give the interactive shell a controlling terminal on hvc0.
    sed -i 's|^exec /bin/sh -i$|exec /bin/setsid -c /bin/sh -i </dev/hvc0 >/dev/hvc0 2>\&1|' "$dir/guest-init"
fi
cat >"$dir/files" <<FILES
dir /root 755 0 0
dir /bin 755 0 0
dir /dev 755 0 0
dir /mnt 755 0 0
dir /sys 755 0 0
dir /proc 755 0 0
dir /tmp 1777 0 0
nod /dev/console 600 0 0 c 5 1
nod /dev/null 666 0 0 c 1 3
file /bin/busybox $dir/busy/usr/bin/busybox 755 0 0
slink /bin/sh busybox 777 0 0
file /init $dir/guest-init 755 0 0
FILES
cd /tmp/linux-source-6.12
case $arch in
sparc64)
    export ARCH=sparc64 CROSS_COMPILE=sparc64-linux-gnu-
    # The 6.12.122 backport assigns FMODE_NONOTIFY the same bit as
    # SPARC __O_TMPFILE. Keep the kernel's uniqueness check intact.
    if grep -q '^SUBLEVEL = 122$' Makefile; then
        sed -i '/^#define FMODE_NONOTIFY[[:space:]]/s/1 << 25/1U << 30/' include/linux/fs.h
    fi
    # Stock Niagara bypasses real translations. The patched emulator
    # supports the original Linux real-address ASIs and TLB refills.
    if [ "$SUN4V_REAL" != 1 ]; then
        sed -i -e 's/ASI_PHYS_USE_EC/ASI_N/g' \
               -e 's/ASI_QUAD_LDD_PHYS_4V/ASI_NUCLEUS_QUAD_LDD/g' \
            arch/sparc/include/asm/tsb.h arch/sparc/kernel/tsb.S \
            arch/sparc/kernel/sun4v_tlb_miss.S
    fi
    cp /src/sun4v-io.c /hype/guest.h drivers/tty/hvc/
    echo 'obj-y += sun4v-io.o' >>drivers/tty/hvc/Makefile
    cat >>arch/sparc/Kconfig <<'KCONFIG'

config OF_HYPE
    def_bool y
    select HVC_DRIVER
    select VIRTIO
KCONFIG
    opts="-d SMP -d VT -d VIRTIO_MMIO -e RTC_HCTOSYS" ;;
ppc64el)
    cp /src/ppc64-virtio.c arch/powerpc/platforms/pseries/
    echo 'obj-y += ppc64-virtio.o' >>arch/powerpc/platforms/pseries/Makefile
    export ARCH=powerpc CROSS_COMPILE=powerpc64le-linux-gnu-
    opts="-e PPC64 -e PPC_BOOK3S_64 -e PPC_PSERIES -e PPC_RADIX_MMU
          -e PPC_RADIX_MMU_DEFAULT -e PPC_4K_PAGES -d PPC_64K_PAGES
          -e CPU_LITTLE_ENDIAN -d CPU_BIG_ENDIAN -e HVC_CONSOLE
          -e HVC_IRQ -e PPC_EARLY_DEBUG -e PPC_EARLY_DEBUG_LPAR
          -e PPC_UDBG_16550 -d PPC_SPLPAR -d PPC_POWERNV -e ALTIVEC
          -e VSX -e HVC_DRIVER -d PPC_KERNEL_PCREL -d STRICT_KERNEL_RWX
          -d STRICT_MODULE_RWX -d RELOCATABLE
          -d PPC_64S_HASH_MMU_DEFAULT -e PPC_64S_HASH_MMU" ;;
riscv64) export ARCH=riscv CROSS_COMPILE=riscv64-linux-gnu-
    opts="-e NONPORTABLE -e RISCV_SBI -e RISCV_SBI_V01 -e HVC_RISCV_SBI
          -e SERIAL_EARLYCON_RISCV_SBI -e FPU -d RISCV_ISA_V
          -e RISCV_ISA_C -d SMP -e ARCH_VIRT" ;;
arm64) export ARCH=arm64 CROSS_COMPILE=aarch64-linux-gnu-
    opts="-e ARCH_VIRT -e SERIAL_AMBA_PL011
          -e SERIAL_AMBA_PL011_CONSOLE -e ARM_GIC -d ARM64_SVE
          -d ARM64_SME -d ARM64_PTR_AUTH -d ARM64_MTE
          -d ARM64_BTI_KERNEL -e ARM_PSCI_FW" ;;
esac
make O="$dir" tinyconfig
scripts/config --file "$dir/.config" -e 64BIT -e MMU -e PRINTK -e TTY -e BLOCK -e BLK_DEV \
    -e BLK_DEV_INITRD --set-str INITRAMFS_SOURCE "$dir/files" \
    -e BINFMT_ELF -e BINFMT_SCRIPT -e PROC_FS -e SYSFS -e SYSCTL -e FUTEX \
    -e POSIX_TIMERS -e SHMEM -e TMPFS -e FILE_LOCKING -e MULTIUSER \
    -e UNIX98_PTYS -d ACPI -d PCI -d RANDOMIZE_BASE -d STACKPROTECTOR \
    -d HIGH_RES_TIMERS -d NO_HZ_IDLE -e HZ_PERIODIC -e HZ_100 -d HZ_250 \
    -e VIRTIO_MENU -e VIRTIO_MMIO -e VIRTIO_BLK -e DEVTMPFS -e EXT2_FS \
    -e DEBUG_KERNEL -e BUG -e KALLSYMS $opts
make O="$dir" olddefconfig
cp "$dir/.config" /out/$1.config
if [ "$arch" = ppc64el ] || [ "$arch" = sparc64 ]; then
    make O="$dir" -j6 vmlinux
    "${CROSS_COMPILE}objcopy" -O binary "$dir/vmlinux" "/out/$1.Image"
    exit
fi
make O="$dir" -j6 Image
cp "$dir/arch/$ARCH/boot/Image" /out/$arch.Image
BUILD
