#!/usr/bin/env python3
"""Exercise the Intel backend on a VMX-enabled Bochs build, via COM1."""

import argparse
import os
from pathlib import Path
import select
import struct
import subprocess
import tempfile
import time
import tty


def make_disk(tmp, build, prefix, locked_off, kernel):
    # OpenBIOS has a single ELF32 load segment for Multiboot.
    elf = (build / 'openbios.multiboot').read_bytes()
    dictionary = (build / 'openbios-amd64.dict').read_bytes()
    entry, ph = struct.unpack_from('<II', elf, 24)
    kind, offset, _, pa, length, memsize = struct.unpack_from('<6I', elf, ph)
    if (elf[:5] != b'\x7fELF\x01' or kind != 1 or pa != 0x100000 or
            pa + memsize > 0x800000 or not pa <= entry < pa + length):
        raise ValueError('unexpected Multiboot image layout')
    dict_lba = 1 + (length + 511) // 512
    kernel_lba = dict_lba + (len(dictionary) + 511) // 512
    end = kernel_lba + (len(kernel) + 511) // 512
    if end > 16 * 16 * 63:
        raise ValueError('firmware exceeds the size of the test disk')

    feature_control = 1 if locked_off else 5
    subprocess.run([prefix + 'as', '--32', '--defsym', f'ENTRY={entry}',
                    '--defsym', f'FEATURE_CONTROL={feature_control}',
                    '--defsym', f'MODULES={2 if kernel else 1}',
                    '--defsym', f'KERNEL_SIZE={len(kernel)}',
                    '--defsym', f'KERNEL_LBA={kernel_lba}',
                    '--defsym', f'DICT_SIZE={len(dictionary)}',
                    '--defsym', f'DICT_LBA={dict_lba}', '--defsym', f'END_LBA={end}',
                    Path(__file__).resolve().with_name('boot.S'), '-o', 'boot.o'],
                   cwd=tmp, check=True)
    subprocess.run([prefix + 'ld', '-m', 'elf_i386', '--oformat', 'binary',
                    '-Ttext', '0x7c00', '-o', 'boot.img', 'boot.o'], cwd=tmp, check=True)
    with (tmp / 'boot.img').open('r+b') as disk:
        disk.seek(512)
        disk.write(elf[offset:offset + length])
        disk.seek(dict_lba * 512)
        disk.write(dictionary)
        disk.seek(kernel_lba * 512)
        disk.write(kernel)
        disk.truncate(16 * 16 * 63 * 512)


def prompt(proc, fd, command=''):
    if command:
        # Do not overrun the emulated UART while the interpreter echoes.
        for ch in command.encode():
            os.write(fd, bytes([ch]))
            time.sleep(0.045)
        # Drain the PTY immediately once the command starts printing.
        if command != '\x1d':
            os.write(fd, b'\r')
            if command == 'spin':
                time.sleep(0.5)
                os.write(fd, b'\x1d')
    out = bytearray()
    deadline = time.monotonic() + 180
    while not out.endswith((b'\n0 > ', b'\n[guest 1] 0 > ', b'\n[guest 2] 0 > ')):
        if proc.poll() is not None or time.monotonic() >= deadline:
            raise RuntimeError(f'no Forth prompt after {command!r}: {out[-512:]!r}')
        if select.select([fd], [], [], 0.2)[0]:
            out.extend(os.read(fd, 4096))
    print(out.decode('latin1'), end='', flush=True)
    return out


