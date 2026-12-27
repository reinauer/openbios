#!/bin/sh
# Build a small Linux test payload in a disposable Debian container.
# See COPYING for license details.
set -eu
if [ "$#" -ne 1 ]; then
    echo "Usage: $0 output-directory" >&2
    exit 2
fi
mkdir -p "$1"
docker run --rm -i -v "$(cd "$1" && pwd):/out" debian:13 sh -es <<'BUILD'
export DEBIAN_FRONTEND=noninteractive
dpkg --add-architecture amd64
apt-get update -qq
apt-get install -y -qq --no-install-recommends linux-source-6.12 gcc-x86-64-linux-gnu \
    make gcc libc6-dev flex bison bc libssl-dev libelf-dev xz-utils perl cpio e2fsprogs
cd /tmp
# Never format or replace a user's existing backing image.
if [ ! -e /out/blank.ext2 ]; then
    truncate -s 16M blank.ext2
    mkfs.ext2 -q -F blank.ext2
    cp -n blank.ext2 /out/
fi
apt-get download busybox-static:amd64
dpkg-deb -x busybox-static*.deb /tmp/busy
cat >/tmp/init <<'INIT'
#!/bin/sh
/bin/busybox --install -s /bin
mount -t proc proc /proc
mount -t sysfs sysfs /sys
mount -t devtmpfs devtmpfs /dev
echo 'OF Hype Linux ready'
exec /bin/sh -i
INIT
cat >/tmp/files <<'FILES'
dir /root 755 0 0
dir /bin 755 0 0
dir /dev 755 0 0
dir /mnt 755 0 0
dir /sys 755 0 0
dir /proc 755 0 0
dir /tmp 1777 0 0
nod /dev/console 600 0 0 c 5 1
nod /dev/null 666 0 0 c 1 3
file /bin/busybox /tmp/busy/usr/bin/busybox 755 0 0
slink /bin/sh busybox 777 0 0
file /init /tmp/init 755 0 0
FILES
tar xf /usr/src/linux-source-6.12.tar.xz
cd linux-source-6.12
export ARCH=x86_64 CROSS_COMPILE=x86_64-linux-gnu-
make tinyconfig
scripts/config -e 64BIT -e PRINTK -e TTY -e SERIAL_8250 -e SERIAL_8250_CONSOLE \
    -e EARLY_PRINTK -e BLK_DEV_INITRD --set-str INITRAMFS_SOURCE /tmp/files \
    -e BINFMT_ELF -e BINFMT_SCRIPT -e PROC_FS -e SYSFS -e SYSCTL -e FUTEX \
    -e POSIX_TIMERS -e SHMEM -e TMPFS -e FILE_LOCKING -e MULTIUSER \
    -e UNIX98_PTYS -e KERNEL_GZIP -d KERNEL_XZ -d SMP -d ACPI -d PCI \
    -d RANDOMIZE_BASE -e RELOCATABLE -d CPU_MITIGATIONS -d STACKPROTECTOR \
    -d X86_5LEVEL -d X86_MCE -d X86_IOPL_IOPERM -d X86_VSYSCALL_EMULATION \
    -d X86_X2APIC -d HIGH_RES_TIMERS -d NO_HZ_IDLE -e HZ_PERIODIC \
    -e NET -e PACKET -e UNIX -e INET -e NETDEVICES -e NET_CORE -e VIRTIO_NET \
    -e BLOCK -e BLK_DEV -e VIRTIO_MENU -e VIRTIO_MMIO -e VIRTIO_MMIO_CMDLINE_DEVICES \
    -e VIRTIO_CONSOLE -e VIRTIO_BLK -e DEVTMPFS -e DEVTMPFS_MOUNT -e EXT2_FS \
    -e HZ_100 -d HZ_250 -e DEBUG_KERNEL -e BUG -e KALLSYMS
make olddefconfig
cp .config /out/kernel.config
for opt in VIRTIO_CONSOLE VIRTIO_NET INET VIRTIO_BLK VIRTIO_MMIO_CMDLINE_DEVICES DEVTMPFS_MOUNT EXT2_FS; do
    grep -qx "CONFIG_${opt}=y" .config || { echo "Missing $opt"; exit 1; }
done
make -j8 bzImage
cp arch/x86/boot/bzImage /out/
# A complete disk boot needs only this filesystem and the host dictionary.
# Build from scratch in /tmp and preserve any existing user copy.
if [ ! -e /out/root.ext2 ]; then
    cd /tmp
    mkdir -p root/bin root/sbin root/boot root/dev root/proc root/sys root/tmp root/mnt
    cp busy/usr/bin/busybox root/bin/
    cp /out/bzImage root/boot/vmlinuz
    for tool in sh cat echo ls uname mount umount sync dd ip ping ps sleep dmesg grep head tail; do
        ln -s busybox "root/bin/$tool"
    done
    cat >root/sbin/init <<'INIT'
#!/bin/sh
mount -t proc proc /proc
mount -t sysfs sysfs /sys
mount -t tmpfs tmpfs /tmp
echo 'OF Hype disk root ready'
exec /bin/sh -i
INIT
    chmod 755 root/sbin/init
    truncate -s 32M root.ext2
    mkfs.ext2 -q -F -d root root.ext2
    cp -n root.ext2 /out/
fi
BUILD
