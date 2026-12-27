#!/usr/bin/env python3
"""Boot the test bzImage under OF Hype and switch between two domains."""

import argparse
import os
from pathlib import Path
import re
import shutil
import sys
import tempfile
import time

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from console import Console, PROMPT


def check(c, disk=False, verify=False, network=False, hvc=False, service=False, smp=False):
    def expect(cmd, result):
        out = c.command(cmd, 60)
        if result not in out:
            raise RuntimeError(f'{cmd!r} returned {out!r}')

    def detach(domain=1):
        start = len(c.log)
        c.key('\x1d', f'Detached from domain {domain}')
        c.wait(PROMPT, 10, start)

    def configure(domain):
        c.key(f'ip link set eth0 up && ip addr add 192.0.2.{domain}/24 dev eth0'
              ' && echo $((12*12))\r', '\n144\r\n', 30)

    def ping(peer):
        c.key(f'ping -c 2 -W 5 192.0.2.{peer}\r',
              '2 packets transmitted, 2 packets received, 0% packet loss', 45)

    c.boot()
    expect('d# 256 mb create-domain', 'Created domain 1')
    if network:
        expect('d# 128 mb create-domain', 'Created domain 2')
        if service:
            expect('d# 32 mb create-domain', 'Created domain 3')
            expect('3 2 serve-disk', 'Disk service connected')
            if smp:
                expect('3 pin-service', 'pinned to APIC 1')
            expect('3 start-domain', 'Domain started')
        else:
            expect('2 0 attach-ramdisk', 'Use 1 to 256')
            expect('2 d# 256 mb attach-ramdisk', 'Not enough domain RAM')
            expect('2 d# 16 mb attach-ramdisk', 'Attached RAM disk')
            expect('2 d# 16 mb attach-ramdisk', 'Disk already assigned')
            expect('2 reset-domain', 'Domain reset')
        expect('1 1 link-network', 'Need two distinct domains')
        expect('1 2 link-network', 'Network connected')
        expect('2 1 link-network', 'Network already connected')
    if disk:
        expect('1 attach-disk virtio0', 'Attached disk')
    if hvc:
        expect('1 use-hvc', 'Linux console set to hvc0')
    expect('1 start-domain', 'Domain started')
    expect('1 console', 'OF Hype guest')
    if disk:
        expect('dev /virtio@10000000 .properties device-end', 'virtio,mmio')
        expect('disk-base rl@ .', '74726976')
        expect('disk-base 8 + rl@ .', ' 2  ok')
        # Reject an out-of-range ring, then a cyclic descriptor chain.
        # Reset the device after each failure and let Linux negotiate it.
        for cmd in (': vr! disk-base + rl! ;', '8 38 vr! fffff000 80 vr! 1 44 vr!'):
            expect(cmd, ' ok')
        expect('disk-base 70 + rl@ .', ' 40  ok')
        for cmd in ('0 70 vr! 1 24 vr! 1 20 vr! f 70 vr!',
                    '100000 4000 erase 101000 100000 l! 10 100008 l! 1 10000c l!',
                    '1 102002 w! 8 38 vr! 100000 80 vr! 102000 90 vr! 103000 a0 vr!',
                    '1 44 vr! 0 50 vr!'):
            expect(cmd, ' ok')
        expect('disk-base 70 + rl@ .', ' 4F  ok')
        expect('0 70 vr! disk-base 60 + rl@ .', ' 0  ok')
    start = len(c.log)
    c.send('boot')
    c.wait(re.compile(rb'OF Hype Linux ready.*# ', re.S), 60, start)
    if hvc:
        c.key('cat /sys/class/tty/console/active\r', '\nhvc0\r\n')
        start = len(c.log)
        c.key('yes abcdefghijklmnop | head -n 500; echo $((543*7))\r',
              '\n3801\r\n', 45)
        if c.text(start).splitlines().count('abcdefghijklmnop') != 500:
            raise RuntimeError('short console output')
    c.key('uname -a\r', 'x86_64 GNU/Linux')
    c.key('sleep 1 && echo $((11*11))\r', '\n121\r\n')
    if disk:
        c.key('mount -t ext2 /dev/vda /mnt && echo $((9*9))\r', '\n81\r\n', 60)
        if verify:
            c.key('wc -c < /mnt/test.bin\r', '327680')
            c.key('cat /mnt/hype-test\r', '\n123456789\r\n')
        else:
            c.key('dd if=/dev/zero of=/mnt/test.bin bs=4096 count=80 && echo $((5*5))\r',
                  '\n25\r\n', 60)
            c.key('echo 123456789 > /mnt/hype-test && sync && echo $((8*8))\r',
                  '\n64\r\n', 60)
        c.key('umount /mnt && echo $((7*7))\r', '\n49\r\n', 60)
    if network:
        configure(1)
    if not verify:
        c.key('sleep 1 && echo $((44*44))\r', '44*44))')
    detach()
    if verify:
        return
    # The detached kernel must still receive timer interrupts.
    time.sleep(2)
    start = len(c.log)
    c.key('1 console\r', 'Ctrl-]')
    c.wait(re.compile(rb'\n1936\r\n'), 15, start)
    detach()
    expect('1 show-registers', 'amd-svm exit=')
    expect('1 stop-domain', 'Domain stopped')
    if not network:
        expect('d# 64 mb create-domain', 'Created domain 2')
    if disk:
        expect('2 attach-disk virtio0', 'Disk already assigned')
    expect('2 start-domain', 'Domain started')
    expect('2 console', 'OF Hype guest')
    if network:
        start = len(c.log)
        c.send('boot')
        c.wait(re.compile(rb'OF Hype Linux ready.*# ', re.S), 90, start)
        c.key('cat /sys/block/vda/size\r', '\n32768\r\n')
        c.key('echo $((123*456)) | dd of=/dev/vda bs=512 conv=sync && sync'
              ' && dd if=/dev/vda bs=512 count=1 2>/dev/null | head -n 1\r',
              '\n56088\r\n', 30)
        configure(2)
        detach(2)
    else:
        expect('6 7 * .', '2A  ok')
        expect('detach', 'Detached from domain 2')
    expect('1 start-domain', 'Domain started')
    if network:
        c.key('2 console\r', 'Ctrl-]')
        ping(1)
        detach(2)
    c.key('1 console\r', 'Ctrl-]')
    if network:
        ping(2)
    c.key('echo $((33*33))\r', '\n1089\r\n')
    detach()
    if network:
        expect('1 unlink-network', 'Network disconnected')
        expect('2 unlink-network', 'No network')
        c.key('2 console\r', 'Ctrl-]')
        c.key('ping -c 1 -W 2 192.0.2.1\r', '100% packet loss', 30)
        detach(2)
    if service:
        out = c.command('3 show-registers')
        if not re.search(r'requests=[1-9]', out):
            raise RuntimeError(f'no service requests: {out}')
        if smp and 'cpu=1' not in out:
            raise RuntimeError(f'service did not run on the AP: {out}')
        expect('3 stop-domain', 'Domain stopped')
        expect('3 destroy-domain', 'Domain destroyed')
        expect('show-domains', 'vda (offline)')
    for i in (1, 2):
        expect(f'{i} stop-domain', 'Domain stopped')
        expect(f'{i} destroy-domain', 'Domain destroyed')
    expect('hype-test', 'unmapped read trapped ok.')