def check(tmp, bochs, fd, port, locked_off, kernel, channels, hvc, service):
    (tmp / 'bochsrc').write_text(f"""megs: 256
cpu: model=corei7_skylake_x, count=1, ips=5000000, reset_on_triple_fault=0, ignore_bad_msrs=0
romimage: file="{bochs}/bios/BIOS-bochs-legacy"
vgaromimage: file="{bochs}/bios/VGABIOS-lgpl/VGABIOS-lgpl-latest.bin"
display_library: nogui
ata0-master: type=disk, path=boot.img, mode=flat, cylinders=16, heads=16, spt=63
boot: disk
log: bochs.log
panic: action=fatal
com1: enabled=1, mode=term, dev={port}
""")
    with subprocess.Popen([bochs / 'bochs', '-q', '-f', 'bochsrc'], cwd=tmp,
                          stdin=subprocess.DEVNULL) as proc:
        try:
            prompt(proc, fd)
            props = prompt(proc, fd, 'dev /hypervisor .properties device-end')
            status = b'"disabled"' if locked_off else b'"okay"'
            if b'"intel-vmx"' not in props or status not in props:
                raise RuntimeError('unexpected VMX probe result')
            if b'locked=1' not in prompt(proc, fd, '.vmx'):
                raise RuntimeError('missing feature control report')
            if b'walk4=1 WB=1 INVEPT=1' not in prompt(proc, fd, '.ept'):
                raise RuntimeError('missing EPT capabilities')
            for cmd in ('hype-test', 'test /hypervisor'):
                out = prompt(proc, fd, cmd)
                if locked_off:
                    if b'intel-vmx VMX outside SMX' not in out or b'failed.' not in out:
                        raise RuntimeError('expected VMX to be unavailable')
                elif b'intel-vmx HYPE hypercall, unmapped read trapped ok.' not in out:
                    raise RuntimeError('Intel VMX/EPT test failed')
            if service:
                from service import check_service

                def expect(cmd, text):
                    if text.encode() not in prompt(proc, fd, cmd):
                        raise RuntimeError(f'service command failed: {cmd!r}')

                check_service(expect)
            elif channels:
                for command, expected in [
                    ('d# 32 mb create-domain', b'Created domain 1'),
                    ('d# 32 mb create-domain', b'Created domain 2'),
                    ('1 2 link-domains', b'Channel connected'),
                    ('1 start-domain', b'Domain started'),
                    ('1 console', b'OF Hype guest'),
                    ('" hello" send-message .', b' -1  ok'),
                    ('detach', b'Detached from domain 1'),
                    ('2 start-domain', b'Domain started'),
                    ('2 console', b'OF Hype guest'),
                    ('receive-message type', b' hello ok'),
                    ('detach', b'Detached from domain 2'),
                    ('1 reset-domain', b'Domain reset'),
                    ('2 console', b'[guest 2]'),
                    ('channel-peer .', b' 0  ok'),
                    ('detach', b'Detached from domain 2'),
                ]:
                    if expected not in prompt(proc, fd, command):
                        raise RuntimeError(f'channel command failed: {command!r}')
            elif kernel and not locked_off:
                prompt(proc, fd, 'd# 128 mb create-domain')
                # Export only the temporary boot disk built by make_disk().
                if b'Attached disk' not in prompt(proc, fd, '1 attach-disk ide0'):
                    raise RuntimeError('cannot attach the Bochs test disk')
                if hvc and b'hvc0' not in prompt(proc, fd, '1 use-hvc'):
                    raise RuntimeError('cannot enable the virtio console')
                prompt(proc, fd, '1 start-domain')
                prompt(proc, fd, '1 console')
                for ch in b'boot\r':
                    os.write(fd, bytes([ch]))
                    time.sleep(0.045)
                deadline = time.monotonic() + 300
                out = bytearray()
                sent = False
                while time.monotonic() < deadline:
                    if select.select([fd], [], [], 0.2)[0]:
                        data = os.read(fd, 4096)
                        print(data.decode('latin1'), end='', flush=True)
                        out.extend(data)
                        if b'OF Hype Linux ready' in out and not sent:
                            for ch in b'cat /sys/block/vda/size && uname -a\r':
                                os.write(fd, bytes([ch]))
                                time.sleep(0.045)
                            sent = True
                        if b'GNU/Linux' in out or out.endswith(b'\n0 > '):
                            break
                if hvc and b'[hvc0] enabled' not in out:
                    raise RuntimeError('virtio console did not take over')
                if b'16128' not in out or b'GNU/Linux' not in out:
                    raise RuntimeError('Linux did not answer uname')
                prompt(proc, fd, '\x1d')
            elif not locked_off:
                for command, expected in [
                    ('d# 32 mb create-domain', b'Created domain 1'),
                    ('1 start-domain', b'Domain started'),
                    ('1 console', b'OF Hype guest'),
                    ('2 ms 1 .', b' 1  ok'),
                    (': twice dup + ;', b' ok'),
                    ('detach', b'Detached from domain 1'),
                    ('1 stop-domain', b'Domain stopped'),
                    ('1 start-domain', b'Domain started'),
                    ('1 console', b'[guest 1] 0 > '),
                    ('3 twice .', b' 6  ok'),
                    (': spin begin again ;', b' ok'),
                    ('spin', b'Detached from domain 1'),
                    ('1 show-registers', b'intel-vmx exit=34'),
                    ('1 reset-domain', b'Domain reset'),
                    ('1 start-domain', b'Domain started'),
                    ('1 console', b'OF Hype guest'),
                    ('\x1d', b'Detached from domain 1'),
                    ('1 stop-domain', b'Domain stopped'),
                    ('1 destroy-domain', b'Domain destroyed'),
                ]:
                    if expected not in prompt(proc, fd, command):
                        raise RuntimeError(f'domain command failed: {command!r}')
            if b' 3  ok' not in prompt(proc, fd, '1 2 + .'):
                raise RuntimeError('Forth calculation failed after VM exit')
        except Exception:
            if (tmp / 'bochs.log').exists():
                print((tmp / 'bochs.log').read_text(errors='replace')[-1200:])
            raise
        finally:
            proc.kill()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('bochs', type=Path, help='directory containing bochs and bios/')
    parser.add_argument('-b', '--build', type=Path, default=Path('.'))
    parser.add_argument('--prefix', default='x86_64-elf-', help='GNU binutils prefix')
    parser.add_argument('--locked-off', action='store_true',
                        help='model firmware that locks VMX off')
    parser.add_argument('--linux', type=Path, help='boot a test bzImage with built-in initramfs')
    parser.add_argument('--channels', action='store_true', help='test shared pages on VMX')
    parser.add_argument('--hvc', action='store_true', help='select the Linux virtio console')
    parser.add_argument('--service', action='store_true', help='test the disk service guest')
    args = parser.parse_args()
    if args.service and (args.linux or args.channels or args.locked_off):
        parser.error('--service runs by itself and requires VMX')
    if args.hvc and not args.linux:
        parser.error('--hvc requires --linux')
    if args.channels and (args.linux or args.locked_off):
        parser.error('--channels uses two OpenBIOS guests and requires VMX')
    if args.linux and args.locked_off:
        parser.error('--linux requires VMX')
    kernel = args.linux.read_bytes() if args.linux else b''
    with tempfile.TemporaryDirectory() as name:
        tmp = Path(name)
        make_disk(tmp, args.build / 'obj-amd64', args.prefix, args.locked_off, kernel)
        master, slave = os.openpty()
        try:
            tty.setraw(slave)
            check(tmp, args.bochs.resolve(), master, os.ttyname(slave), args.locked_off,
                  kernel, args.channels, args.hvc, args.service)
        finally:
            os.close(master)
            os.close(slave)


if __name__ == '__main__':
    main()