def check_disk_boot(c, hvc):
    """No kernel module. Read /boot/vmlinuz through the guest FCode driver."""
    c.boot()
    for command, result in [('d# 128 mb create-domain', 'Created domain 1'),
                            ('1 attach-disk virtio0', 'Attached disk'),
                            *([('1 use-hvc', 'hvc0')] if hvc else []),
                            ('1 start-domain', 'Domain started'),
                            ('1 console', 'OF Hype guest'),
                            ('printenv boot-device', r'disk:,\boot\vmlinuz'),
                            (r'dir disk:,\boot', 'vmlinuz')]:
        out = c.command(command, 60)
        if result not in out:
            raise RuntimeError(f'{command!r} returned {out!r}')
    start = len(c.log)
    c.send('boot')
    c.wait(re.compile(rb'OF Hype disk root ready.*# ', re.S), 180, start)
    c.key('cat /proc/mounts\r', ' / ext2 ro,')
    c.key('uname -a\r', 'x86_64 GNU/Linux')
    if hvc:
        c.key('cat /sys/class/tty/console/active\r', '\nhvc0\r\n')
    start = len(c.log)
    c.key('\x1d', 'Detached from domain 1')
    c.wait(PROMPT, 10, start)


def check_control(c):
    """Boot Linux on a disk service using only delegated commands."""
    def expect(command, result):
        out = c.command(command, 60)
        if result not in out:
            raise RuntimeError(f'{command!r} returned {out!r}')

    c.boot()
    expect('d# 32 mb create-domain', 'Created domain 1')
    expect('1 d# 160 mb grant-control', 'Control granted')
    expect('1 start-domain', 'Domain started')
    expect('1 console', 'OF Hype guest')
    expect('d# 32 ctl-create . d# 128 ctl-create .', ' 2 3  ok')
    expect('2 3 ctl-disk .', ' 1  ok')
    expect('2 ctl-start . 3 ctl-boot .', ' 1 1  ok')
    expect('detach', 'Detached from domain 1')
    start = len(c.log)
    c.send('3 console')
    c.wait(re.compile(rb'OF Hype Linux ready.*# ', re.S), 90, start)
    c.key('cat /sys/block/vda/size\r', '\n32768\r\n')
    start = len(c.log)
    c.key('\x1d', 'Detached from domain 3')
    c.wait(PROMPT, 10, start)
    expect('1 console', 'Ctrl-]')
    expect('3 ctl-stop . 3 ctl-destroy .', ' 1 1  ok')
    expect('2 ctl-stop . 2 ctl-destroy .', ' 1 1  ok')
    expect('detach', 'Detached from domain 1')
    expect('1 stop-domain', 'Domain stopped')
    expect('1 destroy-domain', 'Domain destroyed')
    expect('hype-test', 'unmapped read trapped ok.')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('-b', '--build', type=Path, default=Path('obj-hype'))
    parser.add_argument('-i', '--interactive', action='store_true',
                        help='open a serial console instead of running the test')
    parser.add_argument('--qemu', default='qemu-system-x86_64')
    parser.add_argument('--hvc', action='store_true',
                        help='test Linux on the virtio console in domain 1')
    parser.add_argument('--control', action='store_true',
                        help='launch Linux and a block server from a control guest')
    parser.add_argument('--service', action='store_true',
                        help='give the second Linux guest a disk served by a third guest')
    parser.add_argument('--network', action='store_true',
                        help='exercise an isolated pair of Linux guests')
    parser.add_argument('--disk', type=Path,
                        help='writable raw ext2 image (tests modify only a temporary copy)')
    parser.add_argument('--boot-disk', type=Path,
                        help='boot /boot/vmlinuz and a read-only root from an ext2 snapshot')
    parser.add_argument('kernel', type=Path, nargs='?')
    parser.add_argument('--smp', action='store_true',
                        help='run the service guest on the second TCG CPU')
    args = parser.parse_args()
    if args.smp:
        args.service = True
    if args.boot_disk:
        if args.kernel or args.disk or args.control or args.network or args.service:
            parser.error('--boot-disk replaces the kernel and data disk')
        if not args.boot_disk.is_file():
            parser.error('--boot-disk needs an existing regular file')
    elif not args.kernel:
        parser.error('supply a kernel or --boot-disk')
    if args.control and (args.disk or args.network or args.service or args.hvc or args.interactive):
        parser.error('--control runs a standalone test')
    if args.service:
        args.network = True
    build = args.build / 'obj-amd64'
    if args.kernel and not 0 < args.kernel.stat().st_size <= 8 * 1024 * 1024:
        parser.error('the optional boot module must fit in 8 MiB')
    modules = [build / 'openbios-amd64.dict']
    if args.kernel:
        modules.append(args.kernel)
    command = [args.qemu, '-machine', 'q35,accel=tcg', '-cpu', 'max,+svm,+npt,enforce',
               '-m', '640', '-display', 'none', '-monitor', 'none', '-serial', 'stdio',
               '-nic', 'none', '-kernel', build / 'openbios.multiboot',
               '-initrd', ','.join(map(str, modules))]

    if args.smp:
        command.extend(['-smp', '2,cores=2,threads=1'])

    def attach(image):
        path = str(image.resolve()).replace(',', ',,')
        mode = 'snapshot=on' if args.boot_disk else 'cache=writethrough'
        command.extend(['-drive', f'if=none,id=data,file={path},format=raw,{mode}',
                        '-device', 'virtio-blk-pci,drive=data,disable-legacy=on,write-cache=off'])

    def run(verify=False):
        with Console(command) as c:
            try:
                if args.boot_disk:
                    return check_disk_boot(c, args.hvc)
                if args.control:
                    return check_control(c)
                check(c, bool(args.disk), verify, args.network and not verify,
                      args.hvc, args.service and not verify, args.smp)
            finally:
                print(c.text())

    if args.disk and not args.disk.is_file():
        parser.error('--disk needs an existing regular file')
    if args.boot_disk:
        attach(args.boot_disk)
    if args.interactive:
        if args.disk:
            attach(args.disk)
        os.execvp(args.qemu, command)
    if not args.disk:
        return run()
    with tempfile.TemporaryDirectory() as tmp:
        image = Path(tmp) / 'test.ext2'
        shutil.copyfile(args.disk, image)
        attach(image)
        run()
        run(verify=True)


if __name__ == '__main__':
    main()
