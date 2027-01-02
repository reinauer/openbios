# The tests
#
# Copyright (C) 2026 Stefan Reinauer
#
# See the file "COPYING" for further information about
# the copyright and warranty status of this work.

import hashlib
import ipaddress
import math
import json
import os
import random
import re
import shutil
import socket
import struct
import subprocess
import sys
import uuid
import time

import image
import signing
import machines
import webserver
import wifiap
from console import ConsoleError, PROMPT

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)

CASES = []


class Skip(Exception):
    pass


def case(name, *traits, params=None, unless=()):
    """Register a test for the machines that have all TRAITS.

    PARAMS is a function that returns the list of variants for a machine."""
    def register(fn):
        CASES.append((name, set(traits), set(unless), params, fn))
        return fn
    return register


def cases_for(machine):
    for name, traits, unless, params, fn in CASES:
        if traits <= machine.traits and not unless & machine.traits:
            for p in params(machine) if params else [None]:
                yield name if p is None else '%s-%s' % (name, p), fn, p


def equal(got, want, what):
    assert got == want, '%s: got %r, expected %r' % (what, got, want)


def number(console, expression):
    """The value of a Forth expression, as an unsigned number."""
    out = console.command('hex ' + expression + ' u.')
    m = re.search(r'([0-9A-Fa-f]+) +ok', out)
    assert m, '%s: %r' % (expression, out)
    return int(m.group(1), 16)


def prop(console, node, name):
    """The value of a property as bytes, or None."""
    out = console.command('hex " %s" " %s" find-package drop '
                          'get-package-property if ." none" else bounds ?do '
                          'i c@ 100 or u. loop then' % (name, node))
    if 'none' in out:
        return None
    assert 'ok' in out, out
    return bytes(int(x, 16) & 0xff for x in re.findall(r'\b1..\b', out))


def cells(data):
    return [int.from_bytes(data[i:i + 4], 'big')
            for i in range(0, len(data), 4)]


BAD = re.compile(r'INCORRECT|WRONG NUMBER|undefined word|[Ee]xception|'
                 r'[Uu]nderflow|\bfault|\babort')


def run_source(console, path):
    """Type a Forth source file, and look at the answer to every line."""
    with open(path) as f:
        lines = f.read().split('\n')
    failed = []
    for n, line in enumerate(lines, 1):
        line = line.expandtabs().rstrip()
        if not line.strip() or line.lstrip().startswith('\\ '):
            continue
        if line == 'bye':
            break
        if line == '{ ACCEPT-TEST -> }':
            # This one reads a line
            start = len(console.log)
            console.send(line)
            console.wait(re.compile(rb'CHARACTERS:\s*'), 10, start)
            console.send('hello')
            console.wait(re.compile(rb'RECEIVED: "hello"'), 10, start)
            console.wait(re.compile(rb'[\r\n]0 > $'), 10, start)
            continue
        out = console.command(line)
        if BAD.search(out):
            failed.append('%s:%d: %s\n    %s' % (os.path.basename(path), n,
                                                 line, out.strip()))
    assert not failed, '\n'.join(failed)


@case('forth')
def test_forth(t):
    with t.boot() as c:
        if t.machine.target == 'mrcoffee':
            # There is only room for some of it
            run_source(c, os.path.join(ROOT, 'forth/bootstrap/hayes.fs'))
            return
        run_source(c, os.path.join(ROOT, 'forth/bootstrap/hayes.fs'))
        run_source(c, os.path.join(HERE, 'forth/ieee1275.fs'))
        run_source(c, os.path.join(HERE, 'forth/devices.fs'))
        equal(c.command('depth .').split()[0], '0', 'stack depth')


def visionfive2_display(c):
    """Does this version of QEMU have the display of the board?"""
    return 'yes' in c.command('" /display" find-dev '
                              '[if] drop ." y" ." es" [then]')


@case('handoff', 'visionfive2', params=lambda m: (2, 4, 8))
def test_visionfive2(t, gib):
    """OpenSBI owns the low 2 MiB and starts a U74, never the S7."""
    with t.boot(['-m', '%dG' % gib], reset=True) as c:
        assert 'StarFive VisionFive 2 (4 x SiFive U74)' in c.text()
        equal(cells(prop(c, '/chosen', 'boot-hartid')), [1], 'boot hart')
        equal(cells(prop(c, '/cpus', 'timebase-frequency')), [4000000], 'timer')
        for hart in range(1, 5):
            cpu = '/cpus/cpu@%d' % hart
            equal(cells(prop(c, cpu, 'reg')), [hart], cpu)
            assert prop(c, cpu, 'riscv,isa').startswith(b'rv64imafdc')
        equal(cells(prop(c, '/serial', 'reg-shift')), [2], 'UART spacing')
        equal(cells(prop(c, '/serial', 'reg-io-width')), [4], 'UART width')
        equal(cells(prop(c, '/serial', 'interrupts')), [32], 'UART IRQ')
        # The picture has 16 MiB of its own, if this QEMU has the display
        end = 0x40000000 + (gib << 30)
        parts = [(0x40200000, end)]
        if visionfive2_display(c):
            parts = [(0x40200000, 0xb0000000), (0xb1000000, end)]
        want = []
        for first, last in parts:
            for n in first, last - first:
                want += [n >> 32, n & 0xffffffff]
        equal(cells(prop(c, '/memory', 'reg')), want, 'memory')
        equal(cells(prop(c, '/pci', 'reg')), [9, 0x40000000, 0, 0x1000000],
              'PCI configuration window')
        equal(number(c, 'depth'), 0, 'stack depth')
        if gib == 8:
            start = len(c.log)
            c.send('reset-all')
            c.wait(re.compile(rb'(?s)OpenBIOS.*[\r\n]0 > $'), 60, start)
        c.send('power-off')
        equal(c.proc.wait(timeout=10), 0, 'shutdown')


def visionfive2_dtb(t):
    if not shutil.which('fdtput'):
        raise Skip('fdtput is required to edit the board device tree')
    dtb = t.path('boot.dtb')
    qemu = t.machine.command(t.objdir)[0]
    subprocess.run([qemu, '-M', 'visionfive2,dumpdtb=' + dtb,
                    '-display', 'none'], check=True)
    return dtb


@case('hdmi', 'visionfive2',
      params=lambda m: ('1280x800', '1920x1080', '2560x1440'))
def test_visionfive2_hdmi(t, size):
    """The display uses the size that the monitor asks for, or 1920x1080 if
    that is too much for it. The board starts with the menu there, and the
    prompt is on the display and on the serial port."""
    with t.boot() as c:
        if not visionfive2_display(c):
            raise Skip('no display in this version of QEMU')
    width, height = [int(n) for n in size.split('x')]
    path = os.path.join(t.dir, 'mon')
    args = ['-global', 'jh7110-display.connected=on',
            '-global', 'jh7110-display.xres=%d' % width,
            '-global', 'jh7110-display.yres=%d' % height,
            '-chardev', 'socket,id=mon,server=on,wait=off,path=' + path,
            '-mon', 'chardev=mon']
    if width > 1920:
        width, height = 1920, 1080
    with t.boot(args, prompt=False) as c, \
            socket.socket(socket.AF_UNIX) as monitor:
        c.wait(re.compile(rb'MEDELEG'), 20)
        monitor.connect(path)
        end = time.monotonic() + 40
        while True:
            shown = screendump(monitor, t.path('screen'))
            # The menu has a gray background, and more than that
            if (shown[:2] == (width, height) and shown[2][0] not in (0, 255)
                    and len(set(shown[2])) > 20):
                break
            assert time.monotonic() < end, 'no menu, %d x %d' % shown[:2]
        c.proc.stdin.write(b'\x1b')
        c.wait(PROMPT, 20)
        # A red line in the middle, written like a program would do it
        c.command('dev screen " address" active-package get-package-property '
                  'drop decode-int >r decode-int nip nip r> 20 << or '
                  '" linebytes" active-package get-package-property drop '
                  'decode-int nip nip d# %d * + device-end value line' %
                  (height // 2))
        c.command(': red d# %d 0 do ff0000 line i la+ l! loop ; red' % width)
        c.command('" flush" stdout @ ihandle>phandle find-method '
                  '[if] drop " flush" stdout @ $call-method [then]')
        pixels = screendump(monitor, t.path('screen'))[2]
        row = width * 3
        equal(pixels[row * (height // 2):][:row] == b'\xff\0\0' * width,
              True, 'a red line')
        equal(number(c, 'depth'), 0, 'stack depth')


@case('boot-hart', 'visionfive2')
def test_visionfive2_boot_hart(t):
    """OpenSBI can pick a different U74 with one of the cores disabled."""
    dtb = visionfive2_dtb(t)
    subprocess.run(['fdtput', '-t', 'i', dtb, '/chosen',
                    'starfive,boot-hart-id', '3'], check=True)
    subprocess.run(['fdtput', '-t', 's', dtb, '/cpus/cpu@4',
                    'status', 'disabled'], check=True)
    with t.boot(['-dtb', dtb]) as c:
        equal(cells(prop(c, '/chosen', 'boot-hartid')), [3], 'boot hart')
        equal(cells(prop(c, '/cpus/cpu@3', 'mvendorid')), [0x489], 'vendor')
        assert b'_zba' in prop(c, '/cpus/cpu@3', 'riscv,isa')
        nodes = c.command('show-devs')
        assert '/cpus/cpu@4' not in nodes and '/cpus/cpu@0' not in nodes


@case('linux', 'visionfive2')
def test_visionfive2_linux(t):
    """Boot an EFI kernel from NVMe and mount a read-only USB root."""
    kernel = os.getenv('VF2_KERNEL')
    root = os.getenv('VF2_ROOTFS')
    if not kernel or not root:
        raise Skip('set VF2_KERNEL and VF2_ROOTFS for the Linux test')

    # Use the same device tree as the board, with arguments for this root.
    dtb = visionfive2_dtb(t)
    subprocess.run(['fdtput', '-t', 's', dtb, '/chosen', 'bootargs',
                    'console=ttyS0,115200 earlycon=sbi ro root=/dev/sda '
                    'rootwait init=/bin/sh'], check=True)

    # The default RISC-V boot path needs a VFAT long name.
    esp = t.path('esp.img')
    with open(esp, 'wb') as f:
        f.write(image.fat16({'EFI/BOOT/TEMP.EFI': b''}, mib=48))
    subprocess.run(['mcopy', '-i', esp, kernel, '::/EFI/BOOT/BOOTRISCV64.EFI'],
                   check=True)
    with open(esp, 'rb') as f:
        args = t.disk('nvme', image.gpt([(image.ESP, f.read())]))
    args += ['-dtb', dtb, '-device', 'qemu-xhci,id=x',
             '-drive', 'if=none,id=u,format=raw,readonly=on,file=' + root,
             '-device', 'usb-storage,bus=x.0,drive=u']
    without = ()
    payload = os.getenv('VF2_PAYLOAD')
    if payload:
        without = ('-kernel', os.path.join(t.objdir, 'openbios-sbi.elf'))
        args += ['-bios', payload]
    with t.boot(args, without=without, prompt=False) as c:
        c.wait(re.compile(rb'Run /bin/sh as init process'), 120)
        c.wait(re.compile(rb'# '), 15)
        for line in ('EFI v2.10 by OpenBIOS', 'efivars: Registered',
                     '4 CPUs', 'USB Mass Storage device detected',
                     'VFS: Mounted root'):
            assert line in c.text(), line
        c.send('poweroff -f')
        c.wait(re.compile(rb'Power down'), 15)
        equal(c.proc.wait(timeout=10), 0, 'shutdown')


def require_hype(t):
    with open(os.path.join(t.objdir, '.config')) as f:
        if 'CONFIG_OF_HYPE=y' not in f.read().splitlines():
            raise Skip('build with switch-arch hype-amd64')


@case('hype', params=lambda m: ('svm', 'no-npt', 'none')
      if m.name == 'amd64-q35' else ())
def test_hype(t, mode):
    """Two on-demand guest entries, or a clean refusal, at the OF prompt."""
    require_hype(t)
    cpu = {'svm': '+svm,+npt', 'no-npt': '+svm,-npt', 'none': '-svm'}[mode]
    with t.boot(['-accel', 'tcg', '-cpu', 'max,' + cpu + ',enforce']) as c:
        props = c.command('dev /hypervisor .properties device-end')
        assert '"openbios,of-hype"' in props, props
        assert ('"none"' if mode == 'none' else '"amd-svm"') in props, props
        assert ('"okay"' if mode == 'svm' else '"disabled"') in props, props
        if mode != 'svm':
            assert 'unavailable' in c.command('d# 64 mb create-domain')
        for cmd in ('hype-test', 'test /hypervisor'):
            out = c.command(cmd)
            if mode == 'svm':
                assert 'HYPE hypercall, unmapped read trapped ok.' in out, out
            else:
                assert 'failed.' in out and 'HYPE hypercall' not in out, out
            equal(number(c, 'depth'), 0, 'stack depth')
            equal(number(c, '1 2 +'), 3, 'return to Forth')


@case('hype-probe', params=lambda m: (None,) if m.name == 'amd64-q35' else ())
def test_hype_probe(t):
    """Read an emulated VT-d unit without enabling translation."""
    require_hype(t)
    args = ['-accel', 'tcg', '-cpu', 'max,+svm,+npt,enforce',
            '-smp', '4,cores=2,threads=2', '-device', 'intel-iommu,intremap=on']
    with t.boot(args) as c:
        for cmd in ('.vmx', '.ept'):
            assert 'VMX unavailable' in c.command(cmd)
        topo = c.command('.cpu-topology')
        assert 'logical-ID capacity=4' in topo, topo
        table = c.command('.dmar')
        assert 'DRHD segment=0' in table and 'CAP=' not in table, table
        unit = c.command('.vtd')
        assert 'interrupt-remap-capable=1 translation-on=0 remap-on=0' in unit, unit
        equal(c.command('.vtd'), unit, 'stable register read')
        equal(number(c, 'depth'), 0, 'probe stack depth')


@case('hype-dma', params=lambda m: (None,) if m.name == 'amd64-q35' else ())
def test_hype_dma(t):
    """Verify an allowed and a denied DMA write inside QEMU."""
    from hype.vtd import check_dma
    require_hype(t)
    args = ['-accel', 'tcg', '-cpu', 'max,+svm,+npt,enforce',
            '-device', 'intel-iommu,intremap=on', '-device', 'edu,addr=5']
    with t.boot(args) as c:
        check_dma(c, number)


@case('hype-service', params=lambda m: ('local', 'ap') if m.name == 'amd64-q35' else ())
def test_hype_service(t, mode):
    """Exercise block I/O with the provider in a different guest."""
    from hype.service import check_service
    require_hype(t)
    args = ['-accel', 'tcg', '-cpu', 'max,+svm,+npt,enforce']
    if mode == 'ap':
        args.extend(['-smp', '2,cores=2,threads=1'])
    with t.boot(args) as c:
        def expect(cmd, text):
            out = c.command(cmd, 60)
            assert text in out, (cmd, out)

        check_service(expect, mode == 'ap')
        equal(number(c, 'depth'), 0, 'stack depth')


@case('hype-control', params=lambda m: (None,) if m.name == 'amd64-q35' else ())
def test_hype_control(t):
    """Manage a pair from a guest and revoke authority on slot reuse."""
    require_hype(t)
    with t.boot(['-accel', 'tcg', '-cpu', 'max,+svm,+npt,enforce']) as c:
        def expect(cmd, result):
            out = c.command(cmd, 60)
            assert result in out, (cmd, out)

        expect('d# 32 mb create-domain', 'Created domain 1')
        expect('1 d# 64 mb grant-control', 'Control granted')
        expect('1 start-domain', 'Domain started')
        expect('1 console', 'OF Hype guest')
        expect('1 ctl-stop . -1 ctl-create .', ' 0 0  ok')
        expect('d# 32 ctl-create . d# 32 ctl-create .', ' 2 3  ok')
        expect('d# 32 ctl-create .', ' 0  ok')
        expect('2 1 ctl-network . 2 3 ctl-network .', ' 0 1  ok')
        expect('2 3 ctl-channel . 2 ctl-boot .', ' 1 0  ok')
        expect('2 ctl-start . 3 ctl-start .', ' 1 1  ok')
        expect('2 ctl-state . 2 ctl-destroy .', ' 2 0  ok')
        expect('detach', 'Detached from domain 1')
        node = '/hypervisor/domains/dom2'
        equal(cells(prop(c, node, 'managed-by')), [1], 'controller')
        equal(cells(prop(c, node, 'network-peer')), [3], 'network peer')
        expect('2 console', 'OF Hype guest')
        expect('channel-peer . 3 ctl-stop . d# 32 ctl-create .', ' 3 0 0  ok')
        expect('detach', 'Detached from domain 2')
        expect('1 console', 'Ctrl-]')
        expect('2 ctl-stop . 2 ctl-reset . 2 ctl-destroy .', ' 1 1 1  ok')
        expect('d# 32 ctl-create .', ' 2  ok')
        expect('detach', 'Detached from domain 1')
        expect('2 d# 32 mb grant-control', 'Need a fresh host-owned domain')
        expect('1 reset-domain', 'Domain reset')
        equal(cells(prop(c, node, 'managed-by')), [0], 'revoked control')
        expect('1 d# 32 mb grant-control', 'Control granted')
        expect('1 start-domain', 'Domain started')
        expect('1 console', 'OF Hype guest')
        expect('2 ctl-start . 3 ctl-stop .', ' 0 0  ok')
        expect('detach', 'Detached from domain 1')
        expect('3 console', 'OF Hype guest')
        expect('channel-peer .', ' 0  ok')
        expect('detach', 'Detached from domain 3')
        equal(number(c, 'depth'), 0, 'host stack depth')


@case('hype-domains', params=lambda m: (None,) if m.name == 'amd64-q35' else ())
def test_hype_domains(t):
    """Keep independent dictionaries alive across console and vCPU changes."""
    require_hype(t)
    with t.boot(['-accel', 'tcg', '-cpu', 'max,+svm,+npt,enforce']) as c:
        def expect(cmd, text):
            out = c.command(cmd, 60)
            assert text in out, (cmd, out)

        def detach(domain, typed=False):
            start = len(c.log)
            c.proc.stdin.write(b'detach\n' if typed else b'\x1d')
            c.wait(PROMPT, 10, start)
            out = c.text(start)
            assert f'Detached from domain {domain}' in out, out
            assert out.endswith('\n0 > '), out
            equal(number(c, 'depth'), 0, 'host stack depth')

        expect('0 start-domain', 'No such domain')
        expect('d# 16 mb create-domain', '32 to 256')
        expect('d# 64 mb create-domain', 'Created domain 1')
        expect('d# 64 mb create-domain', 'Created domain 2')
        expect('d# 32 mb create-domain', 'Not enough domain RAM')
        expect('1 console', 'not running')
        for i in (1, 2):
            expect(f'{i} start-domain', 'Domain started')
            expect(f'{i} destroy-domain', 'Stop the domain first')
            expect(f'{i} console', 'OF Hype guest')
            # Ctrl-J submits a guest line. Ctrl-] detaches.
            c.key('2 3 + .\n', f' 5  ok\r\n[guest {i}] 0 > ')
            equal(cells(prop(c, '/', 'domain-id')), [i], 'guest ID')
            equal(number(c, 'get-msecs 2 ms get-msecs swap - 0> abs'), 1, 'guest clock')
            expect(f': my-number {i} ;', ' ok')
            equal(number(c, 'my-number'), i, 'guest definition')
            detach(i, typed=(i == 1))
        expect('hype-test', 'unmapped read trapped ok.')
        expect('1 stop-domain', 'Domain stopped')
        expect('show-domains', 'stopped')
        expect('1 start-domain', 'Domain started')
        expect('1 console', 'Ctrl-]')
        equal(number(c, 'my-number'), 1, 'resumed guest definition')
        # A response larger than the emulated UART buffer must finish
        # without waiting for another input character.
        expect('d# 4100 spaces 42 .', '42  ok')
        # A port outside the virtual machine must stop only this guest.
        expect('h# 80 ioc@', 'Unsupported port')
        expect('show-domains', 'faulted')
        expect('1 destroy-domain', 'Domain destroyed')
        expect('2 console', 'Ctrl-]')
        equal(number(c, 'my-number'), 2, 'surviving guest definition')
        expect(': spin begin again ;', ' ok')
        c.key('spin\r', 'spin ')
        detach(2)

        def turns():
            out = c.command('2 show-registers')
            assert 'amd-svm exit=60' in out, out
            return int(re.search(r'background=(\d+)', out)[1])

        before = turns()
        time.sleep(0.25)
        assert turns() > before, 'detached guest stalled at the host prompt'
        expect('2 stop-domain', 'Domain stopped')
        stopped = turns()
        time.sleep(0.1)
        equal(turns(), stopped, 'stopped guest turns')
        expect('2 reset-domain', 'Domain reset')
        expect('2 show-registers', 'No VM exits')
        expect('2 start-domain', 'Domain started')
        expect('2 console', 'OF Hype guest')
        expect('my-number', 'undefined word')
        detach(2)
        expect('2 stop-domain', 'Domain stopped')
        expect('2 destroy-domain', 'Domain destroyed')
        expect('d# 128 mb create-domain', 'Created domain 1')
        expect('1 destroy-domain', 'Domain destroyed')
        expect('hype-test', 'unmapped read trapped ok.')


@case('hype-channels', params=lambda m: (None,) if m.name == 'amd64-q35' else ())
def test_hype_channels(t):
    """Exchange messages with a detached guest and revoke its mappings."""
    require_hype(t)
    with t.boot(['-accel', 'tcg', '-cpu', 'max,+svm,+npt,enforce']) as c:
        def expect(cmd, text):
            out = c.command(cmd, 60)
            assert text in out, (cmd, out)

        def wait_detached(cmd):
            c.key(cmd + '\r', cmd + ' ')
            start = len(c.log)
            c.key('\x1d', 'Detached from domain 1')
            c.wait(PROMPT, 10, start)

        for i in (1, 2):
            expect('d# 64 mb create-domain', f'Created domain {i}')
        expect('1 1 link-domains', 'distinct domains')
        expect('1 2 link-domains', 'Channel connected')
        expect('1 2 link-domains', 'already connected')
        slot = '/hypervisor/domains/dom1'
        link = '/hypervisor/channels/ch1'
        equal(cells(prop(c, slot, 'memory-mib')), [64], 'published memory')
        equal(cells(prop(c, link, 'peer-id')), [2], 'published peer')
        equal(prop(c, slot, 'state'), b'stopped\0', 'cold state')
        for i in (1, 2):
            expect(f'{i} start-domain', 'Domain started')
        expect('1 console', 'OF Hype guest')
        expect('channel-peer .', ' 2  ok')
        wait_detached('wait-message send-message .')
        expect('2 console', 'OF Hype guest')
        expect('" ping-me" send-message . wait-message type', '-1 ping-me')
        expect('" first" send-message .', ' -1  ok')
        expect('" busy" send-message .', ' 0  ok')
        expect('detach', 'Detached from domain 2')
        expect('show-channels', 'PENDING')
        equal(prop(c, slot, 'state'), b'running\0', 'detached state')
        equal(cells(prop(c, link, 'pending-bytes')), [5], 'pending bytes')
        expect('1 console', 'Ctrl-]')
        expect('receive-message type', ' first ok')
        wait_detached('wait-message nip .')
        expect('2 reset-domain', 'Domain reset')
        equal(cells(prop(c, link, 'peer-id')), [0], 'revoked channel')
        expect('1 console', '0  ok')
        expect('channel-peer .', ' 0  ok')
        expect('" gone" send-message .', ' 0  ok')
        expect('detach', 'Detached from domain 1')
        expect('1 reset-domain', 'Domain reset')
        expect('1 2 link-domains', 'Channel connected')
        expect('1 start-domain', 'Domain started')
        expect('1 console', 'OF Hype guest')
        expect('receive-message nip .', ' 0  ok')
        # The peer page must be read-only even when guest CR0.WP is clear.
        expect('1 h# 10001000 l!', 'Unhandled SVM memory access')
        equal(prop(c, slot, 'state'), b'faulted\0', 'faulted state')
        expect('1 destroy-domain', 'Domain destroyed')
        equal(prop(c, slot, 'state'), b'unbound\0', 'vacant slot')
        equal(cells(prop(c, slot, 'memory-mib')), [0], 'cleared memory size')
        expect('2 destroy-domain', 'Domain destroyed')
        expect('hype-test', 'unmapped read trapped ok.')


# Nothing answers at these addresses
NOTHING = {
    'amd64-pc': ('123456789000',),
    'arm-virt': ('60000000',),
    'arm64-virt': ('60000000', '123456789000'),
    'riscv64-virt': ('123456789000',),
    'visionfive2': ('123456789000',),
    'ppc-mac99': ('70000000',), 'ppc-g3beige': ('70000000',),
    'ppc-40p': ('70000000',), 'ppc-g5': ('70000000',),
    'ppc64-g5': ('70000000', '123456789000'),
    'sparc32-ss5': ('10000000',), 'sparc32-ss1000': ('10000000',),
    'sparc64-sun4u': ('70000000', '123456789000'),
}


@case('peek')
def test_peek(t):
    """An access that fails is no reason to stop."""
    if t.machine.name not in NOTHING:
        raise Skip('every address can be accessed')
    words = [('cpeek', 'cpoke'), ('wpeek', 'wpoke'), ('lpeek', 'lpoke')]
    if t.machine.bits == 64:
        words.append(('xpeek', 'xpoke'))
    with t.boot() as c:
        for address in NOTHING[t.machine.name]:
            for peek, poke in words:
                equal(c.command('h# %s %s .' % (address, peek)).split()[0],
                      '0', address + ' ' + peek)
                equal(c.command('5 h# %s %s .' % (address, poke)).split()[0],
                      '0', address + ' ' + poke)
        equal(c.command('depth .').split()[0], '0', 'stack depth')


@case('debug')
def test_debug(t):
    """The source level debugger"""
    with t.boot() as c:
        c.command(': inner dup + ;')
        c.command(': outer 5 inner 1+ if ." yes" then ;')
        c.command(': twice outer outer ;')
        c.command('debug outer')
        c.command('tracing')
        out = ' '.join(c.command('twice .s').split())
        once = '( ) 5 ( 5 ) inner ( A ) 1+ ( B ) if ( ) ." yes" yes '
        equal(out, once + once.strip() + '<0> ok', 'trace')
        c.command('stepping')

        # next, and continue
        c.key('outer\r', '( ) 5 ')
        c.key(' ', '( 5 ) inner ')
        c.key('c', 'yes ok')
        c.command('stepping')
        # down, up: one more level and out of it
        c.key('outer\r', '( ) 5 ')
        c.key(' ', '( 5 ) inner ')
        c.key('d', '( 5 ) DUP ')
        c.key('u', '( A ) 1+ ')
        # an interpreter on the way
        c.key('f', '> ')
        c.key('1+ .s\r', '> ')
        c.key('resume\r', 'ok')
        c.key(' ', '( C ) if ')
        c.key('q', 'Aborted.')
        # the rest of the line that was interrupted is still there
        c.command('clear')
        c.key('outer 77 .\r', '( ) 5 ')
        c.key('f', '> ')
        c.key('resume\r', 'ok')
        c.key('c', 'yes77 ')
        c.command('debug-off')
        equal(c.command('twice').split()[0], 'yesyes', 'after debug-off')


def link_branches(code):
    """Fill in the branches that tests/fcode/*.fth write by hand.

    toke does not allow definitions inside of an if. The branches have an
    offset of ffff, and two noops mark the b(>resolve) they go to."""
    code = bytearray(code)
    open_ifs = []
    at = 8
    while at < len(code) - 2:
        if code[at:at + 3] == b'\x14\xff\xff':
            open_ifs.append(at + 1)
            at += 3
        elif code[at:at + 5] == b'\x7b\x7b\x13\xff\xff':
            branch = open_ifs.pop()
            code[branch:branch + 2] = (at + 5 - branch).to_bytes(2, 'big')
            open_ifs.append(at + 3)
            at += 5
        elif code[at:at + 3] == b'\x7b\x7b\xb2':
            branch = open_ifs.pop()
            code[branch:branch + 2] = (at + 2 - branch).to_bytes(2, 'big')
            at += 3
        else:
            at += 1
    assert not open_ifs
    at = code.index(b'changed') + 9             # after the name and its number
    equal(code[at], 0xb8, 'b(value)')
    code[at] = 0xba                             # b(constant)
    code[2:4] = (sum(code[8:]) & 0xffff).to_bytes(2, 'big')
    return bytes(code)


def tokenize(t, name):
    """An FCode program from the source in fcode/."""
    source = os.path.join(HERE, 'fcode', name + '.fth')
    out = t.path(name + '.fc')
    if not shutil.which(os.environ.get('TOKE', 'toke')):
        raise Skip('no toke')
    toke = subprocess.run([os.environ.get('TOKE', 'toke'), '-o', out, source],
                          cwd=os.path.dirname(source),
                          stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    assert toke.returncode == 0, toke.stdout.decode('latin-1')
    with open(out, 'rb') as f:
        code = f.read()
    return link_branches(code) if name == 'control' else code


def put_fcode(t, console, name):
    code = tokenize(t, name)
    console.command('hex create fcode-test')
    for i in range(0, len(code), 16):
        console.command(' '.join('0%x c,' % b for b in code[i:i + 16]))


def load_fcode(t, console, name, node='fcode-test'):
    put_fcode(t, console, name)
    console.command('" /" find-device new-device " %s" device-name' % node)
    out = console.command('fcode-test 1 byte-load')
    assert not BAD.search(out), out
    console.command('finish-device device-end')


@case('fcode')
def test_fcode(t):
    with t.boot() as c:
        load_fcode(t, c, 'control')
        node = '/fcode-test'
        equal(prop(c, node, 't-table'),
              bytes.fromhex('11 2233 44 55667788 99') if t.machine.big else
              bytes.fromhex('11 3322 44 88776655 99'), 'table')
        equal(prop(c, node, 't-untaken'), None, 'skipped code')
        for name, want in (('t-length', 9), ('t-taken', 0x1234),
                           ('t-else', 0x5678), ('t-nested', 0x9abc),
                           ('t-do', 10), ('t-until', 7), ('t-while', 9),
                           ('t-case', 0x33), ('t-nest', 116),
                           ('t-inner', 13), ('t-while-if', 3),
                           ('t-whiles-1', 0x303), ('t-whiles-2', 0x105),
                           ('t-whiles-3', 0x109), ('t-if-while', 3),
                           ('t-whiles-now', 6), ('t-constant', 0x507)):
            got = prop(c, node, name)
            equal(got and cells(got), [want], name)
        c.command('5 constant fixed')
        for text in '7 to fixed', ': change-it 7 to fixed ;':
            out = c.command(text)
            assert 'cannot change a constant' in out, out
        equal(number(c, 'fixed'), 5, 'constant')


@case('old-fcode')
def test_old_fcode(t):
    """FCode commands from before IEEE 1275."""
    if t.machine.target == 'mrcoffee':
        raise Skip('no slots for cards')
    with t.boot() as c:
        put_fcode(t, c, 'old')
        depth = number(c, 'depth')
        out = c.command('" /" find-device " some args" " 0" fcode-test '
                        'probe-virtual device-end')
        assert not BAD.search(out) and 'historical' not in out, out
        equal(number(c, 'depth'), depth, 'depth')
        node = '/old-card'
        for name, want in (('t-no-params', bytes(4)), ('t-params', b'mode\0'),
                           ('t-group', bytes.fromhex('00001230')),
                           ('t-args', b'some args\0')):
            equal(prop(c, node, name), want, name)


@case('display-close')
def test_display_close(t):
    """A driver that turns its screen off when it is closed must not do that
    while the display is still open elsewhere."""
    with t.boot() as c:
        for line in ('" /" find-device new-device " fake" device-name',
                     '0 value #on 0 value #off',
                     ': on 1 #on + to #on ; : off 1 #off + to #off ;',
                     "' on is-install ' off is-remove",
                     ': off? #off . ;',
                     'finish-device device-end 0 value a 0 value b',
                     '" /fake" open-dev to a " /fake" open-dev to b'):
            out = c.command(line)
            assert not BAD.search(out), out
        for line, want in (('a close-dev', '0'), ('" /fake" open-dev to a', '0'),
                           ('b close-dev', '0'), ('a close-dev', '1'),
                           ('" /fake" open-dev to a', '1'),
                           ('a close-dev', '2')):
            c.command(line)
            out = c.command('dev /fake off? device-end')
            equal(out.split()[0], want, line)


@case('rom-exception', 'sparc')
def test_rom_exception(t):
    """An access to nothing says so on the serial line."""
    if t.machine.target not in ('ss5', 'mrcoffee'):
        raise Skip('only for a ROM')
    with t.boot() as c:
        c.command('hex 78a00000 0 1000 (ofmem-map-io) value none')
        c.send('none rl@')
        c.wait(re.compile(b'Stopping execution'), 10)
        out = c.text()
        assert re.search('Unhandled Exception 0x000000[02]9', out), out[-400:]
        assert 'at 0x78a00000' in out, out[-400:]


@case('sun-nvram', 'sparc')
def test_sun_nvram(t):
    """The settings of Sun's firmware are used, and not overwritten."""
    if t.machine.target != 'ss5':
        raise Skip('only for the ROM of the SPARCstation 5')
    with t.boot() as c:
        def show(name):
            return c.command('." <" %s type ." >"' % name)

        def replace(key):
            start = len(c.log)
            c.send('replace-sun-nvram')
            c.wait(re.compile(rb'NVRAM \[y/n\]\? $'), 10, start)
            c.command(key)

        for line in ('hex 2000 alloc-mem value nv 2000 alloc-mem value now',
                     'nv 2000 0 fill nv 5e4 + 184 55 fill',
                     ': s ( str len offs -- ) nv + >r dup r@ c! '
                     '2dup r@ 1+ swap move nip r> + 1+ 0 swap c! ;',
                     ': b ( byte offs -- ) nv + c! ;',
                     ': same? now (arch-nvram-get) now nv 1fd0 comp 0= ;',
                     '0 1 b 0 50 b ff 5b1 b 22 5b8 b 50 5b9 b 0 5ba b 0 5bb b',
                     '7 5b3 b 1 5b7 b ff 5e0 b ff 5e2 b',
                     '" disk net" 2a8 s " -v" 3aa s " net" 42c s " " 52e s',
                     '" " 51 s " 541230" 29e s',
                     '" 19200,8,n,1,-" 5bc s " 9600,8,n,1,-" 5ce s',
                     '" keyboard" 769 s " screen:r1280x1024x67" 78b s',
                     'nv (arch-nvram-put)'):
            out = c.command(line)
            assert not BAD.search(out), out
        assert number(c, 'same?'), 'NVRAM not written'
        out = c.command('(nvconf-init)')
        assert 'zapping' not in out and not BAD.search(out), out
        for name, want in (('boot-device', 'disk net'), ('boot-file', '-v'),
                           ('output-device', 'screen:r1280x1024x67'),
                           ('input-device', 'keyboard'),
                           ('ttya-mode', '19200,8,n,1,-'),
                           ('sbus-probe-list', '541230'), ('nvramrc', '')):
            out = show(name)
            assert '<%s>' % want in out, out
        equal(number(c, 'screen-#rows'), 34, 'rows')
        assert number(c, 'auto-boot?'), 'auto-boot?'
        assert 'see .sun-nvram' in c.command('(nvram-note)')
        assert 'uses all settings' in c.command('.sun-nvram')
        assert number(c, 'same?'), 'NVRAM changed by the import'
        assert 'not stored' in c.command('setenv boot-file xyz')
        assert 'xyz' in c.command('printenv boot-file')
        assert number(c, 'same?'), 'NVRAM changed by setenv'

        # Settings that we do not use, and a script
        for line in ('1 4e b 6 5b3 b ff 29d b " fast" 5bc s " 9" 29e s',
                     ': rc " probe-all"(0a)banner" ; rc nip u.',
                     'rc nv 1dd6 + over - swap move 0 29b b 10 29c b',
                     '0 1dd6 b 10 1dd7 b',
                     'nv (arch-nvram-put) set-defaults (nvconf-init)'):
            out = c.command(line)
            assert not BAD.search(out), out
        out = c.command('.sun-nvram')
        for want in (r'security-mode +command', r'scsi-initiator-id +6',
                     r'use-nvramrc\? +true', r'ttya-mode +not valid',
                     r'sbus-probe-list +not valid', r'probe-all\s+banner\s'):
            assert re.search(want, out), (want, out)
        assert 'did not run' in c.command('(nvram-note)')
        assert 'banner' in c.command('nvramrc type')
        assert not number(c, 'use-nvramrc?'), 'nvramrc is on'
        replace('n')
        assert number(c, 'same?'), 'NVRAM replaced without a yes'
        replace('y')
        assert not number(c, 'same?'), 'NVRAM not replaced'
        assert 'no settings' in c.command('.sun-nvram')
        assert 'not stored' not in c.command('setenv boot-file abc')
        out = c.command('(nvconf-init) printenv boot-file')
        assert 'abc' in out and 'zapping' not in out, out
        assert 'disk net' in show('boot-device')


@case('loops')
def test_loops(t):
    """A loop goes up to a limit below its start, and nothing is done for a
    length of zero."""
    with t.boot() as c:
        loop = '-1 1 do i . i 5 >= if leave then loop'
        c.command(': loop-test %s ;' % loop)
        for text in loop, 'loop-test':
            equal(c.command(text).split()[:-1], list('12345'), text)
        for name in 'wbflips', 'lwflips', 'lbflips':
            assert not BAD.search(c.command('here 0 ' + name)), name
        c.command('0 value ih  " screen" open-dev to ih')
        if number(c, 'ih'):
            for size in 1, 0:
                equal(number(c, '" x" drop %d " write" ih $call-method' %
                             size), size, 'write')
            c.command('ih close-dev')
        equal(number(c, 'depth'), 0, 'depth')


@case('tree')
def test_tree(t):
    """Every node can be selected and its properties shown."""
    with t.boot() as c:
        out = c.command('show-devs', 60)
        nodes = re.findall(r'^[0-9A-Fa-f]+ (/.*?)(?: \([\w-]+\))? *$', out,
                           re.M)
        assert len(nodes) > 5, out
        for node in nodes:
            out = c.command('" %s" find-device .properties' % node, 60)
            assert 'name ' in out and not BAD.search(out), node + ': ' + out
        c.command('device-end')
        equal(c.command('depth .').split()[0], '0', 'stack depth')


@case('dictionary-full')
def test_dictionary_full(t):
    """A full dictionary is an error and does not damage the names behind it."""
    with t.boot() as con:
        if t.machine.target == 'mrcoffee':
            raise Skip('a small dictionary')
        left = con.command('hex d-end @ here - 10000 < .')
        assert ' 0 ' in left, left
        con.command('variable old-dp  here old-dp !')
        con.command('d-end @ here - 1000 - allot')
        full = con.command(': too-much 1 ;')
        assert 'dictionary full' in full, full
        con.command('old-dp @ here - allot')
        out = con.command(': fits 1234 . ; fits  here old-dp @ u> .')
        assert '1234' in out, out


@case('disk', params=lambda m: m.disks)
def test_disk(t, kind):
    """Blocks have the right contents, at several places and sizes."""
    data = image.pattern(4 << 20)
    alias = 'udisk' if kind == 'usb' else 'disk'
    with t.boot(t.disk(kind, data)) as c:
        c.command('hex 0 value dk 0 value bb 20000 alloc-mem to bb')
        c.command(': sum 0 -rot bounds ?do i c@ + loop ffffffff and ;')
        assert number(c, '" %s" open-dev to dk dk' % alias), 'cannot open'
        equal(number(c, '" #blocks" dk $call-method'), len(data) // 512,
              'blocks on the disk')
        for start, count in ((0, 1), (3, 0x100), (0x1000, 0x80), (0x1fff, 1)):
            got = number(c, 'bb 20000 0 fill bb %x %x " read-blocks" '
                            'dk $call-method' % (start, count))
            equal(got, count, 'blocks read')
            part = data[start * 512:(start + count) * 512]
            equal(number(c, 'bb %x sum' % len(part)), sum(part),
                  'sum of %d blocks at %d' % (count, start))
        # Odd positions and lengths, through the deblocker
        for pos, length in ((1, 1), (0x1ff, 2), (0x12345, 0x4321)):
            number(c, '%x 0 " seek" dk $call-method' % pos)
            equal(number(c, 'bb %x " read" dk $call-method' % length), length,
                  'bytes read')
            equal(number(c, 'bb %x sum' % length),
                  sum(data[pos:pos + length]), 'sum at %#x' % pos)
        c.command('dk close-dev')


def usb_controllers(machine):
    # UHCI needs a PCI I/O window, even on a memory-mapped host.
    return ('xhci', 'ohci') + (() if 'mmio-only' in machine.traits else ('uhci',))


@case('pci-no-io', 'mmio-only')
def test_pci_no_io(t):
    """A card with a port BAR must not access an unmapped aperture."""
    with t.boot(['-device', 'piix3-usb-uhci']) as c:
        assert 'PCI: no room for BAR' in c.text(), c.text()
        assert '8086:7020' in c.command('lspci')


@case('usb-list', 'usb', params=lambda m: usb_controllers(m) + ('ehci',))
def test_usb_list(t, kind):
    """All USB devices have a node, also without a driver, and lsusb lists
    them."""
    name = {'xhci': 'qemu-xhci', 'ehci': 'usb-ehci', 'ohci': 'pci-ohci',
            'uhci': 'piix3-usb-uhci'}[kind]
    if kind == 'ehci':                  # needs devices with high speed
        args = ['-device', 'usb-mtp,bus=x.0,port=1,rootdir=' + t.dir]
        wanted = [(1, 'image', '46f4:0004')]
    else:
        # SeaBIOS turns off ports of OHCI, and QEMU does not find the device
        # again when they are turned on
        net = '1.3' if kind == 'ohci' else '2'
        args = ['-device', 'usb-hub,bus=x.0,port=1',
                '-device', 'usb-kbd,bus=x.0,port=1.1',
                '-device', 'usb-tablet,bus=x.0,port=1.2',
                '-device', 'usb-net,bus=x.0,port=%s' % net]
        # The ports for USB 2 come after the ones for USB 3
        port = 5 if kind == 'xhci' else 1
        wanted = [(port, 'hub', '0409:55aa'), (1, 'keyboard', '0627:0001'),
                  (2, 'input', '0627:0001'),
                  (3 if kind == 'ohci' else port + 1,
                   'ethernet' if kind == 'xhci' else 'communications',
                   '0525:a4a2')]
    with t.boot(['-device', name + ',id=x'] + args) as c:
        out = c.command('lsusb', 60)
        for port, node, ids in wanted:
            assert re.search(r'(?m)^ +%d +\S+ +%s +%s\b' % (port, ids, node),
                             out), out
        if kind != 'ehci':
            assert re.search(r'tablet|Tablet', out), out
            assert '(no driver)' in out, out
        equal(c.command('depth .').split()[0], '0', 'stack depth')


@case('banner')
def test_banner(t):
    """The banner tells the version, the date and how much memory there is."""
    with open(os.path.join(ROOT, 'VERSION')) as f:
        version = f.read().strip()
    if t.machine.name == 'visionfive2':
        # Default RAM minus what OpenSBI and the display need
        size = '(?:8190|8174)'
    else:
        size = re.search(r'-m (\d+)', t.machine.args).group(1)
    with t.boot() as c:
        out = c.command('banner')
        assert re.search(r'OpenBIOS v%s(?:-[0-9a-f]+)? '
                         r'\(\d{4}-\d\d-\d\d \d\d:\d\d\), '
                         r'%sMB memory installed' % (re.escape(version), size),
                         out), out
        out = c.command('.version')
        assert 'OpenBIOS v' + version in out, out
        equal(c.command('depth .').split()[0], '0', 'stack depth')


def memory_device(handle, mib, kind, speed, configured):
    """An SMBIOS structure for a socket."""
    extended = 0
    if mib >= 0x7fff:
        mib, extended = 0x7fff, mib
    data = struct.pack('<HHHHHBBBBBHHBBBBBIHHHH', 0x1000, 0xfffe, 64, 64, mib,
                       9, 0, 0, 0, kind, 0, speed, 0, 0, 0, 0, 0, extended,
                       configured, 0, 0, 0)
    return struct.pack('<BBH', 17, len(data) + 4, handle) + data + bytes(2)


@case('banner-memory', 'smbios', params=lambda m: [
    'DDR3-1066', 'LPDDR3-1866', 'DDR4-2400', 'DDR5', 'empty'])
def test_banner_memory(t, name):
    """The banner tells the kind and the speed of the memory."""
    sockets, wanted = {
        'DDR3-1066': ([(8192, 0x18, 1333, 1067)] * 2, '16GB (DDR3-1066)'),
        'LPDDR3-1866': ([(4096, 0x1d, 1867, 1867)] * 2, '8GB (LPDDR3-1866)'),
        'DDR4-2400': ([(65536, 0x1a, 2400, 0)], '64GB (DDR4-2400)'),
        'DDR5': ([(1536, 0x22, 0, 0)], '1536MB (DDR5)'),
        'empty': ([(0, 2, 0, 0), (2048, 0x13, 800, 800)], '2GB (DDR2-800)'),
    }[name]
    args = []
    for i, socket_ in enumerate(sockets):
        path = t.path('socket%d.bin' % i)
        with open(path, 'wb') as f:
            f.write(memory_device(0x1100 + i, *socket_))
        args += ['-smbios', 'file=' + path]
    with t.boot(args) as c:
        out = c.command('banner')
        assert '), %s memory installed' % wanted in out, out


def vpd_area(entries):
    """The vital product data of a Chromebook, as (name, value)."""
    def item(data):
        size = len(data)
        head = bytes([size & 0x7f])
        while size > 0x7f:
            size >>= 7
            head = bytes([size & 0x7f | 0x80]) + head
        return head + data
    data = b'\xfe' + item(b'gVpdInfo') + item(b'\x30\2\0\0')
    for name, value in entries:
        data += b'\1' + item(name) + item(value)
    return (b'\xff' * 0x600 + data + b'\0').ljust(0x1000, b'\xff')


@case('vpd', 'smbios')
def test_vpd(t):
    """vpd shows the vital product data in the flash, but no secrets, and the
    banner has the serial number."""
    areas = {b'RO_VPD': vpd_area([(b'mlb_serial_number', b'WRONG1'),
                                  (b'serial_number', b'5CD1234XYZ'),
                                  (b'region', b'us'),
                                  (b'wifi_sar', bytes(range(150))),
                                  (b'stable_device_secret_DO_NOT_SHARE',
                                   b'topsecret'),
                                  (b'empty', b'')]),
             # The last entry is longer than the area
             b'RW_VPD': vpd_area([(b'serial_number', b'WRONG2'),
                                  (b'ubind_attribute', b'code'),
                                  (b'block_devmode', b'0')])[:-1]
             .replace(b'\x010\0', b'\xff\x7f0\0')}
    fmap = struct.pack('<8sBBQI32sH', b'__FMAP__', 1, 1, 0, 0x10000, b'FLASH',
                       len(areas))
    flash = b''
    for i, (name, data) in enumerate(areas.items()):
        fmap += struct.pack('<II32sH', 0x1000 * (i + 1), 0x1000, name, 0)
        flash += data
    flash = fmap.ljust(0x1000, b'\xff') + flash
    with t.boot(t.disk(first_disk(t.machine)[0], flash)) as c:
        assert 'Serial' not in c.command('banner'), c.text()
        for line in ('hex 0 value dk 4000 alloc-mem value fl',
                     'fl 4000 erase " disk" open-dev to dk',
                     'fl %x " read" dk $call-method drop dk close-dev'
                     % len(flash),
                     '" /" find-device new-device " test" device-name',
                     'fl encode-int " flash-window" property',
                     '0 encode-int " flash-window-offset" property',
                     '4000 encode-int " flash-window-size" property',
                     '0 encode-int " fmap-offset" property',
                     '" coreboot" $eval-fcode-module drop',
                     'finish-device device-end'):
            out = c.command(line)
            assert not BAD.search(out), out
        out = c.command('vpd')
        for line in ('RO_VPD:', '  serial_number = 5CD1234XYZ',
                     '  region = us', '  empty = ', 'RW_VPD:',
                     '  wifi_sar = ' + bytes(range(150)).hex(),
                     '  stable_device_secret_DO_NOT_SHARE = (hidden, 9 bytes)',
                     '  ubind_attribute = (hidden, 4 bytes)'):
            assert line.lower() + '\n' in out.lower(), out
        assert 'topsecret' not in out and 'block_devmode' not in out, out
        equal(prop(c, '/', 'serial-number'), b'5CD1234XYZ\0', 'serial number')
        out = c.command('banner')
        assert 'memory installed, Serial #5CD1234XYZ.\n' in out, out
        equal(c.command('depth .').split()[0], '0', 'stack depth')


@case('wifi-power', 'smbios')
def test_wifi_power(t):
    """The driver of the wireless card gives it the limits for its transmitter
    that are in the vital product data, and nothing if they are not usable."""
    with open(os.path.join(ROOT, 'drivers/net/iwm.fs')) as f:
        driver = f.read()
    def part(start, end):
        return driver[driver.index(start):driver.index(end)]
    # The words of the driver, with a buffer in the place of the card
    words = '\n'.join([
        'hex create cmd-buf 100 allot : >mem ;', '0 value answer 0 value answer#',
        '0 value sent : cmd1> to sent true ;', '0 value /power-cmd 0 value phy-sku',
        'create calib-triggers 4 cells allot',
        ': desc-l@ >r r@ c@ r@ 1+ c@ r@ 2+ c@ r> 3 + c@ bljoin ;',
        ': test-find 2drop answer answer# dup if true else nip then ;',
        "' test-find value vpd-find-xt",
        part('0 value cmd-len', '\\ Describe up to three'),
        part(': fw-setting', '\\ Send a piece'),
        part('d# 10 constant #limits', '\\ Let a queue send')])
    general = bytes(range(0x81, 0x8b))
    good = (general + bytes(30)).hex()
    limits = b''.join(struct.pack('<H', x) for x in general)
    with t.boot() as c:
        def run(line):
            out = c.command(line)
            assert not BAD.search(out), out
            return out
        for line in words.split('\n'):
            line = re.sub(r'(^|\s)\\(\s.*|$)', '', line).strip()
            if line:
                run(line)
        # The card says what it can do: longer commands for newer firmware
        for flags, size in (((), 36), (((30, 2, 1 << 20),), 40),
                            (((30, 2, 1 << 20), (29, 1, 1 << 13)), 44),
                            (((29, 1, 1 << 13), (30, 2, 1 << 20)), 44),
                            (((30, 1, 1 << 20), (29, 0, 1 << 13)), 36)):
            run('0 to /power-cmd')
            for kind, index, value in flags:
                run('here %x l, %x l, 8 %x fw-setting' % (index, value, kind))
            for text in (good, good.upper()):
                run('" %s" to answer# to answer 0 to sent 0 to cmd-len' % text)
                out = run('limit-power . sent . cmd-len .').split()
                equal(out[:3], ['-1', '9F', '%X' % (8 + size)], 'command')
                out = run('cmd-buf 8 + %x bounds do i c@ 100 or . loop' % size)
                data = bytes(int(x, 16) & 0xff
                             for x in re.findall(r'\b1[0-9A-F]{2}\b', out))
                equal(data, (struct.pack('<II', 2, 0) + bytes(8) +
                             limits).ljust(size, b'\0'), 'limits')
        for text in ('', good[:-1], '$SAR' + good, 'x' + good[1:],
                     good[:5] + 'g' + good[6:], '0' * 80):
            run('" %s" to answer# to answer 0 to sent' % text)
            equal(run('limit-power . sent .').split()[:2], ['-1', '0'],
                  'without limits: ' + text)
        equal(c.command('depth .').split()[0], '0', 'stack depth')


@case('lspci', 'pci')
def test_lspci(t):
    """lspci lists the devices that have a node."""
    # Some machines have no cards
    empty = 'virt' in t.machine.name or t.machine.name == 'visionfive2'
    extra = ['-device', 'virtio-rng-pci'] if empty else []
    with t.boot(extra) as c:
        out = c.command('lspci')
        lines = re.findall(r'(?m)^[0-9a-f]{2}:[0-9a-f]{2}\.[0-7] +'
                           r'([0-9a-f]{4}):([0-9a-f]{4}) +[0-9a-f]{2} +'
                           r'\S.*? +(/\S+)', out)
        assert lines, out
        for vendor, device, path in lines:
            equal(number(c, '" vendor-id" " %s" find-dev drop '
                         'get-package-property drop decode-int nip nip'
                         % path), int(vendor, 16), 'vendor of ' + path)
        equal(c.command('depth .').split()[0], '0', 'stack depth')


@case('usb-replug', 'usb', params=lambda m: ('port', 'hub'))
def test_usb_replug(t, where):
    """Disks on USB 3 can be removed and added after the start."""
    path = os.path.join(t.dir, 'mon')
    args = ['-chardev', 'socket,id=mon,server=on,wait=off,path=' + path,
            '-mon', 'chardev=mon', '-device', 'qemu-xhci,id=x']
    disks = [image.pattern(1 << 20), bytes([0x5a]) * (1 << 20),
             bytes([0xa5]) * (1 << 20)]
    for i, data in enumerate(disks):
        with open(t.path('disk%d' % i), 'wb') as f:
            f.write(data)
        args += ['-drive', 'if=none,id=d%d,format=raw,file=%s'
                 % (i, t.path('disk%d' % i))]
    hub = 'usb-hub,bus=x.0,port=1,id=h'
    port = 'port=2'
    if where == 'hub':
        port = 'port=1.2'
        args += ['-device', hub]
    disk = 'usb-storage,drive=d%d,id=u%d,bus=x.0,' + port
    args += ['-device', disk % (0, 0)]

    def check(c, data):
        assert number(c, '" udisk" open-dev to dk dk'), 'cannot open'
        equal(number(c, 'bb 3 1 " read-blocks" dk $call-method'), 1,
              'blocks read')
        equal(number(c, 'bb 200 sum'), sum(data[0x600:0x800]), 'sum')
        c.command('dk close-dev')
        return c.command('dev udisk pwd .properties device-end')

    with t.boot(args) as c, socket.socket(socket.AF_UNIX) as monitor:
        monitor.connect(path)

        def rescan(command, changed=True):
            monitor.sendall(command.encode() + b'\n')
            time.sleep(0.5)
            equal(number(c, 'probe-usb 1 and'), int(changed),
                  'change after ' + command)
            equal(c.command('depth .').split()[0], '0', 'stack depth')

        c.command('hex 0 value dk 0 value bb 200 alloc-mem to bb')
        c.command(': sum 0 -rot bounds ?do i c@ + loop ffffffff and ;')
        node = check(c, disks[0])
        rescan('', False)
        for i in 1, 2:
            rescan('device_del u%d' % (i - 1))
            equal(number(c, '" udisk" open-dev'), 0, 'disk that is gone')
            assert 'udisk' not in c.command('devalias'), 'alias is left'
            rescan('device_add ' + disk % (i, i))
            equal(check(c, disks[i]), node, 'node of the new disk')
        if where == 'hub':
            rescan('device_del h')
            equal(number(c, '" udisk" open-dev'), 0, 'disk behind the hub')
            rescan('device_add ' + hub)
        rescan('', False)


def first_disk(machine):
    return [k for k in machine.disks if k not in ('usb', 'sbus')][:1]


def writable_disks(machine):
    # The drivers for the SCSI controllers of the old machines only read
    return [k for k in machine.disks if k not in ('scsi', 'lsi', 'sbus')]


@case('fat-write', params=writable_disks)
def test_fat_write(t, kind):
    """Create, write, shorten, rename and delete files."""
    volume = image.fat16({'OLD.TXT': image.pattern(5000, 1),
                          'SUB/GONE.BIN': image.pattern(3000, 2)})
    data = image.pattern(0x9000, 3)
    disk = t.disk(kind, image.mbr([(6, volume)])
                  if mbr_disk(t.machine) else volume)
    where = '%s:%s,\\' % ('udisk' if kind == 'usb' else 'disk',
                         '1' if mbr_disk(t.machine) else '')
    with t.boot(disk) as c:
        c.command('hex 0 value ih 0 value ok? 0 value bb')
        c.command('9000 alloc-mem to bb')
        c.command(': m ( ... str len -- ... ) ih $call-method ;')
        # Like image.pattern()
        c.command(': pattern ( seed addr len -- ) bounds do '
                  '41c64e6d * 3039 + ffffffff and dup lbsplit '
                  'i 3 + c! i 2+ c! i 1+ c! i c! 4 +loop drop ;')
        c.command('3 bb 9000 pattern')

        def use(path):
            assert number(c, '" %s%s" open-dev to ih ih' % (where, path)), path

        def true(line):
            assert number(c, line), line

        use('')
        for name, attr in (('A long file name.text', 0x20), ('NEW.BIN', 0x20),
                           ('A new directory', 0x10)):
            true('" %s" %x 5c22 1822 " create-file" m' % (name, attr))
        for i in range(12):
            true('" Another long name, number %d" 20 5c22 0 " create-file" m'
                 % i)
        c.command('ih close-dev')
        use('a long file name.text')
        for start, length in ((0, 0x123), (0x123, 0x5000), (0x5123, 0x3edd)):
            equal(number(c, 'bb %x + %x " write" m' % (start, length)),
                  length, 'bytes written')
        c.command('ih close-dev')
        use('NEW.BIN')
        number(c, 'bb 3000 " write" m')
        true('1001 " truncate" m')
        number(c, '800 0 " seek" m')
        equal(number(c, 'bb 10 " write" m'), 0x10, 'bytes written')
        c.command('ih close-dev')
        use('sub\\gone.bin')
        true('" remove-file" m')
        c.command('ih close-dev')
        use('A new directory')
        c.command('" first-cluster" m value dir ih close-dev')
        use('SUB')
        true('" moved" dir " rename-file" m')
        c.command('ih close-dev')
        use('another long name, number 11')
        true('" OTHER.TXT" 0 " rename-file" m')
        c.command('ih close-dev')
        equal(c.command('depth .').split()[0], '0', 'stack depth')
    with open(t.path('disk.img'), 'rb') as f:
        after = f.read()
    if mbr_disk(t.machine):
        after = after[2048 * 512:][:len(volume)]
    expected = {'OLD.TXT': image.pattern(5000, 1),
                'A long file name.text': data,
                'NEW.BIN': data[:0x800] + data[:0x10] + data[0x810:0x1001],
                'A new directory/': None, 'A new directory/moved/': None,
                'OTHER.TXT': b''}
    expected.update({'Another long name, number %d' % i: b''
                     for i in range(11)})
    found = image.read_fat16(after)
    equal(sorted(found), sorted(expected), 'files')
    for name in expected:
        assert found[name] == expected[name], 'contents of ' + name


FILES = [image.fat16({'PART%d.TXT' % n: b'partition %d\r\n' % n,
                      'SUB/DATA.BIN': image.pattern(5000, n)}, label='P%d' % n)
         for n in range(1, 5)]


def check_partitions(c, names):
    for part, name in names.items():
        out = c.command('dir disk:%s,\\' % part)
        if name:
            assert name.lower() in out.lower(), 'partition %r: %s' % (part, out)
        else:
            assert 'part' not in out.lower().split('\n', 1)[-1], out


def mbr_disk(machine):
    # The SPARC firmware knows Sun labels instead
    return [] if 'sparc' in machine.traits else first_disk(machine)


@case('mbr', params=mbr_disk)
def test_mbr(t, kind):
    disk = image.mbr([(6, FILES[0]), (6, FILES[1])],
                     [(6, FILES[2]), (6, FILES[3])])
    with t.boot(t.disk(kind, disk)) as c:
        check_partitions(c, {'': 'PART1', '1': 'PART1', '2': 'PART2',
                             '5': 'PART3', '6': 'PART4', '4': None,
                             '7': None})
        # Partition 0 is the whole disk
        c.command('0 value dk 200 alloc-mem value bb')
        assert number(c, '" disk:0" open-dev to dk dk'), 'cannot open disk:0'
        number(c, 'bb 200 " read" dk $call-method')
        equal(number(c, 'bb 1fe + c@ 8 lshift bb 1ff + c@ +'), 0x55aa,
              'signature')
        equal(number(c, 'bb 1c6 + c@ bb 1c7 + c@ 8 lshift +'), 2048,
              'start of the first partition')


@case('sun-label', 'sparc', params=lambda m: m.disks[:1])
def test_sun_label(t, kind):
    files = FILES
    if t.machine.target == 'ss5':       # no FAT in this ROM
        files = [image.ext2(name='PART%d' % n) for n in range(1, 4)]
    disk = image.sun([(2, files[0]), (4, files[1]), None, (8, files[2])])
    with t.boot(t.disk(kind, disk)) as c:
        check_partitions(c, {'': 'PART1', '0': 'PART1', 'a': 'PART1',
                             '1': 'PART2', 'b': 'PART2', 'd': 'PART3',
                             'c': None, 'h': None})
        # A unit address with a comma, as in sd@3,0
        path = re.search(r'^disk +(/[^\s:]+)', c.command('devalias'), re.M)
        out = c.command('dir %s:b,\\' % path.group(1))
        assert 'part2' in out.lower(), out


@case('next-label', 'sparc', params=lambda m: m.disks[:1]
      if m.target != 'sparc64' else ())
def test_next_label(t, kind):
    """A NeXT label, alone and behind a Sun label. The Sun label keeps the
    boot block, which is what a path without a file means."""
    files = [image.ext2(name='PART%d' % n) for n in range(1, 4)]
    names = {'a': 'PART1', '': 'PART1', '0': 'PART1', 'b': 'PART2',
             'd': 'PART3', 'c': None, 'h': None}
    for boot in (None, b'BOOT'.ljust(4096, b'.')):
        disk = image.next_disk(files[:2] + [None, files[2]], boot)
        with t.boot(t.disk(kind, disk)) as c:
            check_partitions(c, names)
            c.command('0 value dk 200 alloc-mem value bb')
            assert number(c, '" disk:a" open-dev to dk dk'), 'open'
            equal(number(c, 'bb 200 " read" dk $call-method'), 512, 'read')
            out = c.command('bb 4 type')
            assert ('BOOT' in out) == bool(boot), out


@case('boot-block-fs', 'sparc', params=lambda m: m.disks[:1])
def test_boot_block_fs(t, kind):
    """A boot block brings its own package for a filesystem that we know. It
    gets the path in Sun's form, and opens the deblocker, which must not fail
    if there is no dma-alloc below."""
    disk = image.sun([(2, image.ext2('SUN'))])
    with t.boot(t.disk(kind, disk)) as c:
        for line in ('hex " /packages" find-device new-device',
                     '" ext2-file-system" device-name',
                     '0 instance value deb',
                     ': block-size 200 ; : max-transfer 400 ;',
                     ': read-blocks nip nip ;',
                     ': dma-alloc " dma-alloc" $call-parent ;',
                     ': dma-free " dma-free" $call-parent ;',
                     ': open 0 0 " deblocker" $open-package dup to deb 0<> ;',
                     ': close deb close-package ;',
                     ': path my-args ;',
                     'finish-device device-end 0 value ih'):
            out = c.command(line)
            assert not BAD.search(out), out
        assert number(c, '" disk:a,|platform|boot" open-dev to ih ih'), 'open'
        out = c.command('" path" ih $call-method type')
        assert '|platform|boot' in out, out
        c.command('ih close-dev')


@case('sun-boot', 'sparc', params=lambda m: m.disks[:1])
def test_sun_boot(t, kind):
    """Without a slice, a disk with Sun's label starts from slice a."""
    program = b'\\ Forth\n." slice " bootpath type cr\n'
    program = program.replace(b'bootpath',
                              b'" bootpath" " /chosen" find-package drop '
                              b'get-package-property drop decode-string '
                              b'2swap 2drop')
    disk = image.sun([(2, program.ljust(4096, b' ')), (4, FILES[0])])
    with t.boot(t.disk(kind, disk)) as c:
        for path in 'disk', 'disk:a':
            out = c.command('boot ' + path)
            assert re.search(r'slice \S+:a\s', out), path + ': ' + out
        assert 'slice' not in c.command('boot disk:b')
        # The whole disk is still there
        c.command('0 value dk 200 alloc-mem value bb')
        assert number(c, '" disk" open-dev to dk dk'), 'cannot open disk'
        number(c, 'bb 200 " read" dk $call-method')
        equal(number(c, 'bb 1fc + c@ 8 lshift bb 1fd + c@ +'), 0xdabe, 'label')


@case('sun-boot-first', 'sparc', params=lambda m: m.disks[:1])
def test_sun_boot_first(t, kind):
    """Slice a begins with the first sector, like on many disks with Solaris.
    The boot block, an a.out file, is found without a slice, too. The path
    still has the slice, because the kernel needs it."""
    header = struct.pack('>8I', 0x01030107, 8, 0, 0, 0, 0x4000, 0, 0)
    code = bytes.fromhex('81c3e00801000000')
    disk = image.sun([(2, bytes(512) + (header + code).ljust(3584, b'\0'))],
                     first=0)
    with t.boot(t.disk(kind, disk)) as c:
        for path in 'disk', 'disk:a':
            c.command('load ' + path)
            out = c.command('" bootpath" " /chosen" find-package drop '
                            'get-package-property drop decode-string '
                            '." slice " type cr 2drop')
            assert re.search(r'slice \S+:a\s', out), path + ': ' + out


ALIASES = {
    # Arguments for the disks a, b, and the CDs c, d
    'virtio': (['-device', 'virtio-blk-pci,drive=a',
                '-device', 'virtio-blk-pci,drive=b'], 'virtio', 2, 0),
    'nvme': (['-device', 'nvme,serial=a,drive=a',
              '-device', 'nvme,serial=b,drive=b'], 'nvme', 2, 0),
    'vscsi': (['-device', 'virtio-scsi-pci'] + [
        x for i, d in enumerate('abcd') for x in (
            '-device', 'scsi-%s,drive=%s,scsi-id=%d' %
            ('hd' if d in 'ab' else 'cd', d, i))], None, 2, 2),
    'lsi': (['-device', 'lsi53c810,id=lsi0{pci}'] + [
        x for i, d in enumerate('abcd') for x in (
            '-device', 'scsi-%s,drive=%s,bus=lsi0.0,scsi-id=%d' %
            ('hd' if d in 'ab' else 'cd', d, i))], None, 2, 2),
}


def alias_kinds(m):
    kinds = [k for k in ('virtio', 'nvme') if k in m.disks]
    if 'virtio' in m.disks:
        kinds.append('vscsi')
    if m.name in ('x86-pc', 'amd64-pc', 'sparc64-sun4u', 'ppc-mac99',
                  'ppc-g3beige'):
        kinds.append('lsi')
    return kinds


def device_aliases(c):
    return dict(re.findall(r'(?m)^(\S+) +(/\S+)', c.command('devalias', 30)))


@case('aliases', params=alias_kinds)
def test_aliases(t, kind):
    """Every disk has an alias, the first one is without a number, too."""
    args, prefix, disks, cds = ALIASES[kind]
    bus = ',bus=pciB' if t.machine.name == 'sparc64-sun4u' else ''
    drives = []
    for d in 'abcd'[:disks + cds]:
        with open(t.path(d), 'wb') as f:
            f.write(image.pattern(1 << 20, ord(d)))
        drives += ['-drive', 'if=none,id=%s,format=raw,file=%s' %
                   (d, t.path(d))]
    args = [a.replace('{pci}', bus) for a in args]
    if bus:
        args = [a + bus if re.match('virtio-', a) else a for a in args]
    with t.boot(drives + args) as c:
        a = device_aliases(c)
        equal(a['disk0'], a['disk'], 'disk')
        assert a['disk1'] != a['disk0'], a
        equal((a['hd0'], a['hd1']), (a['disk0'], a['disk1']), 'hd')
        assert 'disk2' not in a, a
        if prefix:
            equal((a[prefix + '0'], a[prefix + '1']),
                  (a['disk0'], a['disk1']), prefix)
        paths = [v for k, v in a.items() if re.match(r'cdrom\d', k)]
        assert len(paths) >= cds and len(set(paths)) == len(paths), a
        # They lead to the disks that they should
        for name, seed in ('disk0', 'a'), ('disk1', 'b'):
            c.command('" %s" open-dev value dk%s 200 alloc-mem value bb%s' %
                      (name, name, name))
            c.command('bb%s 200 " read" dk%s $call-method' % (name, name))
            want = image.pattern(512, ord(seed))[:4]
            got = bytes(number(c, 'bb%s %x + c@' % (name, i))
                        for i in range(4))
            equal(got, want, name)


@case('net-aliases', params=lambda m: ('two',)
      if len([n for n in m.nics if n != 'sungem']) > 1 else ())
def test_net_aliases(t, _):
    """So has every network card, with drivers that share no code."""
    cards = [n for n in t.machine.nics if n != 'sungem'][:2]
    bus = ',bus=pciB' if t.machine.name == 'sparc64-sun4u' else ''
    args = []
    for i, card in enumerate(cards):
        args += ['-netdev', 'user,id=u%d' % i,
                 '-device', '%s,netdev=u%d%s' % (card, i, bus)]
    with t.boot(args) as c:
        a = device_aliases(c)
        equal(a['net0'], a['net'], 'net')
        assert a['net1'] != a['net0'], a


@case('usb-default', params=lambda m: ('alone', 'other')
      if 'usb' in m.disks else ())
def test_usb_default(t, how):
    """A USB disk is "disk" only if there is no other one."""
    usb = t.disk('usb', image.pattern(1 << 20, 1))
    kind = [k for k in t.machine.disks if k in ('virtio', 'nvme')][:1]
    if how == 'other':
        if not kind:
            raise Skip('no other disk')
        name = t.path('second.img')
        with open(name, 'wb') as f:
            f.write(image.pattern(1 << 20, 2))
        usb = usb + ['-drive', 'if=none,id=other,format=raw,file=' + name,
                     '-device', 'virtio-blk-pci,drive=other'
                     if kind == ['virtio'] else
                     'nvme,serial=o,drive=other']
    with t.boot(usb) as c:
        a = device_aliases(c)
        equal(a['usb-disk0'], a['usb-disk'], 'usb-disk')
        equal(a['disk'] == a['usb-disk'], how == 'alone', 'disk')
        equal(a['hd'], a['disk'], 'hd')
        if how == 'other':
            return
        # With a password, it must not be what starts by itself
        c.command('true to security-verified? s" secret" '
                  's" security-password" $setenv')
        for mode in 'command', 'full', 'none':
            c.command('dev /aliases " disk" delete-property '
                      '" hd" delete-property device-end')
            c.command('s" %s" s" security-mode" $setenv '
                      'true to security-verified? (default-disk)' % mode)
            equal('disk' in device_aliases(c), mode == 'none',
                  'disk with the mode ' + mode)


@case('asr', params=lambda m: ('none',)
      if m.name == 'sparc64-sun4u' else ())
def test_asr(t, _):
    """Solaris asks for the list of disabled parts."""
    with t.boot() as c:
        client_service(c)
        for name in 'export-len', 'list-keys-len':
            equal(number(c, '" SUNW,asr-%s" cs 1+' % name), 0, name)


# Each kind of machine has its own slice with a boot block on a CD
CD_SLICES = {'sparc64-sun4u': 'f', 'sparc32-ss5': 'd', 'ss5-rom': 'd',
             'sparc32-ss1000': 'e'}


@case('sun-cdrom', params=lambda m: ('slice',) if m.name in CD_SLICES else ())
def test_sun_cdrom(t, _):
    """The alias has the slice, as boot blocks add a file name to the path."""
    boot = CD_SLICES[t.machine.name]
    parts = [(2, image.pattern(4096, 1))] + [None] * 7
    parts[ord(boot) - ord('a')] = (4, image.pattern(4096, 2))
    with open(t.path('cd.iso'), 'wb') as f:
        f.write(image.sun(parts))
    with t.boot(['-cdrom', t.path('cd.iso')]) as c:
        assert re.search(r'cdrom +/\S+:%s\s' % boot, c.command('devalias')), 'alias'
        c.command('200 alloc-mem value bb')
        c.command(': first-sector open-dev >r bb 200 " read" r@ $call-method '
                  'drop r> close-dev ;')
        c.command(': byte bb + c@ ;')
        for path, part in ('cdrom', 4), ('cdrom:' + boot, 4), ('cdrom:a', 2):
            c.command('" %s" first-sector' % path)
            want = dict(p for p in parts if p)[part][:4]
            got = number(c, '0 byte 8 << 1 byte + 8 << 2 byte + 8 << 3 byte +')
            equal(got, int.from_bytes(want, 'big'), path)
        c.command('" cdrom:" first-sector')
        equal(number(c, '1fc byte 8 << 1fd byte +'), 0xdabe, 'label')


@case('gpt', params=first_disk)
def test_gpt(t, kind):
    disk = image.gpt([(image.BASIC, FILES[0]), (image.ESP, FILES[1])])
    with t.boot(t.disk(kind, disk)) as c:
        check_partitions(c, {'1': 'PART1', '2': 'PART2', '3': None})
        c.command('0 value dk 200 alloc-mem value bb')
        assert number(c, '" disk:0" open-dev to dk dk'), 'cannot open disk:0'
        number(c, '200 0 " seek" dk $call-method')
        number(c, 'bb 200 " read" dk $call-method')
        out = c.command('bb 8 type')
        assert 'EFI PART' in out, out


def has_menu(c):
    return number(c, '" /packages/boot-menu" find-dev if drop 1 else 0 then')


def nics(machine):
    usb = ['usb-net', 'usb-net-hub'] if 'usb' in machine.traits else []
    return list(machine.nics) + usb


@case('net', params=nics)
def test_net(t, model):
    """Get an address with DHCP and load files with TFTP."""
    # Many blocks, and a size that is a multiple of the block size
    files = {'boot.bin': image.pattern(300000, 5),
             'even.bin': image.pattern(1428 * 2, 6),
             'hi.fth': b'\\ boot program\n." BOOTED " 6 7 * .d\n'}
    with t.boot(t.network(model, files, 'boot.bin')) as c:
        out = c.command('dhcp net')
        assert 'Address 10.0.2.15 netmask 255.255.255.0' in out, out
        c.command(': sum 0 -rot bounds ?do i c@ + loop ffffffff and ;')
        c.command('hex 0 value ih load-base value buf')
        for args, name in (('', 'boot.bin'), ('dhcp', 'boot.bin'),
                           (',even.bin', 'even.bin'),
                           ('10.0.2.2,even.bin,10.0.2.15', 'even.bin')):
            data = files[name]
            assert number(c, '" net:%s" open-dev to ih ih' % args), 'open'
            c.command('buf 50000 erase')
            equal(number(c, 'buf " load" ih $call-method'), len(data),
                  'size of net:' + args)
            equal(number(c, 'buf %x sum' % len(data)), sum(data),
                  'sum of net:' + args)
            c.command('ih close-dev')
        out = c.command('" net:,missing" open-dev to ih buf " load" ih '
                        "' $call-method catch 0<> . 2drop 2drop")
        assert 'TFTP error: File not found' in out and '-1' in out, out
        out = c.command('ih close-dev boot net:,hi.fth')
        assert 'BOOTED 42' in out, out
        out = c.command('boot net:,missing')
        assert 'TFTP error: File not found' in out, out
        assert 'Load failed' in out and 'Evaluating' not in out, out
        for args, answer in (('10.0.2.2', 'is alive'),
                             ('10.0.2.2,10.0.2.15,,200', 'is alive'),
                             ('10.0.2.77,10.0.2.15,,200', 'No answer'),
                             ('10.0.2.2,10.0.2.999', 'Bad arguments'),
                             # QEMU can wait a second before it answers
                             ('fec0::2,,,3000', 'is alive'),
                             ('fec0::2::1', 'Bad arguments')):
            out = c.command('ping net:' + args)
            assert answer in out, out
        out = c.command('" net:10.0.2.2,file,1.2.3" open-dev .')
        assert 'Bad arguments' in out and out.split()[-2:] == ['0', 'ok'], out
        equal(c.command('depth .').split()[0], '0',
              'stack depth')


@case('net-multicast', params=nics)
def test_net_multicast(t, model):
    """The cards receive multicasts, IPv6 needs them."""
    frame = image.router_solicitation()
    with t.boot(t.network(model, {}, '')) as c:
        c.command('hex 0 value ih 800 alloc-mem value buf 0 value got')
        c.command('" net" open-dev to ih')
        for start in range(0, len(frame), 16):
            c.command(' '.join('%x buf %x + c!' % (byte, start + i)
                      for i, byte in enumerate(frame[start:start + 16])))
        c.command('buf %x " write" ih $call-method drop' % len(frame))
        # An advertisement of a router, to all nodes
        c.command(': ours? buf c@ 33 = buf 5 + c@ 1 = and '
                  'buf 36 + c@ 86 = and ;')
        c.command(': wait 7d0 0 do buf 800 " read" ih $call-method 0> if '
                  'ours? if true to got leave then else 1 ms then loop ;')
        c.command('buf 800 erase wait')
        assert number(c, 'got'), 'no multicast'
        c.command('ih close-dev')


def answer(data, *header, status='200 OK', length=True):
    lines = ['HTTP/1.1 ' + status] + list(header)
    if length:
        lines.append('content-length: %d' % len(data))
    return '\r\n'.join(lines + ['', '']).encode() + data


@case('ipv6-text')
def test_ipv6_text(t):
    """IPv6 addresses as text"""
    with t.boot() as c:
        if not number(c, '" obp-tftp" find-package if drop 1 else 0 then'):
            raise Skip('this build has no network')
        c.command('dev /packages/obp-tftp 10 alloc-mem value ip')
        for text, address in (
                ('::', '::'), ('::1', '::1'), ('fe80::', 'fe80::'),
                ('2001:DB8::a:0:0:1', '2001:db8::a:0:0:1'),
                ('2001:0db8:0:0:1:0:0:0', '2001:db8:0:0:1::'),
                ('1:2:3:4:5:6:7:8', '1:2:3:4:5:6:7:8'),
                ('1:2:3:4:5:6:0:8', '1:2:3:4:5:6:0:8'),
                ('1:2:3:4:5:6:7', ''), ('1:2:3:4:5:6:7:8:9', ''),
                ('1::2::3', ''), (':1', ''), ('12345::', ''), ('1::g', ''),
                ('10.0.0.1', ''), ('host', ''), ('', '')):
            out = c.command('" %s" ip parse-ip6 if ip .ip6 else ." no" then'
                            % text)
            got = out.split()[0]
            equal(got, address or 'no', text)
            if address:
                want = ipaddress.ip_address(address).packed
                for i in range(0, 16, 4):
                    equal(number(c, 'ip %x + l@-be' % i),
                          struct.unpack('>I', want[i:i + 4])[0], text)
        equal(c.command('depth .').split()[0], '0', 'depth')


@case('web', params=lambda m: ('good', 'bad', 'ipv6', 'ipv6-bad', 'both')
      if m.nics else ())
def test_web(t, network):
    """Load files with HTTP, also when packets get lost, arrive twice, or in
    the wrong order. IPv6 is for networks without IPv4, and for names that
    have no IPv4 address."""
    bad = 'bad' in network
    ip6 = {'both': 'both', 'ipv6': 'only', 'ipv6-bad': 'only'}.get(network)
    host = webserver.URL6 if ip6 else '10.0.0.1'
    data = image.pattern(60000 if bad else 200000, 9)
    good = hashlib.sha256(data).hexdigest()
    program = b'\\ boot program\n." BOOTED " 6 7 * .d\n'
    files = {'/dir/data.bin': answer(data),
             '/closed': answer(data, length=False),
             '/moved': answer(b'', 'Location: http://%s/dir/data.bin' % host,
                              status='302 Found'),
             '/tls': answer(b'', 'Location: https://www.example.org/',
                            status='301 Moved'),
             '/circle': answer(b'', 'Location: http://%s/circle' % host,
                               status='301 Moved'),
             '/pieces': answer(b'', 'Transfer-Encoding: chunked'),
             '/noise': b'SSH-2.0-' + b'x' * 40000,
             '/hi.fth': answer(program)}
    if bad:
        # Some get lost, and some arrive twice. This must not be regular, or it
        # can always be the same packet that gets lost.
        rng = random.Random(7)
        server = webserver.WebServer(
            files, lambda n: rng.choice((0, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2)),
            swap=5, ip6=ip6)
    else:
        server = webserver.WebServer(files, ip6=ip6)
    model = t.machine.nics[0]
    nic = t.machine.nic_args(model, None, None, server.netdev('n'))
    with server, t.boot(nic) as c:
        c.command(': sum 0 -rot bounds ?do i c@ + loop ffffffff and ;')
        c.command('hex 0 value ih load-base value buf')

        def load(url):
            """What the load method returns: an error, or the size."""
            url = url.replace('/', '\\')
            if ip6 == 'only':
                # There is no DHCP server, one try is enough
                url = ',%s,,,1' % url
            assert number(c, '" net:%s" open-dev to ih ih' % url), 'open'
            c.command('buf 40000 erase', 60)
            out = c.command('buf " load" ih \' $call-method catch '
                            'if 2drop 2drop -1 then u. ih close-dev', 60)
            return out, out.split()[-2]

        site = 'http://www.example.org'
        can_hash = number(c, '" (sha256)" $find if drop 1 else 2drop 0 then')
        urls = ['/moved', '/dir/data.bin' +
                ('#sha256=' + good if can_hash else '')]
        if not bad:
            urls += ['/dir/data.bin', '/closed']
        for url in urls:
            out, size = load(site + url)
            equal(size, '%X' % len(data), url)
            equal(number(c, 'buf %x sum' % len(data)), sum(data),
                  'sum of ' + url)
        if not bad:
            for url, message in (
                    ('/dir/data.bin#sha256=' + good[::-1],
                     'wrong SHA-256' if can_hash else 'can not check'),
                    ('/dir/data.bin#sha256=12', 'Bad address'),
                    ('/missing', '404 Not Found'), ('/tls', 'https:'),
                    ('/circle', 'circles'), ('/pieces', 'chunked'),
                    ('/noise', 'not a web server'),
                    (':81/', 'refuses the connection')):
                out, size = load(site + url)
                assert message in out and size.strip('F') == '', out
            out, size = load('http://nowhere.example.org/')
            assert 'No address for' in out, out
        out = c.command('boot net:http:\\\\%s\\hi.fth' % host, 60)
        assert 'BOOTED 42' in out, out
        equal(c.command('depth .').split()[0], '0', 'stack depth')
    equal(server.errors, [], 'complaints of the server')
    if not bad:
        assert bool(ip6) == server.neighbour, 'neighbours'


@case('uefi', 'efi', params=first_disk)
def test_uefi(t, kind):
    """The default boot loader of an EFI system partition is started."""
    arch, name = (('x86_64', 'BOOTX64') if t.machine.target == 'amd64' else
                  ('aarch64', 'BOOTAA64'))
    app = image.efi_app(arch, 'Hello from UEFI\r\n')
    esp = image.fat16({'EFI/BOOT/%s.EFI' % name: app})
    disk = image.gpt([(image.ESP, esp)])
    with t.boot(t.disk(kind, disk)) as c:
        out = c.command('boot disk:1,\\EFI\\BOOT\\%s.EFI' % name)
        assert 'Hello from UEFI' in out, out
        equal(c.command('1 2 + .').split()[0], '3', 'prompt after the program')


@case('uefi-wait', 'efi', params=first_disk)
def test_uefi_wait(t, kind):
    """A program can stop the CPU until the next interrupt, as iPXE does."""
    arch, name = (('x86_64', 'BOOTX64') if t.machine.target == 'amd64' else
                  ('aarch64', 'BOOTAA64'))
    app = image.efi_app(arch, 'Still awake\r\n', wait=8)
    esp = image.fat16({'EFI/BOOT/%s.EFI' % name: app})
    with t.boot(t.disk(kind, image.gpt([(image.ESP, esp)]))) as c:
        for _ in range(2):
            out = c.command('boot disk:1,\\EFI\\BOOT\\%s.EFI' % name)
            assert 'Still awake' in out, out


@case('uefi-net', 'efi', params=lambda m: m.nics)
def test_uefi_net(t, model):
    """A program sends and receives with the simple network protocol. The
    network works for us again when it is done."""
    if t.machine.target != 'amd64':
        raise Skip('the test program is for x86_64')
    app = image.efi_network_app('Got an answer\r\n')
    esp = image.fat16({'EFI/BOOT/BOOTX64.EFI': app})
    disk = t.disk(first_disk(t.machine)[0], image.gpt([(image.ESP, esp)]))
    net = t.network(model, {'hi.fth': b'\\ boot program\n." BOOTED "\n'},
                    'hi.fth')
    with t.boot(disk + net) as c:
        for _ in range(2):
            out = c.command('boot disk:1,\\EFI\\BOOT\\BOOTX64.EFI')
            assert 'Got an answer' in out, out
        assert 'BOOTED' in c.command('boot net:,hi.fth')


@case('uefi-multicast', 'efi', params=lambda m: m.nics)
def test_uefi_multicast(t, model):
    """A program gets the multicasts that it asks for, and no others."""
    arch = {'amd64': 'x86_64', 'arm64': 'aarch64'}.get(t.machine.target)
    if not arch:
        raise Skip('the test program is for x86_64 and arm64')
    name = {'x86_64': 'BOOTX64.EFI', 'aarch64': 'BOOTAA64.EFI'}[arch]
    esp = image.fat16({'EFI/BOOT/' + name: image.efi_multicast_app(arch)})
    disk = t.disk(first_disk(t.machine)[0], image.gpt([(image.ESP, esp)]))
    with t.boot(disk + t.network(model, {}, '')) as c:
        out = c.command('boot disk:1,\\EFI\\BOOT\\' + name)
        assert '-++' in out, out


@case('uefi-driver', 'efi', params=first_disk)
def test_uefi_driver(t, kind):
    """A program brings a driver, as iPXE does. It is connected to a device,
    and stopped before the device goes away."""
    if t.machine.target != 'amd64':
        raise Skip('the test program is for x86_64')
    app = image.efi_driver_app('The driver has stopped\r\n')
    esp = image.fat16({'EFI/BOOT/BOOTX64.EFI': app})
    with t.boot(t.disk(kind, image.gpt([(image.ESP, esp)]))) as c:
        for _ in range(2):
            out = c.command('boot disk:1,\\EFI\\BOOT\\BOOTX64.EFI')
            assert 'The driver has stopped' in out, out


@case('disk-opens', params=lambda m: m.disks)
def test_disk_opens(t, kind):
    """The last of the users that a disk has closes it, and not the first."""
    disk = bytes(i * 7 & 0xff for i in range(512)) * 2048
    with t.boot(t.disk(kind, disk)) as c:
        c.command('0 value one 0 value two 200 alloc-mem value buf')
        path = '" %s" open-dev' % ('udisk' if kind == 'usb' else 'disk')
        c.command('%s to one %s to two' % (path, path))
        c.command('one close-dev')
        equal(number(c, 'buf 200 " read" two $call-method'), 0x200, 'read')
        equal(number(c, 'buf 5 + c@'), disk[5], 'byte')
        c.command('two close-dev %s to one' % path)
        equal(number(c, 'buf 200 " read" one $call-method'), 0x200, 'again')
        c.command('one close-dev')
        equal(c.command('depth .').split()[0], '0', 'depth')


@case('boot-default', 'efi', params=first_disk)
def test_boot_default(t, kind):
    """boot finds the boot loader of a UEFI system by itself, but not when it
    has been asked for something else."""
    arch, name = (('x86_64', 'BOOTX64') if t.machine.target == 'amd64' else
                  ('aarch64', 'BOOTAA64'))
    app = image.efi_app(arch, 'Hello from UEFI\r\n')
    esp = image.fat16({'EFI/BOOT/%s.EFI' % name: app})
    disk = image.gpt([(image.ESP, esp)])
    with t.boot(t.disk(kind, disk)) as c:
        for command, wanted in (('boot', True), ('boot disk', True),
                                ('boot disk with options', True),
                                ('boot disk -h', False),
                                ('boot disk:1,\\MISSING', False),
                                ('boot nothing', False)):
            out = c.command(command)
            equal('Hello from UEFI' in out, wanted, command)
            equal(c.command('depth .').split()[0], '0', 'depth')


class Android:
    """A disk with Android boot images. The kernel is image.efi_kernel."""

    def __init__(self, t, **options):
        arch = {'amd64': 'x86_64', 'arm64': 'aarch64'}.get(t.machine.target)
        if not arch:
            raise Skip('the test program is for x86_64 and arm64')
        version = options.get('version', 4)
        kernel = image.efi_kernel(arch)
        self.vbmeta = image.android_vbmeta(image.android_chain('boot'),
                                           options.get('flags', 0))
        self.chained = image.android_vbmeta(b'')
        parts = [('misc', image.android_misc(options.get('slots'),
                                             options.get('command', '')))]
        for slot in 'ab':
            boot = image.android_boot(kernel, b'', 'generic-' + slot, version)
            parts += [
                ('boot_' + slot, image.android_footer(boot, self.chained,
                                                      1 << 20)),
                ('init_boot_' + slot, image.android_boot(
                    b'', b'(generic %s)' % slot.encode(), '', version)),
                ('vendor_boot_' + slot, image.android_vendor_boot(
                    [(1, b'(platform)'), (2, b'(recovery)'), (3, b'(dlkm)')],
                    'vendor bootconfig', b'androidboot.hardware=test\n',
                    version)),
                ('vbmeta_' + slot, self.vbmeta.ljust(65536, b'\0'))]
        self.parts = [(image.BASIC, contents, name)
                      for name, contents in parts]
        self.disk = image.gpt(self.parts)

    def start(self, c, line='boot-android disk'):
        """The slot, the command line and the RAM disk of what has started"""
        out = c.command(line)
        m = re.search(r'Loading Android(?: recovery)? from slot (.)\s+'
                      r'(?:Verified, the key is [0-9a-f]{8}\s+)?'
                      r'(.*?)\|([AD]*)\|(.*)\|', out, re.S)
        assert m, out
        equal(c.command('depth .').split()[0], '0', 'depth')
        slot, line, self.tables, disk = m.groups()
        return slot, line, disk


def boot_config(disk):
    """Splits RAM disk and boot configuration, and checks the end"""
    start = disk.index('androidboot.')
    # Two numbers of 4 bytes and the mark. The numbers can have a ';' in them.
    params, end = disk[start:-20], disk[-20:]
    data = params.replace(';', '\n').encode()
    # The kernel program prints bytes that are no text as question marks
    numbers = struct.pack('<II', len(data), sum(data))
    shown = ''.join(chr(b) if 32 <= b < 127 else ';' if b == 10 else '?'
                    for b in numbers)
    equal(end, shown + '#BOOTCONFIG;', 'end of the boot configuration')
    return disk[:start], dict(
        (key, value.strip('"')) for key, value in
        (line.split('=', 1) for line in params.split(';') if line))


@case('android', 'efi', params=first_disk)
def test_android(t, kind):
    """Android starts from its boot partitions, with everything that it wants
    to know."""
    android = Android(t)
    android.parts.append((image.ESP, image.fat16({
        'KERNEL.EFI': image.efi_kernel(
            'x86_64' if t.machine.target == 'amd64' else 'aarch64')})))
    with t.boot(t.disk(kind, image.gpt(android.parts))) as c:
        for _ in range(2):
            slot, line, disk = android.start(
                c, 'boot-android disk quiet androidboot.mine=1 last')
            equal(slot, 'a', 'slot')
            equal(line, 'vendor bootconfig generic-a quiet last', 'command line')
            equal(android.tables, 'D' if t.machine.target == 'arm64' else 'A',
                  'tables')
            disks, params = boot_config(disk)
            # Without what is only for the recovery system
            equal(disks, '(platform)(dlkm)(generic a)', 'RAM disks')
            digest = hashlib.sha256(android.vbmeta + android.chained)
            equal(params, {
                'androidboot.hardware': 'test',
                'androidboot.slot_suffix': '_a',
                'androidboot.force_normal_boot': '1',
                'androidboot.boot_part_uuid':
                    '00000000-0000-0000-0000-000000000002',
                'androidboot.verifiedbootstate': 'orange',
                'androidboot.vbmeta.device_state': 'unlocked',
                'androidboot.veritymode': 'enforcing',
                'androidboot.vbmeta.size':
                    str(len(android.vbmeta + android.chained)),
                'androidboot.vbmeta.hash_alg': 'sha256',
                'androidboot.vbmeta.digest': digest.hexdigest(),
                'androidboot.mine': '1'}, 'boot configuration')
        # Android would ignore the devices if it got the partition, too
        params = boot_config(android.start(
            c, 'boot-android disk quiet androidboot.boot_devices=x/y')[2])[1]
        equal(params.get('androidboot.boot_devices'), 'x/y', 'devices')
        assert 'androidboot.boot_part_uuid' not in params, params
        # Another system gets the ACPI tables again
        out = c.command('boot disk:%d,\\KERNEL.EFI' % len(android.parts))
        assert '|A|' in out, out
        out = c.command('boot-android nothing')
        assert 'Android: Cannot open the disk' in out, out


@case('android-slots', 'efi', params=first_disk)
def test_android_slots(t, kind):
    """A new system that does not say that it works gets only some tries. The
    first one is used when the machine starts."""
    android = Android(t, slots=[(14, 0, 1), (15, 3, 0)])
    with t.boot(t.disk(kind, android.disk)) as c:
        assert 'Loading Android from slot b' in c.text(), c.text()
        for wanted in 'bbaa':
            slot, line, disk = android.start(c)
            equal(slot, wanted, 'slot')
            assert 'generic-' + wanted in line, line
            assert '(generic %s)' % wanted in disk, disk
            assert 'slot_suffix="_%s"' % wanted in disk, disk


@case('android-recovery', 'efi', params=first_disk)
def test_android_recovery(t, kind):
    """Android asks for the recovery system in the partition misc."""
    android = Android(t, command='boot-recovery')
    with t.boot(t.disk(kind, android.disk)) as c:
        _, _, disk = android.start(c)
        assert '(platform)(recovery)(dlkm)(generic a)' in disk, disk
        assert 'force_normal_boot' not in disk, disk
    android = Android(t, command='bootonce-bootloader')
    with t.boot(t.disk(kind, android.disk)) as c:
        # This start was the one that the machine makes by itself
        assert 'restarted for the boot loader' in c.text(), c.text()
        assert 'Loading Android' not in c.text(), c.text()
        android.start(c)


@case('android-old', 'efi', params=first_disk)
def test_android_old(t, kind):
    """Version 3 has everything in the command line. Without verification,
    there is no digest."""
    android = Android(t, version=3, flags=2)
    with t.boot(t.disk(kind, android.disk)) as c:
        _, line, disk = android.start(c)
        equal(disk, '(platform)(recovery)(dlkm)(generic a)', 'RAM disk')
        words = line.split()
        for word in ('vendor', 'generic-a', 'androidboot.slot_suffix=_a',
                     'androidboot.veritymode=disabled'):
            assert word in words, line
        assert 'digest' not in line, line


def signed_android(t, bad):
    """Partitions with signatures, one of them wrong in some way. Returns them
    and the digest of the key."""
    tool = shutil.which('openssl')
    if not tool:
        raise Skip('no openssl')
    s = signing.Signing(tool, t.dir)
    top, other = s.android_key('top', 4096), s.android_key('other')
    parts = dict((name, contents) for _, contents, name in Android(t).parts
                 if name[-2:] == '_a' or name == 'misc')
    # As they are without the AVB structure that Android() has added
    images = {name: parts[name + '_a'] for name in ('init_boot', 'vendor_boot')}
    boot = parts['boot_a']
    images['boot'] = boot[:struct.unpack('>Q', boot[-52:-44])[0]]
    hashes = {n: image.android_hash(n, i) for n, i in images.items()}
    if bad in images:
        # A byte of the command line, or of the RAM disk
        i = images[bad].index({'boot': b'generic-a', 'init_boot': b'(generic a)',
                               'vendor_boot': b'vendor bootconfig'}[bad])
        images[bad] = images[bad][:i] + b'X' + images[bad][i + 1:]
    chained = hashes['boot']
    if bad == 'list':
        chained += hashes['vendor_boot']
    signer = 'top' if bad == 'chain' else 'other'
    chained = s.android_vbmeta(signer, top if bad == 'chain' else other,
                               chained, sha='sha512')
    if bad == 'chain-signature':
        chained = chained[:300] + bytes([chained[300] ^ 1]) + chained[301:]
    vbmeta = image.android_chain('boot', other) + hashes['vendor_boot']
    if bad != 'missing':
        vbmeta += hashes['init_boot']
    vbmeta = s.android_vbmeta('top', top, vbmeta, 2 if bad == 'off' else 0)
    if bad == 'signature':
        i = vbmeta.index(b'vendor_boot')
        vbmeta = vbmeta[:i - 100] + b'X' + vbmeta[i - 99:]
    if bad == 'unsigned':
        vbmeta = image.android_vbmeta(hashes['vendor_boot'])
    parts['boot_a'] = image.android_footer(images['boot'], chained, len(boot))
    parts['init_boot_a'] = images['init_boot']
    parts['vendor_boot_a'] = images['vendor_boot']
    parts['vbmeta_a'] = vbmeta.ljust(65536, b'\0')
    return ([(image.BASIC, contents, name) for name, contents in parts.items()],
            hashlib.sha256(top).hexdigest(),
            hashlib.sha256(vbmeta + chained).hexdigest())


@case('android-locked', 'efi', params=first_disk)
def test_android_locked(t, kind):
    """With the digest of a key, only images that were signed with it start."""
    parts, key, digest = signed_android(t, None)
    android = Android(t)
    with t.boot(t.disk(kind, image.gpt(parts))) as c:
        disk = android.start(c)[2]
        params = boot_config(disk)[1]
        equal(params['androidboot.verifiedbootstate'], 'orange', 'state')
        c.command('setenv android-key ' + key[::-1])
        out = c.command('boot-android disk')
        assert 'Signed with another key' in out and key in out, out
        c.command('setenv android-key ' + key)
        for _ in range(2):
            slot, line, disk = android.start(c, 'boot-android disk quiet')
            equal(line, 'vendor bootconfig generic-a quiet', 'command line')
            disks, params = boot_config(disk)
            equal(disks, '(platform)(dlkm)(generic a)', 'RAM disks')
            for name, wanted in (('verifiedbootstate', 'yellow'),
                                 ('vbmeta.device_state', 'locked'),
                                 ('vbmeta.digest', digest),
                                 ('veritymode', 'enforcing')):
                equal(params['androidboot.' + name], wanted, name)
        # This one says who may start something, so it stays
        c.command('set-defaults')
        assert key in c.command('printenv android-key')


ANDROID_BAD = {
    'boot': 'boot is not what was signed',
    'init_boot': 'init_boot is not what was signed',
    'vendor_boot': 'vendor_boot is not what was signed',
    'list': 'An image is on the wrong list',
    'chain': 'A partition is signed with another key',
    'chain-signature': 'The signature is wrong',
    'signature': 'The signature is wrong',
    'missing': 'A boot partition is not on the signed list',
    'off': 'Verification is turned off in the image',
    'unsigned': 'Signed with another key',
}


@case('android-bad', 'efi', params=lambda m: list(ANDROID_BAD))
def test_android_bad(t, bad):
    """A locked boot loader starts nothing that was changed."""
    parts, key, _ = signed_android(t, bad)
    with t.boot(t.disk(first_disk(t.machine)[0], image.gpt(parts))) as c:
        # Without the key, it is only the business of Android
        Android(t).start(c)
        c.command('setenv android-key ' + key)
        out = c.command('boot-android disk')
        assert ANDROID_BAD[bad] in out, out
        assert '|' not in out, out
        equal(c.command('depth .').split()[0], '0', 'depth')


@case('menu-gpt', 'efi', params=first_disk)
def test_menu_gpt(t, kind):
    """The menu finds an EFI system partition behind many others, as Android
    and ChromeOS have it, and the boot partitions of Android."""
    if t.machine.target != 'amd64':
        raise Skip('the test program is for x86_64')
    app = image.efi_app('x86_64', 'Hello from UEFI\r\n')
    esp = image.fat16({'EFI/BOOT/BOOTX64.EFI': app})
    android = Android(t)
    disk = image.gpt(android.parts + [(image.BASIC, bytes(512))] * 3 +
                     [(image.ESP, esp)])
    with t.boot(t.disk(kind, disk)) as c:
        for wanted, answer in (('Android', 'vendor bootconfig generic-a'),
                               (':%d)' % (len(android.parts) + 4),
                                'Hello from UEFI')):
            start = len(c.log)
            c.key('boot-menu\r', 'Prompt: ', 40)
            lines = [l for l in c.text(start).split('\n') if wanted in l]
            assert len(lines) == 1, c.text(start)
            c.key(lines[0].split()[0], answer)
            c.key(' ', 'Prompt: ')
            c.key('q', '0 > ')


@case('uefi-path', 'efi', params=first_disk)
def test_uefi_path(t, kind):
    """A program knows from which file it is. Without that, shim does not find
    the next boot loader. The rest of the line is for the program."""
    if t.machine.target != 'amd64':
        raise Skip('the test program is for x86_64')
    first = image.fat16({'HERE/PATH.EFI': image.efi_path_app()}, label='ONE')
    second = image.fat16({'PATH.EFI': image.efi_path_app()}, label='TWO')
    disk = image.gpt([(image.ESP, first), (image.ESP, second)])
    with t.boot(t.disk(kind, disk)) as c:
        out = c.command('boot disk:1,\\HERE\\PATH.EFI root=/dev/sda2 quiet')
        assert '\\HERE\\PATH.EFIroot=/dev/sda2 quiet' in out, out
        out = c.command('boot disk:2,\\path.efi')
        assert re.search(r'\\path\.efi\s+ok', out), out


@case('boot-entries', 'efi', params=first_disk)
def test_boot_entries(t, kind):
    """Boot entries in UEFI variables go before the default boot loader. An
    entry can be for the next start only."""
    if t.machine.target != 'amd64':
        raise Skip('the test program is for x86_64')

    def number(*n):
        return struct.pack('<%dH' % len(n), *n)
    setter = image.efi_variables_app([
        ('Boot0001', image.boot_entry('\\ONE.EFI', 1, active=False)),
        ('Boot00AB', image.boot_entry('\\TWO.EFI', 1)),
        # The first two are missing and not active
        ('BootOrder', number(5, 1, 0xab)),
        ('BootNext', number(1))])
    esp = image.fat16({
        'EFI/BOOT/BOOTX64.EFI': image.efi_app('x86_64', 'The default\r\n'),
        'SET.EFI': setter,
        'ONE.EFI': image.efi_app('x86_64', 'Number one\r\n'),
        'TWO.EFI': image.efi_app('x86_64', 'Number two\r\n')})
    disk = image.gpt([(image.ESP, esp)])
    with t.boot(t.disk(kind, disk)) as c:
        names = ('The default', 'Number one', 'Number two')
        for command, wanted in (('efi-boot', 0),
                                ('boot disk:1,\\SET.EFI', None),
                                ('efi-boot', 1), ('efi-boot', 2),
                                ('efi-boot', 2)):
            out = c.command(command)
            equal([n for n in names if n in out],
                  [] if wanted is None else [names[wanted]], command)


@case('secure-boot', 'efi', params=first_disk)
def test_secure_boot(t, kind):
    """With Secure Boot, only signed programs start, and only the owners of
    the keys can change the lists."""
    if t.machine.target != 'amd64':
        raise Skip('the test programs are for x86_64')
    if not shutil.which('openssl'):
        raise Skip('no OpenSSL')
    s = signing.Signing(shutil.which('openssl'), t.dir)
    pk, kek = s.certificate('pk'), s.certificate('kek')
    vendor, other = s.certificate('vendor'), s.certificate('other')
    s.certificate('build', 'vendor', ca=False)
    s.certificate('bad', 'vendor', ca=False)
    bad = s.run('x509', '-in', 'bad.pem', '-outform', 'DER')

    apps = {}

    def app(text):
        return image.efi_app('x86_64', text + '\r\n')

    def program(name, data):
        apps[name.upper() + '.EFI'] = data
    program('plain', app('It runs'))
    program('good', s.program(app('It runs'), 'build'))
    program('strange', s.program(app('It runs'), 'other'))
    program('two', s.program(app('It runs'), 'other', 'build'))
    program('hash', app('It runs as well'))
    program('revoked', s.program(app('It runs too'), 'build'))
    program('badkey', s.program(app('It runs'), 'bad'))
    # Changed after it was signed: the text, and where a section is
    good = apps['GOOD.EFI']
    at = good.index('It'.encode('utf-16le'))
    program('text', good[:at] + b'X' + good[at + 1:])
    at = good.index(struct.pack('<II', 512, 512), 328)
    program('section', good[:at] + struct.pack('<II', 512, 1024) +
            good[at + 8:])
    # Signatures that are not all there
    program('cut', signing.set_table(good, *struct.unpack_from(
        '<II', good, 232))[:-64])
    # The table is part of the file, and the unsigned program follows
    program('swap', apps['PLAIN.EFI'] + good[1536:])

    def x509(cert):
        return signing.sig_list(signing.X509, cert)

    def change(file, name, lists, time, signer=None, append=False,
               by='build'):
        group = image.GLOBAL if name in ('PK', 'KEK') else image.SECURITY
        attributes = 0x27 | (0x40 if append else 0)
        setter = image.efi_variables_app(
            [(name, s.variable(name, lists, time, signer, group, append))],
            group, attributes, status=True)
        program(file, s.program(setter, by))
    digests = signing.sig_list(
        signing.SHA256, signing.program_digest(apps['HASH.EFI']))
    revoked = signing.sig_list(
        signing.SHA256, bytes(32), signing.program_digest(app('It runs too')))
    change('db0', 'db', x509(vendor), 1)
    change('dbx0', 'dbx', revoked, 1)
    change('kek0', 'KEK', x509(kek), 1)
    change('pkbad', 'PK', x509(pk), 1, 'other')
    change('pk0', 'PK', x509(pk), 1, 'pk')
    change('dbno', 'db', x509(other), 2)
    change('dbbad', 'db', x509(other), 2, 'other')
    change('dbold', 'db', x509(other), 1, 'kek')
    change('dbadd', 'db', digests, 2, 'kek', append=True)
    change('dbxadd', 'dbx', x509(bad), 2, 'kek', append=True)
    change('kekbad', 'KEK', x509(other), 2, 'kek')
    change('kekend', 'KEK', b'', 2, 'pk')
    change('pkend', 'PK', b'', 2, 'pk')
    for file, name in ('state', 'SecureBoot'), ('setup', 'SetupMode'):
        program(file, s.program(image.efi_variables_app(
            [(name, b'\0')], status=True), 'build'))
    apps['PLAIN.FTH'] = b'\\ tag: test\n.( It runs) cr\n'
    disk = image.gpt([(image.ESP, image.fat16(apps))])

    OK, REFUSED, PROTECTED = 0, 26, 8
    with t.boot(t.disk(kind, disk)) as c:
        def start(name):
            return c.command('boot disk:1,\\%s.EFI' % name.upper())

        def runs(name, wanted, why):
            out = start(name)
            equal('It runs' in out, wanted, '%s, %s: %s' % (name, why, out))
            if not wanted:
                assert 'Secure Boot' in out, out

        def sets(name, wanted):
            found = re.search(r'returned status (\w+)', start(name))
            equal(int(found.group(1), 16) & 0xffff if found else 0, wanted,
                  name)
        # Without a key, everything is allowed
        c.command('setenv secure-boot? true')
        runs('plain', True, 'setup mode')
        script = 'boot disk:1,\\PLAIN.FTH'
        assert 'It runs' in c.command(script), 'script in setup mode'
        for name in 'db0', 'dbx0', 'kek0':
            sets(name, OK)
        sets('pkbad', REFUSED)
        runs('plain', True, 'still setup mode')
        sets('pk0', OK)

        for name in 'good', 'two':
            runs(name, True, 'signed')
        for name in ('plain', 'strange', 'hash', 'revoked', 'text', 'section',
                     'cut', 'swap'):
            runs(name, False, 'not signed')
        out = c.command(script)
        assert 'It runs' not in out and 'Secure Boot' in out, out
        for name in 'dbno', 'dbbad', 'dbold', 'kekbad':
            sets(name, REFUSED)
        for name in 'state', 'setup':
            sets(name, PROTECTED)
        runs('strange', False, 'no change')
        sets('dbadd', OK)
        runs('hash', True, 'its digest is known now')
        runs('good', True, 'the key is still there')
        runs('badkey', True, 'signed')
        sets('dbxadd', OK)
        runs('badkey', False, 'the key is revoked')
        runs('revoked', False, 'still revoked')
        runs('good', True, 'the other key is not')
        sets('kekend', OK)
        sets('pkend', OK)
        runs('plain', False, 'until the next reset')


@case('secure-page', 'efi', params=first_disk)
def test_secure_page(t, kind):
    """The setup screen installs keys from the ROM, turns Secure Boot on, and
    removes the keys. As long as no program has started, it can be turned off
    again."""
    if t.machine.target != 'amd64':
        raise Skip('the same on all machines')
    tool = shutil.which('openssl')
    if not tool:
        raise Skip('no OpenSSL for the host')
    s = signing.Signing(tool, t.dir)
    keys = {}
    for name, files in (('PK', ['pk']), ('KEK', ['kek']),
                        ('db', ['one', 'two']), ('dbx', ['bad'])):
        for file in files:
            with open(t.path(file + '.der'), 'wb') as f:
                f.write(s.certificate(file))
        keys[name] = [t.path(file + '.der') for file in files]
    # As somebody does it who builds a ROM. db also has a key twice.
    subprocess.run([sys.executable, os.path.join(
        ROOT, 'utils/gen-secureboot-keys.py'), '-o', t.path('keys'),
        '--pk', *keys['PK'], '--kek', *keys['KEK'], '--db', *keys['db'],
        keys['db'][0], '--dbx', *keys['dbx']], check=True,
        stdout=subprocess.DEVNULL)
    app = image.efi_app('x86_64', 'It runs\r\n')
    disk = image.gpt([(image.ESP, image.fat16({
        'PLAIN.EFI': app, 'GOOD.EFI': s.program(app, 'two'),
        'BAD.EFI': s.program(app, 'bad')}))])

    lines = ['hex', '0 value broken']
    find = [': cbfs-file ( name$ -- addr len true | false )']
    for name in 'PK', 'KEK', 'db', 'dbx':
        with open(t.path('keys/' + name), 'rb') as f:
            data = f.read()
        lines.append('create %s-data' % name)
        # cd is a word, so there has to be a zero before it
        lines += [' '.join('0%x c,' % b for b in data[i:i + 32])
                  for i in range(0, len(data), 32)]
        find.append('2dup " secureboot/%s" $= if 2drop %s-data %x %s true exit then' % (
            name, name, len(data), 'broken -' if name == 'db' else ''))
    lines += find + ['2drop false ;', 'decimal']

    with t.boot(t.disk(kind, disk)) as c:
        if not has_menu(c):
            raise Skip('no boot menu')

        def press(key):
            begin = len(c.log)
            c.proc.stdin.write(key)
            c.wait(re.compile(rb'Quit: $'), 40, begin)
            return c.text(begin)

        def choose(out, name):
            row = re.search(r'(\d+)\. ' + name, out)
            assert row, (name, out)
            return press(row.group(1).encode())

        def leave():
            begin = len(c.log)
            c.proc.stdin.write(b'q')
            c.wait(PROMPT, 30, begin)

        def shows(out, name, wanted):
            equal(re.search(r'%s +(.*?) *\r?\n' % name, out).group(1), wanted,
                  name)

        def runs(name, wanted):
            out = c.command('boot disk:1,\\%s.EFI' % name)
            equal('It runs' in out, wanted, name + ': ' + out)
        out = press(b'setup\r')
        shows(out, 'Install the standard keys', 'Not in this ROM')
        assert not re.search(r'\d\. (Secure Boot|Install|Remove all)', out), out
        leave()
        for line in lines:
            out = c.command(line)
            assert not BAD.search(out), out

        # A damaged file must not leave some of the keys behind
        c.command('5 to broken')
        out = choose(press(b'setup\r'), 'Install the standard keys')
        out = choose(out, 'Install the standard keys')
        shows(out, 'Install the standard keys', 'Failed')
        shows(out, r'Owner of the machine \(PK\)', 'None')
        leave()
        c.command('0 to broken')

        out = choose(press(b'setup\r'), 'Install the standard keys')
        shows(out, 'Install the standard keys', 'Press again to confirm')
        shows(out, r'Owner of the machine \(PK\)', 'None')
        out = choose(out, 'Install the standard keys')
        shows(out, 'Install the standard keys', 'Done')
        shows(out, r'Owner of the machine \(PK\)', '1 entry')
        shows(out, r'May change the keys \(KEK\)', '1 entry')
        shows(out, r'Allowed programs \(db\)', '2 entries')
        shows(out, r'Revoked programs \(dbx\)', '1 entry')
        for state in ('Only signed programs can start', 'Everything can start',
                      'Only signed programs can start'):
            out = choose(out, 'Secure Boot')
            shows(out, 'State', state)
        leave()
        runs('GOOD', True)
        runs('PLAIN', False)
        runs('BAD', False)

        out = choose(press(b'setup\r'), 'Secure Boot')
        shows(out, 'State', 'Off after a restart')
        out = choose(choose(out, 'Remove all keys'), 'Remove all keys')
        shows(out, 'Remove all keys', 'Done')
        for name in 'PK', 'KEK', 'db', 'dbx':
            shows(out, r'\(%s\)' % name, 'None')
        leave()
        runs('PLAIN', False)
        equal(number(c, 'depth'), 0, 'depth')


@case('secure-lost', 'efi', params=first_disk)
def test_secure_lost(t, kind):
    """If the flash with the keys can not be read, Secure Boot does not
    take that for a machine without keys."""
    if t.machine.target != 'amd64':
        raise Skip('the test programs are for x86_64')
    disk = image.gpt([(image.ESP, image.fat16({
        'PLAIN.EFI': image.efi_app('x86_64', 'It runs\r\n'),
        'PLAIN.FTH': b'\\ tag: test\n.( It runs) cr\n'}))])
    broken = {
        # It can not be made writable
        'locked': [': (efi-flash) -1 throw ;'],
        # Nobody answers the calls that would read it
        'silent': ['hex 20000 alloc-mem ffff + ffff invert and value buf',
                   ': (efi-flash) buf fe04 0 20000 10000 true ;', 'decimal'],
    }
    for name, lines in broken.items():
        for wanted in False, True:
            with t.boot(t.disk(kind, disk)) as c:
                for line in lines:
                    out = c.command(line)
                    assert not BAD.search(out), out
                c.command('setenv secure-boot? %s' %
                          ('true' if wanted else 'false'))
                for file in 'PLAIN.EFI', 'PLAIN.FTH':
                    out = c.command('boot disk:1,\\' + file)
                    equal('It runs' in out, not wanted,
                          '%s, %s: %s' % (name, file, out))
                    if wanted and file == 'PLAIN.EFI':
                        assert 'could not be read' in out, out
                if 'defined' not in c.command("' setup drop"):
                    begin = len(c.log)
                    c.proc.stdin.write(b'setup\r')
                    c.wait(re.compile(rb'Quit: $'), 40, begin)
                    out = c.text(begin)
                    equal(out.count('Can not be read'), 4, 'lists: ' + out)
                    equal('No keys, nothing can start' in out, wanted, out)
                    assert not re.search(r'\d\. (Install|Remove all)', out), out
                    begin = len(c.log)
                    c.proc.stdin.write(b'q')
                    c.wait(PROMPT, 30, begin)
                equal(number(c, '(secure-clear)'), 0, 'keys removed')
                equal(number(c, 'depth'), 0, 'depth')


GUID_OPENBIOS = '97e640aa-d376-45b5-aa07-13ca217f86ff'


@case('secure-copy', 'efi', params=first_disk)
def test_secure_copy(t, kind):
    """The switch for Secure Boot has a copy next to the keys, for a start
    where the settings can not be read."""
    if t.machine.target != 'amd64':
        raise Skip('the test programs are for x86_64')
    writer = image.efi_variables_app([('SecureBootWanted', b'\0')],
                                     GUID_OPENBIOS, 3, status=True)
    disk = image.gpt([(image.ESP, image.fat16({'WRITER.EFI': writer}))])
    with t.boot(t.disk(kind, disk)) as c:
        c.command('0 value lost')
        c.command(': (nvram-lost?) lost ;')
        c.command(': look (secure-state) clear ;')

        def restored(wanted, why):
            c.command('setenv secure-boot? false')
            c.command('true to lost look (secure-restore)')
            equal(number(c, 'secure-boot? 1 and'), wanted, why)
            c.command('false to lost')
        restored(0, 'never switched on')
        c.command('setenv secure-boot? true')
        c.command('look')
        restored(1, 'switched on')
        restored(1, 'a wrong setting changes nothing')
        c.command('setenv secure-boot? false')
        out = c.command('boot disk:1,\\WRITER.EFI')
        found = re.search(r'returned status (\w+)', out)
        assert found and int(found.group(1), 16) & 0xffff == 8, out
        restored(0, 'switched off before the program started')
        c.command('setenv secure-boot? true')
        c.command('look')
        c.command('setenv secure-boot? false')
        c.command('look')
        restored(0, 'switched off')
        c.command('setenv secure-boot? true')
        c.command('look setenv secure-boot? false')
        c.command('(secure-restore)')
        equal(number(c, 'secure-boot? 1 and'), 0, 'the settings are fine')
        equal(number(c, 'depth'), 0, 'depth')


@case('uefi-tpm', 'efi', params=first_disk)
def test_uefi_tpm(t, kind):
    """What is started is measured into a TPM, after the firmware has given
    up its rights. The TPM is not real, but prints what it is told."""
    if t.machine.target != 'amd64':
        raise Skip('no driver')
    app = image.efi_app('x86_64', 'Hello from UEFI\r\n')
    # Not where it would be started before the TPM is there
    esp = image.fat16({'EFI/TEST/APP.EFI': app})
    disk = image.gpt([(image.ESP, esp)])

    data = {
        'maker': tpm_answer(b'\1' + struct.pack('>IIII', 6, 1, 0x105,
                                                0x54455354)),
        'banks': tpm_answer(b'\0' + struct.pack('>II', 5, 3) +
                            b'\0\x04\3\0\0\0' + b'\0\x0b\3\xff\xff\xff' +
                            b'\0\x0c\3\xff\xff\xff'),
        'done': tpm_answer(b'\0\0\0\0' + b'\0\0\1\0\0', 0x8002),
    }
    lines = ['hex']
    for name, value in data.items():
        lines.append('create %s-data' % name)
        lines += [' '.join('%x c,' % b for b in value[i:i + 16])
                  for i in range(0, len(value), 16)]
        lines.append(': %s %s-data %x ;' % (name, name, len(value)))
    lines += [
        ': hex. ( addr n -- ) base @ >r hex '
        'bounds ?do i c@ 0 <# # # #> type loop r> base ! ;',
        ': extend ( cmd len -- ) cr ." PCR" swap a + over a - hex. drop ;',
        ': run ( cmd len -- addr n ) over 9 + c@ 82 = if extend done exit then '
        'drop d + c@ 5 = if banks else maker then ;',
        ': (tpm-command) ( cmd n answer max -- n ) drop >r run '
        'tuck r> swap move ;',
        ': (tpm-log) 0 0 ;',
        ': (tpm-log!) 2drop ;',
        ': (tpm-lock) cr ." LOCKED" ;',
        'decimal']

    # The signature of a program does not cover the checksum and its own place
    pe = 64 + 24
    signed = app[:pe + 64] + app[pe + 68:pe + 144] + app[pe + 152:]

    def extended(pcr, what):
        return (pcr, hashlib.sha256(what).hexdigest(),
                hashlib.sha384(what).hexdigest())

    def variable(name, data, group=image.GLOBAL):
        return extended(7, uuid.UUID(group).bytes_le +
                        struct.pack('<QQ', len(name), len(data)) +
                        name.encode('utf-16le') + data)
    wanted = ([variable('SecureBoot', b'\0'), variable('PK', b''),
               variable('KEK', b''),
               variable('db', b'', image.SECURITY),
               variable('dbx', b'', image.SECURITY),
               extended(4, b'Calling EFI Application from Boot Option')] +
              [extended(i, bytes(4)) for i in range(8)] +
              [extended(4, signed)])

    with t.boot(t.disk(kind, disk)) as c:
        for line in lines:
            out = c.command(line)
            assert 'undefined' not in out, out
        out = c.command('boot disk:1,\\EFI\\TEST\\APP.EFI')
        assert 'Hello from UEFI' in out, out
        assert out.index('LOCKED') < out.index('Hello'), out
        found = [(int(pcr, 16), a, b) for pcr, a, b in
                 re.findall(r'pcr(\w{8})00000009400000090000000000'
                            r'00000002000b(\w{64})000c(\w{96})', out.lower())]
        equal(found, wanted, 'measurements')


@case('menu-uefi', 'efi', params=first_disk)
def test_menu_uefi(t, kind):
    """The boot menu names a system after its boot loader if the partition
    has no label, and leaves out the partition it is installed on."""
    esp = image.fat16({'EFI/UBUNTU/GRUB.CFG': b'x'}, label='NO NAME')
    root = image.ext2('rootfs')
    disks = [image.gpt([(image.ESP, esp), (image.BASIC, root)]),
             image.gpt([(image.BASIC, root)])]
    for disk, wanted, unwanted in ((disks[0], 'Ubuntu', 'rootfs'),
                                   (disks[1], 'rootfs', 'Ubuntu')):
        with t.boot(t.disk(kind, disk)) as c:
            start = len(c.log)
            c.key('boot-menu\r', 'Select [1-', 40)
            out = c.text(start)
            assert wanted in out, out
            assert unwanted not in out and 'NO NAME' not in out, out


@case('start-os', 'efi', params=lambda m: ['wait', 'enter', 'O', 'C', 'F4'])
def test_start_os(t, key):
    """The machine starts the system on the disk by itself, unless O is
    pressed for the prompt, or C or F4 for the boot menu."""
    arch, name = (('x86_64', 'BOOTX64') if t.machine.target == 'amd64' else
                  ('aarch64', 'BOOTAA64'))
    app = image.efi_app(arch, 'Hello from UEFI\r\n')
    esp = image.fat16({'EFI/BOOT/%s.EFI' % name: app}, label='FIRST')
    disk = t.disk(first_disk(t.machine)[0], image.gpt([(image.ESP, esp)]))
    keys = {'wait': '', 'enter': '\r', 'O': 'O', 'C': 'C', 'F4': '\x1b[14~'}
    with t.boot(disk, prompt=False) as c:
        c.wait(re.compile(rb'Starting FIRST.*system\.'), t.options.timeout)
        start = len(c.log)
        c.proc.stdin.write(keys[key].encode('latin-1'))
        if key in ('C', 'F4'):
            c.wait(re.compile(rb'Select \[1-3 \]'), 20, start)
        else:
            c.wait(PROMPT, 20, start)
        equal('Hello from UEFI' in c.text(start), key in ('wait', 'enter'),
              'the system has started')


@case('start-os-hint', 'efi')
def test_start_os_hint(t):
    """The line about the keys disappears when it is too late for them."""
    if 'virt' in t.machine.name:
        raise Skip('no screen')
    esp = image.fat16({'EFI/BOOT/BOOTX64.EFI': b'x'}, label='FIRST')
    path = os.path.join(t.dir, 'mon')
    args = t.disk(first_disk(t.machine)[0], image.gpt([(image.ESP, esp)]))
    args += ['-monitor', 'unix:%s,server=on,wait=off' % path]
    with t.boot(args) as c, socket.socket(socket.AF_UNIX) as monitor:
        monitor.connect(path)

        def lines():
            """Is there text in the two lines at the bottom?"""
            width, height, pixels = screendump(monitor, t.path('screen'))
            row = width * 3
            # At this size, the lines are 16 pixels high. The last one ends
            # 8 pixels above the edge, and the other one 30.
            return [any(pixels[row * y:row * (y + 1)] !=
                        pixels[row * y:row * y + 3] * width
                        for y in range(height - end - 16, height - end))
                    for end in (8, 30)]

        c.command('" 4000" " auto-boot-timeout" $setenv')
        # The file is not a program. Without an answer to the question that
        # follows, the screen stays as it is.
        c.send('" screen" output start-os " ttya" output')
        end = time.monotonic() + 30
        seen = []
        while time.monotonic() < end and seen[-1:] != [[False, True]]:
            now = lines()
            if [now] != seen[-1:]:
                seen.append(now)
        assert [True, True] in seen, seen
        equal(seen[-1], [False, True], 'text at the end')


@case('start-os-pointer', 'efi', params=lambda m: ['touchscreen'])
def test_start_os_pointer(t, kind):
    """A tap on the screen opens the boot menu, and another two on
    "OpenBIOS" leave it. The menu must not see the first one."""
    if 'virt' in t.machine.name:
        raise Skip('no screen')
    esp = image.fat16({'EFI/BOOT/BOOTX64.EFI': b'x'}, label='FIRST')
    with t.boot(t.disk(first_disk(t.machine)[0],
                       image.gpt([(image.ESP, esp)]))) as c:
        for line in ('hex 0 value step',
                     # down, still down, up, then two taps
                     ': event ( ms -- x y buttons true | false ) ms '
                     'step 1+ to step step 9 < if 7fff 7fff '
                     'step 3 < step 5 = or step 7 = or 1 and true '
                     'else false then ;',
                     '" /" find-device',
                     'new-device " pointer" device-name',
                     ': open true ; : close ; : get-touch event ;',
                     'finish-device device-end',
                     '" /aliases" find-device',
                     '" /pointer" encode-string " touchscreen" property',
                     'device-end'):
            out = c.command(line)
            assert not BAD.search(out), out
        c.command('" screen" output start-os " ttya" output')
        equal(number(c, 'step'), 7, 'events until the last tap')


def pointers(machine):
    return ['mouse', 'touchpad', 'touchscreen']


@case('menu-pointer', 'efi', params=lambda m: pointers(m) + ['folded'])
def test_menu_pointer(t, kind):
    """Two clicks on "OpenBIOS" in the boot menu go to the prompt. The
    pointing device and the battery are not real: the device plays back a
    list of events. The touchpad of a laptop that is folded to a tablet does
    nothing."""
    if 'virt' in t.machine.name:
        raise Skip('no screen')
    folded = kind == 'folded'
    if folded:
        kind = 'touchpad'
    esp = image.fat16({'EFI/BOOT/BOOTX64.EFI': b'x'}, label='FIRST')
    # The screen has 800 x 600 pixels. There are three tiles, at half of
    # its height, and the second one is in the middle. The pointer starts in
    # the middle of the lower half.
    if kind == 'touchscreen':
        method, first, others = 'get-touch', '7fff 7fff', '7fff 7fff'
    else:
        method, first, others = 'get-event', '0 -96', '0 0'
    with t.boot(t.disk(first_disk(t.machine)[0],
                       image.gpt([(image.ESP, esp)]))) as c:
        for line in ('hex 0 value step 0 value charges',
                     ': position step 1 = if %s else %s then ;' %
                     (first, others),
                     # The button is down in the third and fifth event
                     ': event ( ms -- x y buttons true | false ) ms '
                     'step 1+ to step step 7 < if position step 3 = '
                     'step 5 = or 1 and true else false then ;',
                     '" /" find-device',
                     'new-device " pointer" device-name',
                     ': open true ; : close ; : %s event ;' % method,
                     'finish-device',
                     'new-device " battery" device-name',
                     ': open true ; : close ;',
                     ': get-charge charges 1+ to charges d# 57 4 true ;',
                     'finish-device',
                     'new-device " sensor" device-name',
                     ': open true ; : close ; : switches %d ;' %
                     (3 if folded else 1),
                     'finish-device device-end',
                     '" /aliases" find-device',
                     '" /sensor" encode-string " keyboard-light" property',
                     '" /pointer" encode-string " %s" property' % kind,
                     '" /battery" encode-string " battery" property',
                     'device-end'):
            out = c.command(line)
            assert not BAD.search(out), out
        if folded:
            start = len(c.log)
            c.send('" screen" output boot-menu " ttya" output')
            time.sleep(4)
            c.proc.stdin.write(b'\x1b')
            c.wait(PROMPT, 10, start)
            assert number(c, 'step') > 7, 'the events were not read'
            return
        c.command('" screen" output boot-menu " ttya" output')
        equal(number(c, 'step'), 5, 'events until the second click')
        assert number(c, 'charges') > 0, 'the battery was not asked'


@case('usb-keys', 'usb', params=usb_controllers)
def test_usb_keys(t, kind):
    """What is typed on a USB keyboard arrives."""
    name = {'xhci': 'qemu-xhci', 'ohci': 'pci-ohci',
            'uhci': 'piix3-usb-uhci'}[kind]
    path = os.path.join(t.dir, 'mon')
    with t.boot(['-device', name + ',id=x', '-device', 'usb-kbd,bus=x.0',
                 '-monitor', 'unix:%s,server=on,wait=off' % path]) as c, \
            socket.socket(socket.AF_UNIX) as monitor:
        monitor.connect(path)
        nodes = re.findall(r'(/\S*usb\S*/keyboard\S*)',
                           c.command('show-devs', 60))
        assert nodes, 'no keyboard'
        # A Mac has a keyboard of its own
        c.command('" %s" open-dev value kb' % nodes[-1])
        assert number(c, 'kb'), 'the keyboard does not open'
        c.command('create k 0 c,')
        c.command(': typed ( ms -- char ) get-msecs + begin '
                  'k 1 " read" kb $call-method 1 = if drop k c@ exit then '
                  'dup get-msecs - 0< until drop 0 ;')
        for key in 'ab':
            monitor.sendall(b'sendkey %s\n' % key.encode())
            equal(number(c, 'd# 2000 typed'), ord(key), 'key')


def held_keys(c, qmp, node):
    """get-key-map tells what is held down, and nothing that is typed is
    lost. The keys are numbered like on USB, the first one of a byte is its
    top bit."""
    c.command('" %s" open-dev value kb' % node)
    assert number(c, 'kb'), 'the keyboard does not open'
    c.command('create k 0 c, create want 20 allot')
    c.command(': key-map ( -- addr ) " get-key-map" kb $call-method ;')
    # Is this the whole map?
    c.command(': wait-map ( ms -- ok? ) get-msecs + begin '
              'key-map want 20 comp 0= if drop true exit then '
              'dup get-msecs - 0< until drop false ;')
    c.command(': typed ( ms -- char ) get-msecs + begin '
              'k 1 " read" kb $call-method 1 = if drop k c@ exit then '
              'dup get-msecs - 0< until drop 0 ;')

    def expect(what, *keys):
        c.command('want 20 erase ' + ' '.join(
            '%x want %x + dup c@ rot or swap c!' % (0x80 >> (key & 7), key >> 3)
            for key in keys))
        equal(number(c, 'd# 3000 wait-map negate'), 1, what)

    replies = qmp.makefile()

    def qmp_command(name, **arguments):
        qmp.sendall(json.dumps({'execute': name,
                                'arguments': arguments}).encode() + b'\n')
        while True:
            reply = json.loads(replies.readline())
            if 'return' in reply or 'error' in reply:
                assert 'return' in reply, reply
                return

    def press(keys, down=True):
        for key in keys.split('-'):
            qmp_command('input-send-event', events=[
                {'type': 'key', 'data': {
                    'down': down, 'key': {'type': 'qcode', 'data': key}}}])

    qmp_command('qmp_capabilities')
    expect('no key')
    for keys, codes in (('c', (0x06,)),
                        ('shift-x', (0xe1, 0x1b)),
                        ('alt-ctrl-f1', (0xe2, 0xe0, 0x3a)),
                        ('spc', (0x2c,))):
        press(keys)
        expect(keys, *codes)
        # Somebody else opens it, and one of the two is closed
        c.command('" %s" open-dev kb close-dev to kb' % node)
        expect(keys + ' after open', *codes)
        c.command('" %s" open-dev close-dev' % node)
        expect(keys + ' after close', *codes)
        press(keys, False)
        expect(keys + ' released')
    # The first answer is right even if nobody has asked for a while
    c.command('want 20 erase d# 1500 ms')
    press('c')
    c.command('d# 1500 ms')
    press('c', False)
    c.command('d# 100 ms key-map drop')
    press('c')
    c.command('d# 1500 ms')
    press('c', False)
    c.command('d# 100 ms')
    equal(number(c, 'key-map want 20 comp'), 0, 'first answer')
    # What the last rounds have typed
    while number(c, 'd# 100 typed'):
        pass
    for keys in ('q', 'shift-w'):
        press(keys)
        press(keys, False)
    c.command('d# 500 ms key-map drop')
    equal(number(c, 'd# 1000 typed'), ord('q'), 'first key')
    equal(number(c, 'd# 1000 typed'), ord('W'), 'second key')
    expect('no key at the end')


@case('usb-held-keys', 'usb', params=usb_controllers)
def test_usb_held_keys(t, kind):
    """What keys of a USB keyboard are held down."""
    name = {'xhci': 'qemu-xhci', 'ohci': 'pci-ohci',
            'uhci': 'piix3-usb-uhci'}[kind]
    path = os.path.join(t.dir, 'qmp')
    with t.boot(['-device', name + ',id=x', '-device', 'usb-kbd,bus=x.0',
                 '-qmp', 'unix:%s,server=on,wait=off' % path]) as c, \
            socket.socket(socket.AF_UNIX) as qmp:
        qmp.connect(path)
        nodes = re.findall(r'(/\S*usb\S*/keyboard\S*)',
                           c.command('show-devs', 60))
        assert nodes, 'no keyboard'
        held_keys(c, qmp, nodes[-1])


@case('mac-held-keys', 'mac')
def test_mac_held_keys(t):
    """What keys of the keyboard of a Mac are held down."""
    path = os.path.join(t.dir, 'qmp')
    with t.boot(['-qmp', 'unix:%s,server=on,wait=off' % path]) as c, \
            socket.socket(socket.AF_UNIX) as qmp:
        qmp.connect(path)
        nodes = re.findall(r'(/\S*/keyboard\S*)', c.command('show-devs', 60))
        # The keys of the G5 go to the USB keyboard, it has both
        usb = [node for node in nodes if 'usb' in node]
        held_keys(c, qmp, (usb or nodes)[0])


@case('mouse-wheel', 'usb', params=lambda m: ['usb'] + (
    ['ps2'] if m.target in ('x86', 'amd64') else []))
def test_mouse_wheel(t, kind):
    """The wheel of a mouse."""
    path = os.path.join(t.dir, 'mon')
    args = ['-device', 'qemu-xhci,id=x', '-device', 'usb-mouse,bus=x.0']
    with t.boot((args if kind == 'usb' else []) + [
            '-monitor', 'unix:%s,server=on,wait=off' % path]) as c, \
            socket.socket(socket.AF_UNIX) as monitor:
        monitor.connect(path)
        where = 'usb' if kind == 'usb' else '8042'
        nodes = re.findall(r'(/\S*%s\S*/mouse\S*)' % where, c.command('show-devs', 60))
        assert nodes, 'no mouse'
        c.command('" %s" open-dev value m' % nodes[0])
        c.command(': events ( ms -- ) get-msecs + begin '
                  '1 " get-event" m $call-method if 3drop then '
                  'dup get-msecs - 0< until drop ;')
        c.command(': scrolled " get-scroll" m $call-method ;')
        number(c, 'd# 100 events scrolled')
        monitor.sendall(b'mouse_move 0 0 1\nmouse_move 0 0 1\n')
        up = number(c, 'd# 500 events scrolled negate')
        equal(up, 96, 'two steps away from the user')
        equal(number(c, 'scrolled'), 0, 'the second time')
        monitor.sendall(b'mouse_move 0 0 -1\n')
        equal(number(c, 'd# 500 events scrolled'), 48, 'one step back')


def touchpad(*reports):
    """Forth code for the parent of a touchpad with HID over I2C. Each report
    is ((x, y) or None for the first finger, and for the second)."""
    finger = ('0922a102 0942150025017501950181 02 95078103 0501'
              '093026ff037510950181020931810 2050dc0').replace(' ', '')
    descr = bytes.fromhex('050d0905a1018501' + finger * 2 +
                          '050909012501750195018102 95078103c0')
    head = struct.pack('<13HI', 30, 0x100, len(descr), 2, 3, 14, 4, 0, 5, 6,
                       0x1234, 0x5678, 1, 0)
    data = b''
    for fingers in reports:
        data += struct.pack('<HB', 14, 1)
        for finger in fingers:
            data += struct.pack('<BHH', finger is not None, *(finger or (0, 0)))
        data += b'\0'
    lines = []
    for name, value in (('head', head), ('descr', descr), ('reports', data)):
        lines.append('create %s-data' % name)
        lines += [' '.join('%x c,' % b for b in value[i:i + 16])
                  for i in range(0, len(value), 16)]
    return lines + [
        '0 value step 0 value limit',
        ': answer ( raddr rlen reg -- ) case 1 of head-data endof '
        '2 of descr-data endof >r 0 r> endcase '
        '?dup if -rot move else 2drop then ;',
        ': next ( raddr rlen -- ) 2dup erase step limit < if '
        'drop step e * reports-data + swap e move step 1+ to step '
        'else 2drop then ;']


@case('touchpad-scroll', 'sound')
def test_touchpad_scroll(t):
    """Two fingers on a touchpad scroll and do not move the pointer. Lifting
    them is not a click, a short touch with one finger is. The touchpad is
    not real."""
    if t.machine.target != 'amd64':
        raise Skip('no driver')
    a, b = (500, 500), (700, 500)
    reports = [(a, None), (a, b), ((500, 397), (700, 397)),
               ((700, 397), None), (None, None), (a, None), (None, None)]
    with t.boot() as c:
        c.command('hex')
        for line in touchpad(*reports) + [
                '" /" find-device new-device " bus" device-name',
                '1 encode-int " #address-cells" property',
                '0 encode-int " #size-cells" property',
                ': open true ; : close ;',
                ': i2c-transfer ( waddr wlen raddr rlen target -- ok? ) drop '
                '2 pick 0= if next 2drop true exit then '
                '3 pick c@ answer 2drop true ;',
                'new-device 15 encode-int " reg" property',
                '1 encode-int " hid-descr-addr" property',
                '" i2c-hid" eval-fcode-module finish-device finish-device '
                'device-end',
                '" /bus" open-dev value bus',
                '" touchpad" open-dev value pad']:
            out = c.command(line)
            assert not BAD.search(out), out
        event = '1 " get-event" pad $call-method if 1 else 0 0 0 0 then '
        c.command(': event %s ;' % event)
        c.command('0 value moves 0 value clicks')
        c.command(': play ( n -- ) to limit d# 20 0 do event drop '
                  '1 and clicks + to clicks or if moves 1+ to moves then '
                  'loop ;')
        c.command('5 play')
        equal(number(c, 'step'), 5, 'reports')
        equal(number(c, 'moves'), 0, 'movements')
        equal(number(c, 'clicks'), 0, 'clicks')
        equal(number(c, '" get-scroll" pad $call-method'), 64, 'scrolled')
        c.command('7 play')
        equal(number(c, 'clicks'), 1, 'clicks with one finger')


@case('menu-turned', 'sound', params=lambda m: ('small', 'large'))
def test_menu_turned(t, size):
    """The boot menu follows a laptop that is held like a sheet of paper, and
    a finger still hits what is below it. The sensor, the chip that turns the
    picture and the touch screen are not real. With many pixels, the menu is
    twice as large."""
    if t.machine.name.split('-')[0] not in ('amd64', 'x86'):
        raise Skip('needs a PC')
    width, height = (1600, 1200) if size == 'large' else (800, 600)
    path = os.path.join(t.dir, 'mon')
    with t.boot(['-monitor', 'unix:%s,server=on,wait=off' % path]) as c, \
            socket.socket(socket.AF_UNIX) as monitor:
        monitor.connect(path)
        # In portrait, there are two tiles next to the middle. The finger is
        # on the arrow below the first one. The touch screen has not been turned: what is x
        # there is y here.
        for line in ('hex 0 value step 0 value turned 0 value back',
                     '0 value w 0 value v 0 value corner',
                     ': vbe! ( n reg -- ) 1ce iow! 1cf iow! ;',
                     ': size 0 4 vbe! d# %d 1 vbe! d# %d 2 vbe! 41 4 vbe! '
                     'frame-buffer-adr d# %d d# %d line-bytes screen-width / '
                     'd# %d * (picture!) ;' %
                     (width, height, width, height * 2 // 3, width),
                     '" /" find-device',
                     'new-device " screen" device-name',
                     ': open true ; : close ;',
                     ': portrait ( direction -- ) to turned '
                     'frame-buffer-adr d# %d d# %d line-bytes true ;' %
                     (height * 3 // 4, height),
                     ': landscape drop 1 back + to back ;',
                     'finish-device',
                     'new-device " sensor" device-name',
                     ': open true ; : close ; : switches 3 ;',
                     ': gravity -4000 0 0 true ;',
                     'finish-device',
                     'new-device " touch" device-name',
                     ': open true ; : close ;',
                     ': get-touch ( ms -- x y buttons true | false ) ms '
                     'step 1+ to step step 4 < if false exit then '
                     'step 4 = if screen-width to w frame-buffer-adr '
                     'line-bytes screen-height 1- * + c@ to corner then '
                     'a3d7 a346 step 5 = 1 and true ;',
                     'finish-device device-end',
                     '" /aliases" find-device',
                     '" /screen" encode-string " screen-rotation" property',
                     '" /sensor" encode-string " keyboard-light" property',
                     '" /touch" encode-string " touchscreen" property',
                     'device-end'):
            out = c.command(line)
            assert not BAD.search(out), out
        c.command('" screen" output size boot-menu screen-width to v '
                  '" ttya" output')
        equal(number(c, 'turned'), 3, 'direction')
        equal(number(c, 'w'), height * 3 // 4, 'width in the menu')
        equal(number(c, 'corner'), 16, 'colour in the corner')
        equal(number(c, 'v'), width, 'width afterwards')
        assert number(c, 'back') > 0, 'the picture was not turned back'


@case('wifi-crypto', 'wifi')
def test_wifi_crypto(t):
    """The cryptography for wireless networks, with examples from the
    standards."""
    def s(data):
        return '" "(%s)"' % (data if isinstance(data, str) else
                             data.encode().hex())

    key = '2b7e151628aed2a6abf7158809cf4f3c'
    text = '6bc1bee22e409f96e93d7e117393172aae2d8a57'
    ccm = 'c0c1c2c3c4c5c6c7c8c9cacbcccdcecf'
    nonce = '00000003020100a0a1a2a3a4a5'
    plain = bytes(range(8, 31)).hex()
    cipher = '588c979a61c663d2f066d0c2c0f989806d5f6b61dac38417e8d12cfdf926e0'
    rand = ('992465fd3daa3c60aa6565b7f62a2a7f2e12dd12f198faf4fbed89d7'
            'ff1ace949507a90f777a044d6a0830b91ea3d5dd70bece44e1acffb8'
            '6983b5e1bf9fb322')
    commit = ('2e2c0f0db52440ad146d967114ce005ce1eab0aa2c2e5c2871b774f6'
              'c2575c65d5ad9e00829707aa36ba8b859738fc961d08243505f47c03'
              '5376d7ac4bc8d7b95083bf43827d0fc31ed778dd3671fd21a46d1091'
              'd64b6f9a1e1272621325dbe1')
    peer = ('591b96f3397fb945100848e7b550543b6720d88337ee93fc49fd6df7'
            'e08b5223e71b9bb048d3873f20556953a96c91536fd8ee6ca9b4a68a'
            '148b056a909be03e83ae208f60f8ef5537858074db06687032399862'
            '999b511e0a1552a5fea317c2')
    element = ('b6e38c98750c684b5d17c3d8c9a4100b39931279187ca6cced5f37ef'
               '46ddfa975687e972e50f73e3898861e7edad21bea7d5f622df88243b'
               'b804920ae8e647fa')
    tests = [
        # IEEE 802.11, J.4
        (32, '%s %s out (wifi-psk)' % (s(b'password'.hex()),
                                       s(b'IEEE'.hex())),
         'f42c6fc52df0ebef9ebb4b90b38a5f902e83fe1b135a70e23aed762e9710a12e'),
        # RFC 2202 and RFC 4231, test case 2
        (20, '%s %s out false (hmac)' % (
            s(b'Jefe'.hex()), s(b'what do ya want for nothing?'.hex())),
         'effcdf6ae5eb2fa2d27416d5f184df9c259a7c79'),
        (32, '%s %s out true (hmac)' % (
            s(b'Jefe'.hex()), s(b'what do ya want for nothing?'.hex())),
         '5bdcc146bf60754e6a042426089575c75a003f089d2739839dec58b964ec3843'),
        # IEEE 802.11, J.3.2, test case 2
        (24, '%s " prefix" %s out d# 24 false (wifi-prf)' % (
            s(b'Jefe'.hex()), s(b'what do ya want for nothing?'.hex())),
         '51f4de5b33f249adf81aeb713a3c20f4fe631446fabdfa58'),
        # RFC 4493, examples 2 and 3 in one length each
        (16, '%s drop %s out (aes-cmac)' % (s(key), s(text[:32])),
         '070a16b46b4d4144f79bdd9dd04a287c'),
        # RFC 3394, 4.1
        (16, '%s drop %s out (aes-unwrap) 0= abort" unwrap"' % (
            s(bytes(range(16)).hex()),
            s('1fa68b0a8112b447aef34bd8fb5a7b829d3e862371d2cfe5')),
         '00112233445566778899aabbccddeeff'),
        # RFC 3610, packet vector 1
        (31, '%s out swap move %s drop %s drop %s out d# 23 (ccm-encrypt)' % (
            s(plain), s(ccm), s(nonce), s(bytes(range(8)).hex())), cipher),
        (23, '%s out swap move %s drop %s drop %s out d# 31 (ccm-decrypt) '
         '0= abort" ccm"' % (s(cipher), s(ccm), s(nonce),
                             s(bytes(range(8)).hex())), plain),
        # IEEE 802.11-2020, J.10: our message, and the key from the other
        (96, '%s %s drop %s drop (sae-start-password) 0= abort" start"\n'
         '%s drop out (sae-commit) 0= abort" commit"' % (
             s(b'mekmitasdigoat'.hex()), s('4d3f2fffe387'), s('a5d8aa958e3c'),
             s(rand)), commit),
        (32, '%s drop out (sae-shared) 0= abort" shared"' % s(peer),
         '4e4dfab1a2dd8ac1a91790f953faaa452ae5c6873ab75b63605ba663'
         'f8a7fe59'),
        # The element for WPA3 that is stored, in place of the password
        (64, '%s %s out (sae-element)' % (
            s(b'mekmitasdigoatpsk4internet'.hex()), s(b'byteme'.hex())),
         element),
    ]
    with t.boot() as c:
        c.command('hex create out 100 allot')
        for size, line, want in tests:
            c.command('out 100 erase')
            for part in line.split('\n'):
                answer = c.command(part)
                assert not BAD.search(answer), answer
            answer = c.command('out d# %d bounds ?do i c@ 100 or u. loop' %
                               size)
            got = ''.join(re.findall(r'\b1([0-9A-Fa-f]{2})\b', answer))
            equal(got.lower(), want, line)
        answer = c.command('out 7 + dup c@ 1 xor swap c! %s drop %s drop %s '
                           'out d# 31 (ccm-decrypt) .' %
                           (s(ccm), s(nonce), s(bytes(range(8)).hex())))
        assert ' 0  ok' in answer, 'damaged data: ' + answer


def boot_wifi(t, ap):
    """A machine with a wireless card for the access point AP."""
    bus = ',bus=' + t.machine.pci_bus if t.machine.pci_bus else ''
    # The processor has to have random numbers for WPA3
    c = t.boot(['-cpu', 'max', '-netdev', ap.netdev('air'), '-device',
                t.machine.nics[0] + ',netdev=air' + bus])
    node = re.search(r'net +(/\S+)', c.command('devalias')).group(1)
    c.command('devalias air ' + node)
    load_fcode(t, c, 'wifi-radio', 'wireless')
    c.command('devalias wifi /wireless')
    return c


def choose_wifi(c, name, password):
    """Use set-wifi-network like a user. Returns what it printed at the end."""
    start = len(c.log)
    c.send('set-wifi-network')
    menu = c.wait(re.compile(rb'for none\): $'), 20, start).string.decode()
    choice = re.search(r'(\d+) +%s ' % re.escape(name), menu).group(1)
    if password is None:
        start = len(c.log)
        c.send(choice)
        c.wait(PROMPT, 20, start)
        return menu + c.text(start)
    c.send(choice)
    c.wait(re.compile(rb'Password: $'), 10, start)
    start = len(c.log)
    c.send(password)
    c.wait(re.compile(rb'(Connected|Wi-Fi: ).*\n'), 20, start)
    if 'Wi-Fi: ' in c.text(start):
        c.wait(re.compile(rb'for none\): $'), 10, start)
        c.send('')
    c.wait(PROMPT, 10, start)
    return menu + c.text(start)


SSID, PASSWORD = 'Test network', 'correct horse'
PING = 'ping wifi:10.0.0.1,10.0.0.2'


@case('wifi-wpa2', 'wifi')
def test_wifi_wpa2(t):
    """Choose a network, connect with WPA2, and exchange data."""
    net = wifiap.Network(SSID, b'\2\0\0\0\1\1', password=PASSWORD)
    far = wifiap.Network(SSID, b'\2\0\0\0\1\2', 11, 80, PASSWORD)
    old = wifiap.Network('Old', b'\2\0\0\0\1\3', 1, 40, PASSWORD, group=2)
    secret = wifiap.Network('Hidden', b'\2\0\0\0\1\4', hidden=True)
    with wifiap.AccessPoint([far, old, net, secret]) as ap:
        with boot_wifi(t, ap) as c:
            # The banner asks a card that has not told its address yet
            equal(prop(c, '/wireless', 'local-mac-address'), None, 'address')
            out = c.command('" /wireless" find-dev drop (net-address) . '
                            '(.bn-mac)')
            assert '-1 02:02:02:02:02:02' in out, out
            equal(prop(c, '/wireless', 'local-mac-address'), b'\2' * 6,
                  'address')
            out = choose_wifi(c, SSID, 'wrong horse')
            assert 'does not accept the password' in out, out
            equal(len(re.findall(SSID, out.split('for none')[0])), 1,
                  'lines for one network')
            assert re.search(r'Test network +-50 dBm +channel +6 +WPA2', out)
            assert re.search(r'Old .*not supported', out), out
            assert 'Hidden' not in out, out
            assert 'wrong MIC' in ap.errors, ap.errors
            ap.errors.clear()
            out = choose_wifi(c, SSID, PASSWORD)
            assert 'Connected' in out, out
            assert PASSWORD not in c.text(), 'the password is on the screen'
            assert net.pmk.hex() not in c.command('printenv wifi-key').lower()
            assert 'is alive' in c.command(PING), c.text()
            equal(ap.pings, 1, 'pings')
            equal(ap.errors, [], 'errors of the access point')
            equal(far.state, 'none', 'the other access point')

            c.command('0 value w " wifi" open-dev to w '
                      'create in 600 allot '
                      ': get in 600 " read" w $call-method ; '
                      ': settle d# 200 0 do get drop 1 ms loop ;')
            c.command(': none? true d# 300 0 do get 0> if drop false leave '
                      'then 1 ms loop ;')
            c.command(': frame 0 d# 2000 0 do get dup 0> if nip leave then '
                      'drop 1 ms loop ;')
            c.command('settle')
            # Broadcasts, before and after the key for groups has changed
            for text in (b'first', b'second'):
                with ap.lock:
                    ap.send_data(net, wifiap.BROADCAST, wifiap.HOST_MAC,
                                 0x1234, text * 10)
                out = c.command('hex frame in over bounds ?do i c@ 100 or u. '
                                'loop')
                got = bytes.fromhex(''.join(
                    re.findall(r'\b1([0-9A-Fa-f]{2})\b', out)))
                equal(got, wifiap.BROADCAST + wifiap.HOST_MAC + b'\x12\x34' +
                      text * 10, 'broadcast')
                # The same frame again, as from somebody who recorded it
                ap.air(net, net.last_frame)
                assert '-1' in c.command('none? .d'), 'old frame accepted'
                net.rekeyed = False
                ap.rekey(net)
                c.command('settle')
                assert net.rekeyed, 'no answer to the new group key'
            # Not encrypted, and damaged
            header = net.last_frame[:1] + b'\2' + net.last_frame[2:24]
            ap.air(net, header + b'\xaa\xaa\3\0\0\0\x12\x34' + bytes(50))
            with ap.lock:
                ap.send_data(net, net.station, wifiap.HOST_MAC, 0x1234,
                             bytes(50))
            c.command('frame drop')
            with ap.lock:
                net.pn += 1
                good = ap.protect(net.last_frame[:1] + b'\2' +
                                  net.last_frame[2:24], net.ptk[32:48],
                                  net.pn, 0, b'\xaa\xaa\3\0\0\0\x12\x34' +
                                  bytes(50))
            bad = bytearray(good)
            bad[40] ^= 1
            ap.air(net, bytes(bad))
            assert '-1' in c.command('none? .d'), 'bad frame accepted'
            # The connection is made again when it is lost
            with ap.lock:
                ap.manage(net, 0xc0, b'\7\0')
                net.reset()
            c.command('d# 5000 0 do get drop 1 ms loop', 30)
            equal(net.state, 'connected', 'after the connection was lost')
            equal(ap.errors, [], 'errors of the access point')


@case('wifi-open', 'wifi')
def test_wifi_open(t):
    """A network without a password."""
    net = wifiap.Network(SSID, b'\2\0\0\0\1\1')
    with wifiap.AccessPoint([net]) as ap, boot_wifi(t, ap) as c:
        out = choose_wifi(c, SSID, None)
        assert 'Connected' in out, out
        assert 'is alive' in c.command(PING), c.text()
        equal(ap.errors, [], 'errors of the access point')


def reached(net, state):
    """The access point may still have to look at the last frame."""
    end = time.monotonic() + 3
    while net.state != state and time.monotonic() < end:
        time.sleep(0.02)
    equal(net.state, state, 'state')


def wpa3_variants(machine):
    return ['direct', 'loop', 'tokens', 'loop-tokens', 'mixed', 'mixed-loop']


@case('wifi-wpa3', 'wifi', params=wpa3_variants)
def test_wifi_wpa3(t, variant):
    """WPA3, with both ways to use the password, an access point that is
    busy, and one that has WPA2 as well."""
    net = wifiap.Network(SSID, b'\2\0\0\0\1\1', password=PASSWORD,
                         akms=(2, 8) if 'mixed' in variant else (8,),
                         direct='loop' not in variant,
                         tokens='tokens' in variant)
    with wifiap.AccessPoint([net]) as ap, boot_wifi(t, ap) as c:
        out = choose_wifi(c, SSID, 'wrong horse')
        assert 'does not accept the password' in out, out
        assert ap.errors, 'the wrong password was accepted'
        ap.errors.clear()
        out = choose_wifi(c, SSID, PASSWORD)
        assert 'Connected' in out, out
        end = time.monotonic() + 3
        while not net.connections and time.monotonic() < end:
            time.sleep(0.02)
        equal(net.connections, [8], 'methods')
        assert 'is alive' in c.command(PING), c.text()
        equal(ap.errors, [], 'errors of the access point')
        reached(net, 'none')

        # Only the first kind of WPA3 needs the password itself
        c.command('hex : has? ( str len -- ) wifi-key nip over - 1+ 0 ?do '
                  'over wifi-key drop i + 2 pick comp 0= if ." found" leave '
                  'then loop 2drop ;')
        out = c.command('" %s" has?' % PASSWORD)
        equal('found' in out, 'loop' in variant, 'password in the settings')

        c.command('0 value w " wifi" open-dev to w create in 600 allot '
                  ': settle d# 300 0 do in 600 " read" w $call-method drop '
                  '1 ms loop ;')
        reached(net, 'connected')
        # Is the station still there?
        with ap.lock:
            ap.protect_unicast(net, 0xd0, b'\x08\0\x34\x12')
        c.command('settle')
        equal(net.answers, [b'\x08\1\x34\x12'], 'answer')
        # Goodbyes from somebody else
        with ap.lock:
            ap.manage(net, 0xc0, b'\7\0')
            ap.manage(net, 0xc0, b'\7\0', wifiap.BROADCAST)
            key, net.igtk = net.igtk, bytes(16)
            ap.protect_broadcast(net, 0xc0, b'\7\0')
            net.igtk = key
        c.command('settle')
        assert 'is alive' in c.command(PING), c.text()
        ap.errors.clear()
        c.command('" wifi" open-dev to w settle')
        reached(net, 'connected')
        mark = net.sae
        # ... and from the access point: we connect again
        with ap.lock:
            ap.protect_broadcast(net, 0xc0, b'\7\0')
            net.reset()
        c.command('d# 4000 0 do in 600 " read" w $call-method drop 1 ms '
                  'loop', 30)
        reached(net, 'connected')
        assert net.sae is not mark, 'not a new connection'
        equal(ap.errors, [], 'errors of the access point')


@case('wifi-again', 'wifi')
def test_wifi_again(t):
    """An access point with WPA3 does not let a station in while it believes
    that it is still there, because it was switched off without a goodbye."""
    net = wifiap.Network(SSID, b'\2\0\0\0\1\1', password=PASSWORD,
                         akms=(2, 8), direct=False, strict=True)
    with wifiap.AccessPoint([net]) as ap, boot_wifi(t, ap) as c:
        net.held = True
        out = choose_wifi(c, SSID, PASSWORD)
        assert 'Connected' in out, out
        assert net.refused, 'the access point had nobody to ask for'
        net.refused = 0
        # We say goodbye, when we close it and when we connect once more
        assert 'is alive' in c.command(PING), c.text()
        c.command('0 value w " wifi" open-dev to w hex')
        c.command(': again (wifi-stored) if " connect" w $call-method . then ;')
        for _ in range(2):
            equal(c.command('again').split()[0], '0', 'connected again')
        equal(net.refused, 0, 'refused after a goodbye')
        # Another one before a system takes over
        assert net.held, 'not connected'
        c.command('" quiesce" " /wireless" find-package drop find-method drop '
                  'execute')
        reached(net, 'none')
        assert not net.held, 'no goodbye'
        equal(ap.errors, [], 'errors of the access point')


@case('wifi-bands', 'wifi')
def test_wifi_bands(t):
    """The strongest access point turns us away, for us to use another one."""
    nets = [wifiap.Network(SSID, b'\2\0\0\0\1' + bytes([i]), channel=channel,
                           signal=signal, password=PASSWORD, akms=(2, 8),
                           direct=False, declines=i < 2)
            for i, channel, signal in ((0, 1, 45), (1, 6, 40), (2, 40, 60))]
    with wifiap.AccessPoint(nets) as ap, boot_wifi(t, ap) as c:
        out = choose_wifi(c, SSID, PASSWORD)
        assert 'Connected' in out, out
        assert nets[0].refused and nets[1].refused, 'not the strongest first'
        assert 'is alive' in c.command(PING), c.text()
        equal(nets[2].connections[:1], [8], 'methods')
        equal(ap.errors, [], 'errors of the access point')


@case('wifi-picker', 'wifi', params=lambda m: ('still', 'turning', 'large'))
def test_wifi_picker(t, kind):
    """Choose a network in the graphical boot menu, also while somebody turns
    the screen all the time, and on a large screen."""
    net = wifiap.Network(SSID, b'\2\0\0\0\1\1', password=PASSWORD)
    near = wifiap.Network('Old', b'\2\0\0\0\1\2', 1, 40, PASSWORD, group=2)
    with wifiap.AccessPoint([near, net]) as ap, boot_wifi(t, ap) as c:
        def key(text, wanted, what):
            start = time.monotonic()
            c.proc.stdin.write(text.encode())
            while not wanted():
                assert time.monotonic() < start + 15, what
                time.sleep(0.05)

        if kind == 'turning':
            for line in ('hex 0 value polls 0 value turns',
                         '" /" find-device new-device " sensor" device-name',
                         ': open true ; : close ; : switches 3 ;',
                         ': gravity polls 1+ to polls '
                         'polls 2 and if -4000 0 else 0 4000 then 0 true ;',
                         # and tell us with a character on the serial port
                         ': portrait drop turns 1+ to turns 7 3f8 ioc! '
                         'frame-buffer-adr d# 450 d# 600 line-bytes true ;',
                         ': landscape drop ;',
                         'finish-device device-end " /aliases" find-device',
                         '" /sensor" encode-string " screen-rotation" property',
                         '" /sensor" encode-string " keyboard-light" property',
                         'device-end'):
                out = c.command(line)
                assert not BAD.search(out), out
        if kind == 'large' and not number(
                c, '" screen" output d# 1600 d# 1200 depth-bits " set-mode" '
                'stdout @ $call-method " ttya" output'):
            raise Skip('no large mode')
        start = len(c.log)
        c.send('" screen" output boot-menu " ttya" output')
        time.sleep(3)
        # The network that is not supported has the best signal, so it is
        # the first one. Enter on it does nothing.
        c.proc.stdin.write(b'w')
        time.sleep(1)
        key('\r\x1b[B\rwrong horse\r', lambda: 'wrong MIC' in ap.errors,
            'no connection with a wrong password')
        time.sleep(1)
        if kind == 'turning':          # some of it before, some after
            for char in PASSWORD[:4]:
                key(char, lambda: True, '')
                time.sleep(0.3)
            here = len(c.log)
            c.wait(re.compile(rb'(\x07[^\x07]*){4}'), 60, here)
            key(PASSWORD[4:], lambda: True, '')
            time.sleep(1)
            key('\r', lambda: net.connections, 'no connection')
        key('' if net.connections else PASSWORD + '\r', lambda: net.connections,
            'no connection with the password')
        time.sleep(1)
        c.proc.stdin.write(b'\x1b')
        c.wait(PROMPT, 10, start)
        out = c.command('printenv wifi-network')
        assert '= ' + SSID in out, out
        if kind == 'turning':
            assert number(c, 'turns') > 3, 'the screen was not turned'
            equal(number(c, 'screen-width'), 800, 'width afterwards')


def sun_audio(coding, rate, channels, data):
    """A sound file"""
    return struct.pack('>4s6L', b'.snd', 28, len(data), coding, rate,
                       channels, 0) + data


def tone(n, period, height):
    return [int(height * math.sin(2 * math.pi * i / period))
            for i in range(n)]


def ulaw(sample):
    """One sample as G.711 encodes it."""
    sign, n = (0x80, -sample) if sample < 0 else (0, sample)
    n = min(n, 32635) + 132
    exponent = n.bit_length() - 8
    return ~(sign | exponent << 4 | n >> exponent + 3 & 15) & 0xff


@case('sound', 'sound', params=lambda m: ['stereo', 'ulaw', 'stop', 'mute'])
def test_sound(t, kind):
    """Play a file, and compare it with what comes out of the sound card."""
    if kind == 'ulaw':
        samples = tone(12000, 20, 12000)          # 400 Hz, for 1.5 s
        name = sun_audio(1, 8000, 1, bytes(ulaw(n) for n in samples))
    else:
        frames = 48000 * (12 if kind == 'stop' else 5)
        left = tone(frames, 480, 20000)
        right = [i % 30000 - 15000 for i in range(frames)]
        both = [n for pair in zip(left, right) for n in pair]
        name = sun_audio(3, 48000, 2, struct.pack('>%dh' % len(both), *both))
    out = os.path.join(t.dir, 'out.wav')
    disk = t.disk(t.machine.disks[0],
                  image.mbr([(6, image.fat16({'SONG.AU': name}))]))
    # The clock of the machine counts its instructions, so that the sound is the
    # same when the emulator has to wait for other programs
    with t.boot(disk + [
            '-icount', 'shift=2,sleep=off',
            '-audiodev', 'wav,id=a,path=%s,out.frequency=48000' % out,
            '-device', 'intel-hda', '-device', 'hda-output,audiodev=a']) as c:
        for line in ('ofw-song', 'mitch', 'thank you, Mitch!', 'THANKS MITCH'):
            assert 'no song' in c.command(line), c.text()
        for line in ('thank you', 'thanks', 'thanks mit'):
            assert 'welcome' in c.command(line), c.text()
        c.command('setenv sound-volume 100')
        before = c.command('depth .')
        # In one line, because the clock does not wait for us to type
        answer = c.command('" play disk:1,\\song.au" evaluate ' + {
            'stop': 'd# 1000 ms stop-sound',
            'mute': 'd# 1000 ms sound-mute d# 1000 ms sound-mute'
        }.get(kind, ''), 60)
        assert not BAD.search(answer) and 'no' not in answer, answer
        # The prompt can be used in the meantime
        for i in range(300):
            time.sleep(.1)
            if '0' == c.command('snd-dev 0<> 1 and .').split()[0]:
                break
        else:
            raise AssertionError('the sound does not end')
        equal(c.command('depth .').split()[0], before.split()[0], 'depth')
        # The device is free again, and silent when it is not used
        c.command('d# 300 ms')
    with open(out, 'rb') as f:
        data = f.read()[44:]
    sound = struct.unpack('<%dh' % (len(data) // 2), data[:len(data) & ~3])
    first = next((i for i, n in enumerate(sound) if n), None)
    assert first is not None, 'there is no sound'
    last = max(i for i, n in enumerate(sound) if n)
    if kind == 'ulaw':
        got = sound[::2]
        assert got == sound[1::2], 'left and right are different'
        first, last = first // 2, last // 2
        assert abs(last - first - 72000) < 100, last - first
        for at in range(first + 2400, last - 2400, 2400):
            part = got[at:at + 480]
            ups = [i for i in range(1, 480) if part[i - 1] < 0 <= part[i]]
            assert (11000 < max(part) < 12500 and
                    {b - a for a, b in zip(ups, ups[1:])} <= {119, 120, 121}
                    ), (at, max(part), ups)
    elif kind == 'stereo':
        # Exactly what is in the file
        want = [f for f in zip(left, right) if any(f)]
        got = [f for f in zip(sound[::2], sound[1::2]) if any(f)]
        wrong = next((i for i, f in enumerate(zip(got, want)) if f[0] != f[1]),
                     None)
        equal(wrong, None, 'first wrong frame')
        equal(len(got), len(want), 'frames')
    elif kind == 'mute':
        # It is silent at once and not when the buffer is empty, and the file
        # goes on in the meantime. The right side tells where we are in it.
        got = list(zip(sound[::2], sound[1::2]))[first // 2:last // 2 + 1]
        at = next(i for i in range(len(got)) if not any(map(any, got[i:i + 9600])))
        end = next(i for i in range(at, len(got)) if any(got[i]))
        assert 36000 < at < 86000, 'silent after %d frames' % at
        assert 36000 < end - at < 90000, 'silent for %d frames' % (end - at)
        assert abs(len(got) - 240000) < 100, '%d frames' % len(got)
        equal(got[end + 99][1], right[end + 99], 'place in the file')
    else:
        seconds = (last - first) / 96000
        assert .5 < seconds < 6, 'stopped after %.1f s' % seconds


@case('hot-keys', 'sound')
def test_hot_keys(t):
    """The keys of a laptop for the brightness and the volume."""
    path = os.path.join(t.dir, 'mon')
    with t.boot(['-monitor', 'unix:%s,server=on,wait=off' % path]) as c, \
            socket.socket(socket.AF_UNIX) as monitor:
        monitor.connect(path)
        for name in ('backlight', 'keyboard-light'):
            c.command('" /" find-device new-device " %s" device-name' % name)
            c.command('0 value now : open true ; : close ;')
            c.command(': get-brightness now true ; : set-brightness to now ;')
            c.command('finish-device device-end')
            c.command('devalias %s /%s' % (name, name))
        c.command('hex d# 50 screen-light d# 95 keyboard-light')
        c.command('14 hot-key 18 hot-key')
        equal(number(c, '" backlight" (light@) drop'), 40, 'screen')
        equal(number(c, '" keyboard-light" (light@) drop'), 100, 'keyboard')
        # The keys of QEMU, through the driver of the keyboard
        c.command('" keyboard" open-dev value kd')
        for key, volume in (('volumeup', 60), ('volumeup', 70),
                            ('volumedown', 60)):
            monitor.sendall(b'sendkey %s\n' % key.encode())
            time.sleep(0.3)
            c.command('pad 1 " read" kd $call-method drop')
            # It moves to the variable after two seconds
            equal(number(c, 'snd-volume dup 0< if drop sound-volume then'),
                  volume, 'after ' + key)
        time.sleep(2.5)
        c.command('pad 1 " read" kd $call-method drop')
        equal(number(c, 'screen-brightness'), 40, 'stored for the screen')
        equal(number(c, 'keyboard-brightness'), 100, 'stored for the keys')
        equal(number(c, 'sound-volume'), 60, 'stored for the sound')
        c.command('d# 10 screen-light d# 10 keyboard-light (restore-levels)')
        equal(number(c, '" backlight" (light@) drop'), 40, 'screen again')
        equal(number(c, '" keyboard-light" (light@) drop'), 100, 'keys again')
        # There is no switch for a lid
        equal(number(c, 'lid-open? 1 and'), 1, 'lid')
        equal(number(c, 'tablet-mode? 1 and'), 0, 'tablet mode')
        equal(c.command('depth .').split()[0], '0', 'stack depth')


@case('interrupt-map', 'mac', 'newworld')
def test_interrupt_map(t):
    """Entries for other functions than 0 match under the mask."""
    dev = ['-device', 'usb-ehci,addr=0x15.0x1',
           '-device', 'pci-bridge,chassis_nr=1,addr=0x15.0,multifunction=on']
    with t.boot(dev) as c:
        host = re.search(r'(/pci@f[02]000000|/pci@0)\n', 
                         c.command('show-devs', 60).replace(' ', '\n')).group(1)
        entries = cells(prop(c, host, 'interrupt-map'))
        mask = cells(prop(c, host, 'interrupt-map-mask'))
        equal(len(entries) % 7, 0, 'cells in interrupt-map')
        slots = set()
        for i in range(0, len(entries), 7):
            equal(entries[i] & ~mask[0], 0, 'unit address outside the mask')
            slots.add(entries[i] >> 11 & 0x1f)
        assert 0x15 in slots, slots


@case('interrupt-map', 'sparc', 'simba')
def test_sparc_interrupt_map(t):
    """The bridges have entries as in the firmware of Sun, without the address
    of the interrupt parent. OpenBSD takes other cells for a node."""
    with t.boot(['-device', 'rtl8139,bus=pciB']) as c:
        host = number(c, '" /pci" find-package drop')
        for bridge in '/pci/pci@1', '/pci/pci@1,1':
            entries = cells(prop(c, bridge, 'interrupt-map'))
            assert entries and len(entries) % 6 == 0, (bridge, entries)
            for i in range(0, len(entries), 6):
                equal(entries[i + 4], host & 0xffffffff, bridge)
                assert 0 < entries[i + 5] < 0x40, (bridge, entries[i:i + 6])


@case('chosen-cpu', 'mac')
def test_chosen_cpu(t):
    with t.boot() as c:
        out = c.command('" cpu" " /chosen" find-package drop '
                        'get-package-property drop decode-int nip nip '
                        'ihandle>phandle " device_type" rot '
                        'get-package-property drop type')
        assert out.strip().startswith('cpu'), out


@case('mac-ata-type', 'mac', 'newworld')
def test_mac_ata_type(t):
    """Mac OS 9 only looks at drives below a controller of the type ata."""
    with t.boot() as c:
        for unit in '20000', '21000':
            path = c.command('dev mac-io pwd device-end').split()
            path = [w for w in path if w.startswith('/')][-1]
            equal(prop(c, '%s/ata-3@%s' % (path, unit), 'device_type'),
                  b'ata\0', 'type of ' + unit)


@case('map-in', 'mac', 'newworld')
def test_map_in(t):
    """map-in takes addresses relative to a BAR, like the ROMs of cards."""
    with t.boot(['-device', 'virtio-net-pci,addr=0x15']) as c:
        out = c.command('show-devs', 60)
        host, node = re.search(r'((/pci@[0-9a-f]+)/\S*@15)\b', out).groups()[::-1]
        addrs = cells(prop(c, node, 'assigned-addresses'))
        c.command('0 value ph " %s" open-dev to ph' % host)
        checked = 0
        for i in range(0, len(addrs), 5):
            hi, mid, lo, _, size = addrs[i:i + 5]
            rel = hi & 0x7fffffff
            # A driver leaves out the prefetchable bit and the 64-bit type
            if not hi >> 24 & 2 or not hi & 0xff:
                continue
            absolute = number(c, '%x %x %x 100 " map-in" ph $call-method' %
                              (lo, mid, hi))
            for offset in (0, 0x40):
                equal(number(c, '%x 0 %x 100 " map-in" ph $call-method' %
                             (offset, rel)), absolute + offset,
                      'BAR %x + %x' % (hi & 0xff, offset))
            checked += 1
        assert checked, addrs


@case('cpu', 'mac', params=lambda m: ['750fx', '750gx', '7400', '7410', '603',
                                      '603e', '603r', 'g2', 'e300c1', 'e300c4']
      if m.name == 'ppc-g3beige' else [])
def test_cpu(t, cpu):
    """The number of the 750FX is higher than those of many 64-bit CPUs. The
    603 family needs our help to find a page."""
    with t.boot(['-cpu', cpu]) as c:
        equal(number(c, '1 1+'), 2, 'sum')
        equal('64-bit' in c.command('dev /cpus/@0 .properties device-end'),
              False, '64-bit')
        # More pages than the TLB has entries, and one that is not there
        c.command(': pages load-base 200000 bounds ;')
        c.command(': fill-pages pages do i i ! 1000 +loop ;')
        c.command(': check-pages 0 pages do i @ i <> - 1000 +loop ;')
        equal(number(c, 'hex fill-pages check-pages'), 0, 'wrong pages')
        equal(number(c, '70000000 lpeek'), 0, 'an address without memory')


@case('serial-absent', 'smbios')
def test_serial_absent(t):
    """Where there is no port, all bits are set, also the one for a break. The
    machine must not stop because of it, and use its other devices."""
    with t.boot() as c:
        equal(number(c, '2ed ioc@'), 0xff, 'port')
        c.command('" /" find-device new-device " absent" device-name '
                  '2e8 encode-int 8 encode-int encode+ " reg" property '
                  '2e8 encode-int " address" property '
                  '0 encode-int " mmio?" property '
                  '" pc-serial" eval-fcode-module finish-device device-end')
        equal(number(c, '" /absent" open-dev'), 0, 'open')
        for devices in 'ttya,/absent', '/absent,ttya':
            c.command('" %s" 2dup output input' % devices)
            equal(number(c, "d# 500 ' ms catch"), 0, devices)


@case('open-close')
def test_open_close(t):
    """An instance goes away when it is closed: the next one is in the same
    place, however often this happens."""
    with t.boot() as c:
        c.command(': once ( -- ih ) " /packages/elf-loader" open-dev '
                  'dup close-dev ;')
        c.command('once drop once value first')
        c.command(': often true 100 0 do once first = and loop ;')
        equal(number(c, 'often 1 and'), 1, 'same place')


@case('one-bit-screen', params=lambda m: (8, 10, 12))
def test_one_bit_screen(t, width):
    """Draw on a screen with one bit for each pixel, in memory, and compare
    with the same picture made here pixel by pixel."""
    xsize, ysize, columns, lines, height = 200, 60, 200 // width - 1, 5, 11
    step = (width + 7) // 8
    left = (xsize - columns * width) // 2
    top = (ysize - lines * height) // 2
    font = image.pattern(4 * (height - 1) * step, 9)
    logo = image.pattern(3 * 7, 4)
    screen = [[0] * xsize for y in range(ysize)]
    text = dict(col=0, line=0)

    def bit(data, base, x):
        return data[base + x // 8] >> (7 - x % 8) & 1

    def fill(x, y, w, h, value):
        for row in screen[y:y + h]:
            row[x:x + w] = [value] * w

    def place(col, line):
        return left + col * width, top + line * height

    def draw(char, inverse):
        x, y = place(text['col'], text['line'])
        for j in range(height):
            for i in range(width):
                on = j < height - 1 and bit(
                    font, (char * (height - 1) + j) * step, i)
                screen[y + j][x + i] = int(on) ^ inverse

    def characters(n, insert):
        x, y = place(text['col'], text['line'])
        end = left + columns * width
        n = min(n * width, end - x)
        for row in screen[y:y + height]:
            old = row[x:end]
            row[x:end] = ([0] * n + old[:len(old) - n] if insert else
                          old[n:] + [0] * n)

    def move_lines(n, insert):
        y, end = top + text['line'] * height, top + lines * height
        n = min(n * height, end - y)
        old = [row[:] for row in screen[y:end]]
        # The margins move with the lines
        new = (old[:n] + old[:len(old) - n] if insert else
               old[n:] + old[len(old) - n:])
        screen[y:end] = [row[:] for row in new]
        fill(left, y if insert else end - n, columns * width, n, 0)

    with t.boot() as c:
        def check(what):
            out = c.command('dump-screen')
            got = ''.join(re.findall(r'\b[0-9a-f]{50}\b', out.lower()))
            want = ''.join('%02x' % int(''.join(map(str, row[i:i + 8])), 2)
                           for row in screen for i in range(0, xsize, 8))
            equal(got, want, what)

        def store(name, data):
            c.command('%x alloc-mem value %s' % (len(data), name))
            c.command(name)
            for i in range(0, len(data), 8):
                c.command(' '.join('%x over c! 1+' % b
                                   for b in data[i:i + 8]))
            c.command('drop')

        c.command('hex')
        store('test-font', font)
        store('test-logo', logo)
        c.command('%x alloc-mem value pixels pixels %x 55 fill' %
                  ((xsize * ysize // 8 + 8,) * 2))
        c.command(': byte. ff and 100 + <# u# u# u#> type ;')
        c.command(': dump-screen %x 0 do cr %x 0 do '
                  'pixels j %x * + i + c@ byte. loop loop cr ;' %
                  (ysize, xsize // 8, xsize // 8))
        c.command('0 value old-self frame-buffer-adr value old-screen')
        c.command('pixels to frame-buffer-adr test-font %x %x %x 0 4 '
                  'set-font %x %x %x %x fb1-install' %
                  (width, height, step, xsize, ysize, columns, lines))
        check('empty')
        equal(number(c, 'pixels %x + c@' % (xsize * ysize // 8)), 0x55,
              'byte behind the screen')
        for line in range(lines):
            for col in range(columns):
                text.update(col=col, line=line)
                char, inverse = (col + line) % 4, int(col % 5 == 3)
                c.command('%x to column# %x to line# %d to inverse? '
                          '%x draw-character' % (col, line, -inverse, char))
                draw(char, inverse)
        check('characters')

        def at(col, line):
            text.update(col=col, line=line)
            c.command('0 to inverse? %x to column# %x to line#' % (col, line))

        for col, line, n, word in ((1, 0, 3, 'insert-characters'),
                                   (3, 1, 2, 'delete-characters'),
                                   (2, 2, 99, 'insert-characters'),
                                   (4, 3, 99, 'delete-characters')):
            at(col, line)
            c.command('%x %s' % (n, word))
            characters(n, word.startswith('insert'))
            check(word)
        for line, n, word in ((1, 1, 'insert-lines'), (0, 2, 'delete-lines'),
                              (3, 99, 'delete-lines')):
            at(0, line)
            c.command('%x %s' % (n, word))
            move_lines(n, word.startswith('insert'))
            check(word)
        at(3, 1)
        c.command('toggle-cursor')
        x, y = place(3, 1)
        for row in screen[y:y + height - 1]:
            row[x:x + width] = [1 - v for v in row[x:x + width]]
        check('cursor')
        c.command('blink-screen')
        check('blink')
        c.command('invert-screen')
        for row in screen:
            row[:] = [1 - v for v in row]
        check('invert')
        c.command('2 test-logo 13 7 draw-logo')
        for j in range(7):
            for i in range(19):
                screen[top + 2 * height + j][left + i] = bit(logo, j * 3, i)
        check('logo')
        c.command('-1 to inverse-screen? erase-screen')
        fill(0, 0, xsize, ysize, 1)
        check('black')
        equal(c.command('depth .').split()[0], '0', 'stack depth')


@case('card-logo')
def test_card_logo(t):
    """A card that can draw a logo gets a chance to show its own one, which it
    does for the logo of Sun. The normal function still gets our logo."""
    with t.boot() as c:
        if 'yes' not in c.command('" screen" find-dev '
                                  '[if] drop ." y" ." es" [then]'):
            raise Skip('no display')
        serial = c.command('output-device type')
        serial = re.search(r'(/\S+?|ttya) +ok', serial).group(1)
        c.command('0 value seen  0 value lines  : card-draw-logo '
                  '2drop 92 + 4 bounds do seen 8 lshift i c@ or to seen loop '
                  'to lines ;')
        c.command(': try " screen" output [\'] card-draw-logo to draw-logo '
                  'banner " %s" output ;' % serial)
        c.command('try')
        equal(number(c, 'seen ffffffff and') & 0xffffffff, 0xbfdfdfe7, 'logo')
        equal(c.command('depth .').split()[0], '0', 'stack depth')


@case('display-instance')
def test_display_instance(t):
    """The instance to draw with is one that is still open, also after the
    screen was closed and opened again."""
    with t.boot() as c:
        if 'yes' not in c.command('" screen" find-dev '
                                  '[if] drop ." y" ." es" [then]'):
            raise Skip('no display')
        serial = c.command('output-device type')
        serial = re.search(r'(/\S+?|ttya) +ok', serial).group(1)
        c.command('0 value good')
        c.command(': check display-ih stdout @ = " /chosen" find-dev drop '
                  '" display" rot get-package-property 0= if '
                  'decode-int nip nip stdout @ - ffffffff and 0= and '
                  'good + to good else drop then ;')
        # Once more while it is open, and again after it was closed
        c.command(': twice " screen" output " screen" output check '
                  '" %s" output " screen" output check " %s" output ;' %
                  (serial, serial))
        c.command('twice')
        equal(number(c, 'good negate'), 2, 'good')


@case('catch-instance')
def test_catch_instance(t):
    """After an error in a method, the current instance is the one of the
    caller again."""
    with t.boot() as c:
        c.command('dev /packages/elf-loader : fails -1 throw ; device-end')
        c.command('0 value ih " /packages/elf-loader" open-dev to ih')
        c.command(': try my-self " fails" ih [\'] $call-method catch '
                  '-1 = >r 3drop my-self = r> and ;')
        equal(number(c, 'try 1 and'), 1, 'instance')


@case('locals', 'locals')
def test_locals(t):
    """Local variables, as in Apple's Open Firmware."""
    def expect(c, line, want):
        equal(c.command(line).split(), want.split() + ['ok'], line)

    with t.boot() as c:
        c.command(': three { a b c } a . b . c . ;')
        expect(c, '1 2 3 three', '1 2 3')
        c.command(': sum { a b | s -- n } a b + -> s s ;')
        expect(c, '3 4 sum .', '7')
        c.command(': inner { x } x 1+ -> x x . ;')
        c.command(': outer { x y } x inner x . y inner y . ;')
        expect(c, '1 5 outer', '2 1 6 5')
        c.command(': fac { n } n 1 > if n 1- recurse n * else 1 then ;')
        expect(c, '5 fac .', '78')


@case('locals-leave', 'locals')
def test_locals_leave(t):
    """A word can end in other ways than at its end. The caller has its own
    local variables then."""
    with t.boot() as c:
        c.command('locals-var-sp value sp0')
        c.command(': early { x } x 0= if exit then ;')
        c.command(': fails { x } x throw ;')
        c.command(': make { x } create x , does> @ ;')
        c.command('6 make six')
        c.command(': t1 { a b } 0 early a b ;')
        c.command(": t2 { a b } 5 ['] fails catch 2drop a b ;")
        c.command(': t3 { a b } six drop a b ;')
        for name in 't1', 't2', 't3':
            equal(number(c, '3 4 %s swap 10 * +' % name), 0x34, name)
        c.command('1 fails')
        equal(number(c, 'locals-var-sp sp0 -'), 0, 'frames left')


@case('locals-error', 'locals')
def test_locals_error(t):
    """After an error in a word with local variables, the next definition has
    none."""
    with t.boot() as c:
        c.command(': bad { one } one no-such-word ;')
        c.command(': plain ;')
        c.command(': t1 { a b } plain a b ;')
        c.command(': t2 { a b } 1 2 t1 2drop a b ;')
        equal(number(c, '3 4 t2 swap 10 * +'), 0x34, 'values')
        assert 'locals' not in c.command('see plain'), 'plain has a frame'


@case('locals-wrong', 'locals')
def test_locals_wrong(t):
    """Mistakes end with a message, and the prompt works afterwards."""
    with t.boot() as c:
        for line, want in ((': t1 { a b', 'missing }'),
                           (': t1 { a } 5 -> no-such a ;', 'no-such'),
                           (': t1 { a } { b } a b ;', 'only one'),
                           ('{ a b }', 'belongs in')):
            out = c.command(line)
            assert want in out, '%s: %s' % (line, out)
            equal(number(c, 'state @'), 0, line)
        c.command(': deep { n a b c d e f g } '
                  'n if n 1- 0 0 0 0 0 0 0 recurse then ;')
        out = c.command('d# 200 0 0 0 0 0 0 0 deep')
        assert 'Overflow' in out, out
        c.command(': t2 { k } k ;')
        equal(number(c, '5 t2'), 5, 'afterwards')


@case('abort-prompt')
def test_abort_prompt(t):
    """A break while the prompt waits for a line only ends that line."""
    with t.boot() as c:
        c.command('0 value breaks 0 value alarm-xt')
        c.command(': break-once breaks 1+ to breaks '
                  'alarm-xt 0 alarm user-abort ;')
        c.command("' break-once to alarm-xt")
        for count in 1, 2:
            c.command('alarm-xt d# 300 alarm')
            time.sleep(1)
            equal(number(c, 'breaks'), count, 'breaks')


@case('no-method')
def test_no_method(t):
    """A client may try a method that a device does not have. Only a method
    that is there and fails is worth a message."""
    with t.boot() as c:
        c.command('stdout @ ihandle>phandle push-package '
                  ': fails " no-such-word" my-self $call-method ; pop-package')
        c.command(': try ( method$ -- ) drop stdout @ swap '
                  '" call-method" client-call-iface drop ." result " . ;')
        for name, quiet in ('no-such-method', True), ('fails', False):
            out = c.command('clear " %s"(00)" try clear' % name)
            equal('result -21' in out, True, name + ' ' + repr(out))
            equal('exception' not in out, quiet, name + ' ' + repr(out))


def keeps_settings(machine):
    return [None] if machine.traits & {'newworld', 'sparc'} else []


@case('nvram-reset', params=keeps_settings)
def test_nvram_reset(t):
    """Settings are kept when the machine is reset."""
    with t.boot(reset=True) as c:
        c.command('setenv boot-file test-setting')
        assert 'test-setting' in c.command('printenv boot-file')
        start = len(c.log)
        c.send('reset-all')
        c.wait(re.compile(rb'(?s)OpenBIOS.*[\r\n]0 > $'), 60, start + 10)
        out = c.command('printenv boot-file')
        assert 'test-setting' in out, out
        # This one comes from QEMU's command line
        assert 'false' in c.command('printenv auto-boot?')


@case('boot-service')
def test_boot_service(t):
    """The client service boot restarts the machine."""
    with t.boot(reset=True) as c:
        start = len(c.log)
        c.send('0 " boot" " /openprom/client-services" find-package drop '
               'find-method drop execute')
        c.wait(re.compile(rb'(?s)find-method.*OpenBIOS'), 40, start)


@case('fcode-loader', 'sparc', 'pci')
def test_fcode_loader(t):
    """A boot block in FCode prepares a program, and go starts it. Boot blocks
    for these machines store to load-base."""
    with t.boot() as c:
        code = tokenize(t, 'loader')
        c.command('hex create block')
        for i in range(0, len(code), 16):
            c.command(' '.join('0%x c,' % b for b in code[i:i + 16]))
        # A program can be Forth, which all machines understand
        c.command('0 value runs')
        program = b'\\ program\nruns 1+ to runs\n'
        c.command('create next-program ' +
                  ' '.join('0%x c,' % b for b in program))
        c.command('block to load-base %x !load-size init-program' % len(code))
        out = c.command('go')
        assert 'FCode' in out and 'Forth' in out, out
        equal(number(c, 'runs'), 1, 'starts of the program')
        # Sun's tokenizer writes the format 3 instead of 8
        c.command('3 block 1+ c!')
        c.command('block to load-base %x !load-size init-program' % len(code))
        c.command('go')
        equal(number(c, 'runs'), 2, 'starts with the format 3')


@case('flash', 'flash')
def test_flash(t):
    """The second flash bank of the virt machines keeps the settings."""
    with open(t.path('flash.img'), 'wb') as f:
        f.truncate((64 if t.machine.target.startswith('arm') else 32) << 20)
    flash = ['-drive', 'if=pflash,unit=1,format=raw,file=' +
             t.path('flash.img')]
    with t.boot(flash) as c:
        assert 'Reset' in c.command('make-flash-map')
    # More changes than there are slots in a block
    with t.boot(flash) as c:
        for i in range(40):
            c.command('setenv boot-file setting-%d' % i)
    with t.boot(flash) as c:
        out = c.command('printenv boot-file')
        assert 'setting-39' in out, out
        out = c.command('make-flash-map')
        assert 'undefined word' in out, out
    # The first block has the flash map. Each change takes the next slot.
    with open(t.path('flash.img'), 'rb') as f:
        data = f.read(3 << 18)[1 << 18:]
    slots = [data[i:i + 8] for i in range(0, len(data), 0x2000)]
    equal([int.from_bytes(s[4:], 'little') if s[:4] == b'OBNV' else 0
           for s in slots], list(range(1, 41)) + [0] * 24, 'slots')
    # The console that the firmware has found is not a setting of the user
    assert b'boot-file=setting-39' in data, 'boot-file is not in the flash'
    assert b'output-device=' not in data and b'input-device=' not in data, \
        'the console was stored'
    with t.boot(flash) as c:
        c.command('setenv input-device keyboard')
    with open(t.path('flash.img'), 'rb') as f:
        assert b'input-device=keyboard' in f.read(3 << 18)[1 << 18:], \
            'a console set by the user was not stored'


GUID_COREBOOT = bytes.fromhex('1d4caece5b338546a4a0fc4a94eea085')
GUID_STORE = bytes.fromhex('782cf3aa7b949a43a1802e144ec37792')
GUID_VOLUME = bytes.fromhex('8d2bf1ff96768b4ca9852747075b4f50')


def edk2_store(region, size, records):
    """A region with variables like edk2 and coreboot have them."""
    head = bytearray(struct.pack('<16x16sQ4sIHHHBBIIII', GUID_VOLUME, region,
                                 b'_FVH', 0xe36, 72, 0, 0, 0, 2,
                                 region >> 16, 0x10000, 0, 0))
    total = sum(struct.unpack('<36H', head)) & 0xffff
    struct.pack_into('<H', head, 50, -total & 0xffff)
    data = head + struct.pack('<16sIBBHI', GUID_STORE, size, 0x5a, 0xfe, 0, 0)
    for state, guid, name, value in records:
        name = name.encode('utf-16-le') + b'\0\0'
        data += struct.pack('<HBBIQ16xIII16s', 0x55aa, state, 0xff, 7, 0, 0,
                            len(name), len(value), guid) + name + value
        data += b'\xff' * (-len(data) % 4)
    assert len(data) <= 72 + size, 'too many records'
    return bytes(data).ljust(region, b'\xff')


def edk2_records(data):
    """The records of a region, which has to be without mistakes."""
    equal(sum(struct.unpack('<36H', data[:72])) & 0xffff, 0, 'checksum')
    equal(data[72:88], GUID_STORE, 'GUID of the store')
    end = 72 + int.from_bytes(data[88:92], 'little')
    pos, records = 100, []
    while data[pos:pos + 2] == b'\xaa\x55':
        state = data[pos + 2]
        nsize, dsize = struct.unpack('<II', data[pos + 36:pos + 44])
        name = data[pos + 60:pos + 60 + nsize].decode('utf-16-le')
        assert name[-1] == '\0', name
        value = data[pos + 60 + nsize:pos + 60 + nsize + dsize]
        records.append((state, data[pos + 44:pos + 60], name[:-1], value))
        pos += (60 + nsize + dsize + 3) & ~3
    assert pos <= end, 'the store is too full'
    assert not data[pos:].strip(b'\xff'), 'the rest is not erased'
    return records


def cfr_text(tag, text):
    data = text.encode() + b'\0'
    data += bytes(-len(data) % 4)
    return struct.pack('<III', tag, 12 + len(data), len(text) + 1) + data


def cfr_option(tag, number, name, ui_name, default=0, limits=(0, 0, 0),
               flags=0, depends=0, more=b''):
    data = (struct.pack('<6I', default, *limits, 0, 0)[:20] +
            cfr_text(7, name) + cfr_text(8, ui_name) + more)
    return struct.pack('<IIQQI', tag, 28 + len(data), number, depends,
                       flags) + data


def cfr_form(name, *options):
    data = cfr_text(8, name) + b''.join(options)
    return struct.pack('<IIQQI', 1, 28 + len(data), 0, 0, 0) + data


@case('platform-options', 'flash',
      params=lambda m: ('empty', 'full', 'broken'))
def test_platform_options(t, kind):
    """The setup screen changes options of coreboot in the flash. Records
    that a loss of power left behind do no harm, and there is room again
    when the store is full."""
    def choice(value, name):
        text = cfr_text(8, name)
        return struct.pack('<III', 2, 12 + len(text), value) + text
    table = (
        cfr_form('One', cfr_option(5, 1, 'threads', 'Threads', 1),
                 cfr_option(5, 2, 'secret', 'Hidden', 1, flags=4),
                 cfr_option(3, 3, 'power', 'After power loss', 0, more=b''.join(
                     choice(*c) for c in ((0, 'Off'), (1, 'On'), (5, 'Last'))))),
        cfr_form('Two', cfr_option(4, 4, 'delay', 'Delay', 40, (20, 100, 20),
                                   depends=3),
                 cfr_option(4, 5, 'count', 'Counter', 7, flags=1),
                 cfr_option(5, 6, 'bios_lock', 'Lock')))
    table = b''.join(table)
    table = struct.pack('<IIII', 0x47, 16 + len(table), 0, 0) + table

    arm = t.machine.target.startswith('arm')
    size, region, start = (64 if arm else 32) << 20, 1 << 20, 1 << 18
    other = (0x3f, bytes(range(16)), 'Boot0001', bytes(range(100)))
    u32 = struct.Struct('<I').pack
    if kind == 'empty':
        store, old = b'\xff' * region, ('On', 'Off')
    elif kind == 'full':
        records = [other, (0x3f, GUID_COREBOOT, 'threads', u32(0))]
        while len(records) < 40:
            records.append((0x3c, GUID_COREBOOT, 'power', u32(1)))
        store = edk2_store(region, 28 + 20 + sum(
            (60 + 2 * len(r[2]) + 2 + len(r[3]) + 3) & ~3 for r in records),
                           records)
        old = ('Off', 'Off')
    else:
        # The new value of "threads" is not complete, the one of "power" is
        store = edk2_store(region, 0x8000, [
            (0x3e, GUID_COREBOOT, 'threads', u32(0)), other,
            (0x3e, GUID_COREBOOT, 'power', u32(1)),
            (0x3f, GUID_COREBOOT, 'power', u32(5)),
            (0x7f, GUID_COREBOOT, 'threads', b'\xff' * 4)])
        old = ('Off', 'Last')
    fmap = struct.pack('<8sBBQI32sH', b'__FMAP__', 1, 1, 0, size, b'FLASH', 1)
    fmap += struct.pack('<II32sH', start, region, b'SMMSTORE', 0)
    image_data = fmap.ljust(start, b'\xff') + store + table
    with open(t.path('flash.img'), 'wb') as f:
        f.write(image_data)
        f.truncate(size)
    flash = ['-drive', 'if=pflash,unit=1,format=raw,file=' +
             t.path('flash.img')]

    def setup(c, keys):
        """Press keys, and return the last list."""
        for key in [b'setup\r'] + keys:
            begin = len(c.log)
            c.proc.stdin.write(key)
            c.wait(re.compile(rb'Quit: $'), 20, begin)
        out = c.text(begin)
        begin = len(c.log)
        c.proc.stdin.write(b'q')
        c.wait(PROMPT, 30, begin)
        assert 'could not' not in c.text(begin), c.text(begin)
        return out

    def values(out):
        return [re.search(r'%s +(\S+)' % name, out).group(1) for name in
                ('Threads', 'After power loss', 'Delay', 'Counter')]

    def start_machine(c):
        for line in ('hex %x alloc-mem value table' % len(table),
                     'table %x %x (flash-read) drop'
                     % (start + region, len(table)),
                     '" /" find-device new-device " firmware" device-name '
                     'new-device " coreboot" device-name',
                     'table encode-int " options" property',
                     'finish-device finish-device device-end decimal'):
            out = c.command(line)
            assert not BAD.search(out), out

    with t.boot(flash) as c:
        if not has_menu(c):
            raise Skip('no boot menu')
        start_machine(c)
        out = setup(c, [])
        assert 'Hidden' not in out and 'One' in out and 'Two' in out, out
        # Nothing could be stored any more with this one
        assert re.search(r'\n    Lock +Off', out), out
        equal(values(out), [*old, '40', '7'], 'values at the start')
        # That is different when coreboot writes to the flash for us
        c.command(': (efi-append) 0 0 ;')
        out = setup(c, [])
        assert re.search(r'\n +\d+\. Lock +Off', out), out
        first = int(re.search(r'(\d+)\. Threads', out).group(1))

        def press(row):
            # The list has less than 20 rows
            return b'%d%s' % (row, b'' if row > 1 else b'\r')
        assert first > 1, out
        out = setup(c, [press(first), press(first + 1)])
        threads = 'Off' if old[0] == 'On' else 'On'
        power = {'Off': 'On', 'Last': 'Off'}[old[1]]
        equal(values(out), [threads, power, '40', '7'], 'changed values')
        if power == 'On':
            # This one only has an effect together with the other
            out = setup(c, [press(first + 2)] * 4)
            equal(values(out)[2], '20', 'the number after the highest one')
        else:
            assert not re.search(r'\d\. Delay', out), out
        equal(number(c, 'depth'), 0, 'depth')
    with open(t.path('flash.img'), 'rb') as f:
        data = f.read()
    equal(data[:start], image_data[:start], 'flash before the region')
    after = data[start + region:]
    assert after[:len(table)] == table and not after[len(table):].strip(b'\0'), \
        'flash behind the region'
    records = edk2_records(data[start:start + region])
    valid = [r[1:] for r in records if r[0] in (0x3f, 0x3e)]
    equal(len({r[:2] for r in valid}), len(valid), 'names')
    now = {r[1]: r[2] for r in valid}
    if kind != 'empty':
        assert other[1:] in valid, 'the variable of another program is lost'
    equal(now['threads'], u32(threads == 'On'), 'threads')
    equal(now['power'], u32(power == 'On'), 'power')
    assert 'count' not in now and 'secret' not in now, now
    with t.boot(flash) as c:
        start_machine(c)
        equal(values(setup(c, []))[:2], [threads, power], 'after a restart')


def tpm_answer(body, tag=0x8001):
    return struct.pack('>HII', tag, 10 + len(body), 0) + body


@case('tpm-page', 'sound', params=lambda m: ('open', 'locked', 'ready'))
def test_tpm_page(t, kind):
    """The setup screen shows a TPM on an I2C bus with its measurements and
    their log, and clears it. The chip is not real. Firmware before us may
    have given up its rights, then the ones of the OS are used. A bit in an
    I/O port can tell when the chip is ready."""
    if t.machine.target not in ('amd64', 'x86'):
        raise Skip('no driver')

    def properties(*pairs):
        return tpm_answer(b'\0' + struct.pack('>II', 6, len(pairs)) + b''.join(
            struct.pack('>II', *p) for p in pairs))
    pcrs = [bytes(32)] * 16
    pcrs[2], pcrs[10] = bytes(range(32)), bytes(range(100, 132))

    def registers(select, first):
        return tpm_answer(
            struct.pack('>IIHB', 1, 1, 11, 3) + bytes(select) +
            struct.pack('>I', 8) +
            b''.join(b'\0\x20' + p for p in pcrs[first:first + 8]))

    def record(pcr, event, digests, data):
        return (struct.pack('<III', pcr, event, len(digests)) +
                b''.join(struct.pack('<H', a) + d for a, d in digests) +
                struct.pack('<I', len(data)) + data)
    spec = b'Spec ID Event03\0' + struct.pack('<IBBBBIHHB', 0, 0, 2, 0, 2, 1,
                                              11, 32, 0)
    log = (struct.pack('<II20xI', 0, 3, len(spec)) + spec +
           record(2, 13, [(11, bytes(32))], b'CBFS: test'.ljust(50, b'\0')) +
           record(10, 4, [(4, bytes(20)), (11, bytes(32))], bytes(4)) +
           record(1, 13, [(11, bytes(32))], b'cut off')[:-3]).ljust(500, b'\0')
    data = {
        'fixed': properties((0x100, 0x322e3000), (0x102, 138),
                            (0x105, 0x474f4f47), (0x106, 0x78434720),
                            (0x107, 0x6654504d), (0x10b, 0x00010002),
                            (0x10c, 0x00030004)),
        'owned': properties((0x200, 1), (0x201, 0xf)),
        'free': properties((0x200, 0), (0x201, 0xf)),
        'banks': tpm_answer(b'\0' + struct.pack('>II', 5, 2) +
                            b'\0\x04\3\0\0\0' + b'\0\x0b\3\xff\xff\xff'),
        'low': registers((0xff, 0, 0), 0),
        'high': registers((0, 0xff, 0), 8),
        'done': tpm_answer(b'\0\0\0\0' + b'\0\0\1\0\0', 0x8002),
        'refused': struct.pack('>HII', 0x8001, 10, 0x9a2),
        'log': log,
    }
    lines = ['hex']
    for name, value in data.items():
        lines.append('create %s-data' % name)
        lines += [' '.join('%x c,' % b for b in value[i:i + 16])
                  for i in range(0, len(value), 16)]
        lines.append(': %s %s-data %x ;' % (name, name, len(value)))
    lines += [
        '0 value reg 81 value acc 0 value in-n 0 value out 0 value left',
        '0 value faults 0 value cleared create cmd 80 allot create st 4 allot',
        # After a command, as the one that the firmware has left here, the
        # chip has to be told twice to be ready. The first time only ends it.
        '2 value ended',
        # It can also sleep, and miss what wakes it
        '%d value nap' % (2 if kind == 'ready' else 0),
        ': fault 1 faults + to faults ;',
        # Which authority clears it?
        ': clear cmd d + c@ %s = if 1 to cleared done else refused then ;' %
        ('a' if kind == 'locked' else 'c'),
        ': ask cmd d + c@ 5 = if banks exit then '
        'cmd 10 + c@ 1 = if fixed exit then cleared if free else owned then ;',
        ': run cmd 5 + c@ in-n <> if fault then cmd 9 + c@ case '
        '7a of ask endof 7e of cmd 11 + c@ if low else high then endof '
        '26 of clear endof >r fault refused r> endcase to left to out ;',
        ': locality! ( addr n -- ) drop c@ 2 = if a1 else 81 then to acc ;',
        ': control! ( addr n -- ) 4 <> if fault then c@ '
        'dup 40 = if 0 to in-n 0 to left ended if ended 1- to ended '
        'then %s to nap then 20 = if run 2 to ended then ;' %
        (2 if kind == 'ready' else 0),
        ': data! ( addr n -- ) dup 3e > acc a1 <> or ended or if fault then '
        'tuck cmd in-n + swap move in-n + to in-n ;',
        ': chip! ( addr n -- ) reg case 0 of locality! endof '
        '1 of control! endof 5 of data! endof '
        '>r 2drop fault r> endcase ;',
        ': phase ( -- n ) left if 90 exit then ended if 80 exit then '
        'in-n 0= if 40 exit then in-n 6 < if 88 exit then '
        'in-n cmd 5 + c@ < if 88 else 80 then ;',
        ': status ( -- addr ) st 4 0 fill phase st c! '
        'left if left 3f min else 3f then st 1+ c! st ;',
        'create id e0 c, 1a c, 28 c, 0 c,',
        # All that is offered has to be taken, or the rest is lost
        ': data@ ( addr n -- ) dup left 3f min <> if fault then dup >r '
        'out -rot move out r@ + to out left r> - to left ;',
        ': chip@ ( addr n -- ) reg case 0 of drop acc swap c! endof '
        '1 of status -rot move endof 5 of data@ endof '
        '6 of id -rot move endof >r 2drop fault r> endcase ;',
        ': send ( addr n -- ) dup 0= if 2drop exit then over c@ to reg '
        '1- swap 1+ swap dup if chip! else 2drop then ;',
        # The chip sets a bit in a port some time after a transfer. Reading
        # an answer before that is an error.
        '0 value ready 0 value looks 0 value used',
        ': iol@ ( port -- n ) dup 1804 = if drop 1 used + to used '
        'looks 1+ to looks looks 3 > if 1 to ready 200 else 0 then '
        'else iol@ then ;',
        ': iol! ( n port -- ) dup 1804 = if drop 200 = if 0 to ready '
        '0 to looks then else iol! then ;',
        ': early ( rlen ready -- rlen ) 0= over 0<> and if %s then ;' %
        ('fault' if kind == 'ready' else ''),
    ] + ([
        '" /" find-device new-device " firmware" device-name '
        'new-device " coreboot" device-name',
        '1804 encode-int " tpm-ready-port" property '
        '200 encode-int " tpm-ready-mask" property',
        'finish-device finish-device device-end',
    ] if kind == 'ready' else []) + [
        '" /" find-device new-device " bus" device-name',
        '1 encode-int " #address-cells" property',
        '0 encode-int " #size-cells" property',
        ': open true ; : close ;',
        ': i2c-transfer ( waddr wlen raddr rlen target -- ok? ) '
        '50 <> if fault then '
        'nap if nap 1- to nap 2drop 2drop false exit then ready early '
        '2swap send dup if chip@ else 2drop then true ;',
        'new-device 50 encode-int " reg" property',
        '" tpm-gsc" eval-fcode-module finish-device finish-device device-end',
        ': (tpm-log) log ;', 'decimal']

    with t.boot() as c:
        for line in lines:
            out = c.command(line)
            assert not BAD.search(out), out

        def press(key):
            begin = len(c.log)
            c.proc.stdin.write(key)
            c.wait(re.compile(rb'Quit: $'), 40, begin)
            return c.text(begin)

        def value(out, name):
            return re.search(r'%s +(.*?) *\r?\n' % name, out).group(1)
        out = press(b'setup\r')
        equal(value(out, 'Maker'), 'Google xCG fTPM', 'maker')
        equal(value(out, 'Version'), '2.0, revision 1.38', 'version')
        equal(value(out, 'TPM\r?\n(?:.*\r?\n){2} +Firmware'), '1.2.3.4',
              'firmware')
        equal(value(out, 'Measured with'), 'SHA-256', 'algorithm')
        equal(re.findall(r'PCR (\d+) +([0-9a-f]{64})', out),
              [('2', pcrs[2].hex()), ('10', pcrs[10].hex())], 'registers')
        equal(value(out, 'CBFS: test'), 'PCR 2', 'first event')
        equal(value(out, 'End of the firmware'), 'PCR 10', 'second event')
        assert 'cut off' not in out, out
        equal(value(out, 'Owner password'), 'Set', 'before')
        row = re.search(r'(\d)\. Clear the TPM', out).group(1).encode()
        out = press(row)
        equal(value(out, 'Clear the TPM'), 'Press again to erase its keys',
              'question')
        equal(value(out, 'Owner password'), 'Set', 'only asked')
        out = press(row)
        equal(value(out, 'Clear the TPM'), 'Done', 'result')
        equal(value(out, 'Owner password'), 'Not set', 'after')
        begin = len(c.log)
        c.proc.stdin.write(b'q')
        c.wait(PROMPT, 30, begin)
        equal(number(c, 'faults'), 0, 'faults of the driver')
        assert (number(c, 'used') > 0) == (kind == 'ready'), 'ready bit'
        equal(number(c, 'depth'), 0, 'depth')


@case('varlog', 'flash', 'efi')
def test_varlog(t):
    """UEFI variables survive a loss of power at any time."""
    cc = shutil.which('cc')
    if not cc:
        raise Skip('no C compiler for the host')
    os.mkdir(t.path('asm'))
    with open(t.path('asm/types.h'), 'w') as f:
        f.write('#include <stdint.h>\n')
    subprocess.run([cc, '-O2', '-fno-builtin', '-Wall',
                    '-Wno-unused-function', '-I', t.dir,
                    '-I', os.path.join(ROOT, 'include'),
                    '-o', t.path('varlog'), os.path.join(HERE, 'varlog.c')],
                   check=True)
    out = subprocess.run([t.path('varlog')], capture_output=True, text=True)
    assert out.returncode == 0 and 'PASS' in out.stdout, out.stdout


@case('signatures', 'efi')
def test_signatures(t):
    """Signed programs and data: who has signed them, and what is refused."""
    cc, tool = shutil.which('cc'), shutil.which('openssl')
    if t.machine.name != 'amd64-q35':
        raise Skip('the same on all machines')
    if not cc or not tool:
        raise Skip('no C compiler or OpenSSL for the host')

    def run(*args):
        r = subprocess.run(args, cwd=t.dir, capture_output=True, text=True)
        assert r.returncode == 0, '%s: %s' % (args, r.stderr)
        return r.stdout
    os.mkdir(t.path('asm'))
    os.mkdir(t.path('libc'))
    for name, text in (('asm/types.h', '#include <stdint.h>\n'),
                       ('libc/string.h', '#include <string.h>\n'),
                       ('config.h', '')):
        with open(t.path(name), 'w') as f:
            f.write(text)
    run(cc, '-O2', '-g', '-Wall', '-fsanitize=address,undefined',
        '-fno-sanitize-recover', '-I', t.dir,
        '-I', os.path.join(ROOT, 'include'), '-o', 'check',
        os.path.join(HERE, 'signature.c'))

    def certificate(name, issuer=None, ca=True, bits=2048, digest='sha256',
                    subject=None):
        with open(t.path('ext'), 'w') as f:
            f.write('basicConstraints=critical,CA:%s\n' %
                    ('TRUE' if ca else 'FALSE'))
        run(tool, 'req', '-newkey', 'rsa:%d' % bits, '-nodes', '-subj',
            '/CN=' + (subject or name), '-keyout', name + '.key',
            '-out', 'csr')
        sign = (['-CA', issuer + '.pem', '-CAkey', issuer + '.key'] if issuer
                else ['-signkey', name + '.key'])
        run(tool, 'x509', '-req', '-in', 'csr', '-days', '1', '-extfile',
            'ext', '-set_serial', str(1000 + len(name)), '-' + digest,
            '-out', name + '.pem', *sign)
        run(tool, 'x509', '-in', name + '.pem', '-outform', 'DER', '-out',
            name + '.der')
    certificate('root')
    certificate('middle', 'root', bits=3072, digest='sha384')
    certificate('signer', 'middle', ca=False, digest='sha512')
    certificate('big', 'root', ca=False, bits=4096)
    certificate('fake', subject='root')         # the right name only
    certificate('below', 'signer', ca=False)    # signer must not do that
    certificate('small', 'root', ca=False, bits=1024)
    certificate('old', 'root', ca=False, digest='sha1')

    content = image.pattern(500)
    with open(t.path('content'), 'wb') as f:
        f.write(content)
    with open(t.path('changed'), 'wb') as f:
        f.write(content[:-1] + b'x')

    def sign(name, signer, *args, others=()):
        with open(t.path('others'), 'w') as f:
            for x in others:
                with open(t.path(x + '.pem')) as g:
                    f.write(g.read())
        run(tool, 'cms', '-sign', '-binary', '-in', 'content', '-outform',
            'DER', '-signer', signer + '.pem', '-inkey', signer + '.key',
            '-out', name, *args,
            *(['-certfile', 'others'] if others else []))

    def check(name, what, digest, *anchors):
        return run('./check', name, what, digest,
                   *(a + '.der' for a in anchors)).strip()
    sign('apart', 'signer', others=['middle'])
    for anchors, answer in ((['root'], 'good'), (['middle'], 'good'),
                            (['signer'], 'good'), (['big', 'root'], 'good'),
                            ([], 'not trusted'), (['big'], 'not trusted'),
                            (['fake'], 'not trusted')):
        equal(check('apart', 'content', '-', *anchors), answer, anchors)
    equal(check('apart', 'changed', '-', 'root'), 'bad signature', 'changed')
    equal(check('apart', '-', '-', 'root'), 'bad signature', 'no content')
    sign('missing', 'signer')
    equal(check('missing', 'content', '-', 'root'), 'not trusted',
          'without the certificate between')
    equal(check('missing', 'content', '-', 'middle'), 'good', 'its issuer')
    sign('plain', 'big', '-noattr', '-md', 'sha512')
    equal(check('plain', 'content', '-', 'root'), 'good', 'no attributes')
    equal(check('plain', 'changed', '-', 'root'), 'bad signature',
          'no attributes, changed')

    # All of the padding counts. Else signatures can be made without the key
    # if the exponent is small.
    info = (bytes.fromhex('3051300d060960864801650304020305000440') +
            hashlib.sha512(content).digest())
    with open(t.path('plain'), 'rb') as f:
        plain = f.read()
    for block, answer in (
            (b'\0\1' + b'\xff' * (509 - len(info)) + b'\0' + info, 'good'),
            (b'\0\1' + b'\xff' * 8 + b'\0' + bytes(501 - len(info)) + info,
             'bad signature'),
            ((b'\0\1' + b'\xff' * 8 + b'\0' + info).ljust(512, b'\0'),
             'bad signature')):
        with open(t.path('block'), 'wb') as f:
            f.write(block)
        run(tool, 'pkeyutl', '-decrypt', '-inkey', 'big.key', '-in', 'block',
            '-pkeyopt', 'rsa_padding_mode:none', '-out', 'forged')
        with open(t.path('forged'), 'rb') as f:
            forged = f.read()
        with open(t.path('plain'), 'wb') as f:
            f.write(plain[:-512] + forged)
        equal(check('plain', 'content', '-', 'root'), answer, 'padding')

    sign('below.p7', 'below', others=['signer', 'middle'])
    for anchor in 'root', 'signer':
        equal(check('below.p7', 'content', '-', anchor), 'not trusted',
              'signed by one that is no authority')
    sign('small.p7', 'small')
    equal(check('small.p7', 'content', '-', 'root'), 'bad signature',
          'small key')
    sign('old.p7', 'old')
    equal(check('old.p7', 'content', '-', 'root'), 'not trusted', 'SHA-1')

    # A program has the digest in its content, in a sequence. OpenSSL makes a
    # string of it, which has a different tag, but the tag is not signed.
    digest = hashlib.sha256(b'a program').digest()

    def der(tag, *parts):
        body = b''.join(parts)
        assert len(body) < 128
        return bytes([tag, len(body)]) + body
    inner = (der(0x30, b'\6\x0a+\6\1\4\1\x827\2\1\x0f') +
             der(0x30, der(0x30, b'\6\x09`\x86H\1e\3\4\2\1', b'\5\0'),
                 der(4, digest)))
    with open(t.path('content'), 'wb') as f:
        f.write(inner)
    sign('string', 'signer', '-nodetach', '-econtent_type',
         '1.3.6.1.4.1.311.2.1.4', others=['middle'])
    with open(t.path('string'), 'rb') as f:
        data = f.read()
    head = bytes([4, len(inner)]) + inner
    assert data.count(head) == 1
    data = data.replace(head, b'\x30' + head[1:])
    with open(t.path('program'), 'wb') as f:
        f.write(data)
    text = digest.hex()
    equal(check('program', '-', text, 'root'), 'good', 'program')
    equal(check('program', '-', '0' * 64, 'root'), 'bad digest', 'other one')
    equal(check('program', 'content', text, 'root'), 'bad signature',
          'content twice')
    equal(check('apart', 'changed', text, 'root'), 'bad signature',
          'a signature for something else')

    out = run('./check', 'damage', 'program', '-', text, 'root.der').split()
    equal(out.pop(), 'done', 'end')
    assert 'cut' not in out, out
    signed = [inner]
    for name in 'signer', 'middle':
        with open(t.path(name + '.der'), 'rb') as f:
            signed.append(f.read())
    signed.append(data[-256:])
    for part in signed:
        at = data.index(part)
        bad = [x for x in out if at <= int(x) < at + len(part)]
        assert not bad, 'changes at %s do not matter' % bad


@case('available', 'mac')
def test_available(t):
    """The hash table of the firmware is not free memory."""
    with t.boot() as c:
        ram = cells(prop(c, '/memory', 'reg'))
        free = cells(prop(c, '/memory', 'available'))
        width = len(ram)
        assert free and len(free) % width == 0, free
        top = ram[-2] + ram[-1]
        size = 0x40000 if 'g5' in t.machine.name else 0x10000
        table = min(top, 0x10000000) - 0x200000
        for i in range(0, len(free), width):
            start = free[i + width - 2]
            end = start + free[i + width - 1]
            assert end <= top, '%#x-%#x is above the RAM' % (start, end)
            assert end <= table or start >= table + size, \
                'hash table at %#x is in %#x-%#x' % (table, start, end)


@case('mac-numbers', 'mac')
def test_mac_numbers(t):
    with t.boot() as c:
        out = c.command('printenv load-base')
        assert '0x4000000' in out, out
        equal(number(c, 'load-base'), 0x4000000, 'load-base')
        c.command('setenv load-base 4194304')
        equal(number(c, 'load-base'), 0x400000, 'load-base')


SPARC_CPUS = {
    # name, d-cache and i-cache lines, or sizes on sparc64
    'sparc32': (['-M', 'SS-20', '-smp', '2'], 'TI,TMS390Z55', [8, 9],
                {'dcache-nlines': 0x80, 'icache-nlines': 0x40,
                 'mmu-nctx': 0x10000}),
    'sparc64': (['-cpu', 'TI-UltraSparc-II'], 'SUNW,UltraSPARC-II', [0],
                {'dcache-size': 0x4000, 'icache-size': 0x4000,
                 'icache-line-size': 0x20, 'ecache-size': 0x100000}),
}


@case('sparc-cpus', 'sparc')
def test_sparc_cpus(t):
    """The properties of the CPUs fit the CPU type and number."""
    if t.machine.target not in SPARC_CPUS:
        raise Skip('only one CPU')
    args, name, numbers, props = SPARC_CPUS[t.machine.target]
    number_prop = 'mid' if t.machine.target == 'sparc32' else 'upa-portid'
    if t.machine.name in ('sparc64-schizo', 'sparc64-tomatillo'):
        # The older CPUs cannot reach the addresses of these bridges
        args, name, props = [], 'SUNW,UltraSPARC-III', {}
        number_prop = 'portid'
    if t.machine.name == 'sparc32-ss1000':
        args, numbers, number_prop = ['-smp', '2'], [0, 1], 'cpu-id'
    with t.boot(args) as c:
        words = c.command('show-devs', 60).split()
        nodes = [n for n in words
                 if re.match(r'(/cpu-unit@[^/]*)?/' + name, n)]
        equal(len(nodes), len(numbers), 'CPUs')
        # Unit addresses do not tell the nodes apart, so walk the children
        out = c.command('hex 0 begin " cpu" iterate-device-type ?dup while '
                        '" %s" 2 pick get-package-property 0= if '
                        'decode-int ." =" u. 2drop then repeat' % number_prop)
        equal(sorted(int(x, 16) for x in re.findall(r'=([0-9A-F]+)', out)),
              numbers, number_prop)
        for key, value in props.items():
            equal(cells(prop(c, nodes[0], key)), [value], key)


@case('sparc-cache-coherence', 'sparc',
      params=lambda m: {'sparc32-ss5': ('SS-5', 'SS-4', 'LX', 'SS-10', 'SS-20'),
                        'ss5-rom': ('SS-5',)}.get(m.name, ()))
def test_sparc_cache_coherence(t, machine):
    """Only the machines with MBus modules keep their caches coherent.

    The NEXTSTEP kernel does not flush the cache if the property is there,
    whatever its value is."""
    with t.boot(['-M', machine]) as c:
        nodes = [n for n in c.command('show-devs', 60).split()
                 if re.match(r'/(iommu|[A-Z]+,[A-Z0-9]+)(@[0-9a-f,]+)?$', n)]
        equal(len(nodes), 2, 'the CPU and the IOMMU')
        for node in nodes:
            out = c.command('" %s" find-package drop " cache-coherence?" '
                            'rot get-package-property 0= if 2drop ." found" '
                            'else ." none" then' % node)
            found = out.split('then')[-1]
            expect = 'found' if machine in ('SS-10', 'SS-20') else 'none'
            assert expect in found, (node, out)


@case('sparc-mid', 'sparc',
      params=lambda m: {'sparc32-ss5': ('SS-5', 'SS-4', 'LX', 'SS-10', 'SS-20'),
                        'ss5-rom': ('SS-5',)}.get(m.name, ()))
def test_sparc_mid(t, machine):
    """Only CPUs on an MBus have a module number, the first one is 8. Solaris
    writes behind a table of four CPUs for numbers other than 8 to 11."""
    with t.boot(['-M', machine]) as c:
        out = c.command('hex 0 " cpu" iterate-device-type " mid" rot '
                        'get-package-property if ." none" else '
                        'decode-int ." =" u. 2drop then')
        expect = '=8 ' if machine in ('SS-10', 'SS-20') else 'none'
        assert expect in out.split('then')[-1], out


@case('sparc-keyboard-speed', 'sparc',
      params=lambda m: {'sparc32-ss5': ('SS-5', 'SS-20'),
                        'ss5-rom': ('SS-5',)}.get(m.name, ()))
def test_sparc_keyboard_speed(t, machine):
    """Opening the keyboard sets up its line completely, for 1200 baud. QEMU
    takes the keys with any settings, so look at the registers."""
    with t.boot(['-M', machine, '-trace', 'escc_mem_writeb_ctrl']) as c:
        out = c.command('" keyboard" open-dev drop')
        regs = {int(reg): int(value, 16) for reg, value in
                re.findall(r'reg\[(\d+)\] = 0x([0-9a-f]+)', out)}
        want = {3: 0xc1, 4: 0x44, 5: 0xea, 9: 0x80, 11: 0x50, 12: 126,
                13: 0, 14: 3}
        equal({reg: regs.get(reg) for reg in want}, want, 'registers')


@case('sparc-power-key', 'sparc',
      params=lambda m: m.name == 'ss5-rom' and
      ('SS-5',) or ())
def test_sparc_power_key(t, machine):
    """The power key of a Sun keyboard switches the machine off at the prompt,
    and does nothing while a program reads the keys. QEMU does not have this
    key. Its keyboard answers to a question for its layout with fe and the
    layout, so choose the code of the key, 30, for that. The keyboard does not
    answer with the option -nographic."""
    path = os.path.join(t.dir, 'mon')
    with t.boot(['-M', machine, '-global', 'escc.chnA-sunkbd-layout=0x30',
                 '-display', 'none', '-prom-env', 'output-device=ttya',
                 '-prom-env', 'input-device=ttya',
                 '-monitor', 'unix:%s,server=on,wait=off' % path],
                without=['-nographic']) as c, \
            socket.socket(socket.AF_UNIX) as monitor:
        monitor.connect(path)
        c.command('" keyboard,ttya" input')
        c.command('" /obio/zs@0,0" find-package drop " address" rot '
                  'get-package-property drop decode-int nip nip value zs')
        c.command(': power-code 0f zs 6 + rb! ;')
        c.command(': typed ( ms -- char ) get-msecs + begin '
                  'key? if drop key exit then '
                  'dup get-msecs - 0< until drop 0 ;')
        c.send('power-code d# 5000 typed ." got " .')
        time.sleep(0.5)
        monitor.sendall(b'sendkey a\n')
        c.wait(re.compile(rb'got 61'), 10)
        equal(number(c, '1 2 +'), 3, 'prompt after the program')
        c.send('power-code')
        c.wait_exit(10)


@case('sparc-client', 'sparc', params=lambda m: (1, 2)
      if m.target == 'sparc32' else ())
def test_sparc_client(t, cpus):
    """A kernel can call the firmware with page tables of its own, even if they
    do not have the memory of the Forth system."""
    path = t.path('client')
    with open(path, 'wb') as f:
        f.write(image.sparc32_client())
    args = ['-kernel', path, '-smp', str(cpus)]
    if t.machine.name == 'sparc32-ss5' and cpus > 1:
        args += ['-M', 'SS-20']
    with t.boot(args) as c:
        c.send('boot')
        c.wait(re.compile(rb'own tables.*\|end\|'), 20)
        words = re.search(r'own tables.*', c.text()).group().split('|')
        assert words[1] and words[1].isprintable(), words
        assert words[3], words
        # Linux does not expect our interrupts any more on a sun4d machine
        ticks = 'no ticks' if t.machine.name == 'sparc32-ss1000' else 'ticks'
        equal(words[-4:-1], ['123 ', ticks, 'end'], 'output')
        # Then it stops, like a kernel after Stop-A
        c.wait(re.compile(rb"Type 'go' to resume"), 10)
        assert '5' in c.command('2 3 + .')
        c.send('go')
        c.wait(re.compile(rb'back\|'), 10)


@case('sparc-has-word', 'sparc')
def test_sparc_has_word(t):
    """Solaris asks with a line of Forth if the firmware has a word power-off,
    and only then uses it to switch the machine off."""
    if t.machine.target == 'sparc64':
        raise Skip('no romvec')
    with t.boot() as c:
        c.command('variable found')
        for word, there in ('power-off', True), ('power-offx', False):
            # "(22) is a quotation mark in a string
            out = c.command('5 found ! found " p"(22) %s"(22) find nip swap !" '
                            'romvec-eval' % word)
            assert 'undefined' not in out, out
            equal(number(c, 'found @ 0<> negate'), int(there), word)
        c.command(': name p" abc" ;')
        equal(number(c, 'name c@'), 3, 'length in a new word')
        assert 'abc' in c.command('name count type')


@case('sparc-client-again', 'sparc')
def test_sparc_client_again(t):
    """A program that fails in a word of the firmware does not keep the next
    one from starting. The numbers it sends are in hex, also if the user has
    chosen decimal at the prompt."""
    if t.machine.target != 'sparc32':
        raise Skip('no option -kernel')
    path = t.path('client')
    with open(path, 'wb') as f:
        f.write(image.sparc32_client(image.BAD_CLIENT))
    with t.boot(['-kernel', path]) as c:
        c.command('decimal')
        for _ in range(3):
            out = c.command('boot', 20)
            assert 'in hex|' in out and 'not-a-word' in out, out
        assert '16' in c.command('h# 10 .')


@case('sparc-client-halt', 'sparc',
      params=lambda m: ('HALT_CLIENT',) +
      (('RESET_HALT_CLIENT',) if m.name != 'sparc32-ss1000' else ()) +
      (('CLOCK_HALT_CLIENT',) if m.name == 'sparc32-ss5' else ()))
def test_sparc_client_halt(t, client):
    """The prompt is back after a kernel has ended with the call halt, like
    after "init 0" of Solaris. The next program needs a reset.
    The console works even if the kernel has turned off the serial chips, and
    the clock and the disks even if it has stopped the timer."""
    if t.machine.target != 'sparc32':
        raise Skip('no option -kernel')
    path = t.path('client')
    with open(path, 'wb') as f:
        f.write(image.sparc32_client(getattr(image, client)))
    with t.boot(['-kernel', path], reset=True) as c:
        assert 'Program terminated' in c.command('boot', 20)
        assert '5' in c.command('2 3 + .')
        if client == 'CLOCK_HALT_CLIENT':
            assert '7' in c.command('100 ms 3 4 + .', 5)
            assert 'Target 2' in c.command('probe-scsi', 20)
        for line in 'boot', 'go':
            out = c.command(line, 20)
            assert 'Type reset-all' in out, out
            assert 'terminated' not in out, out
        start = len(c.log)
        c.send('reset-all')
        c.wait(re.compile(rb'(?s)OpenBIOS.*[\r\n]0 > $'), 30, start)


@case('pack')
def test_pack(t):
    """There is a 0 behind a packed string, as the FCode of the cgsix needs it
    to find the end of a number. 255 characters have no room for it."""
    with t.boot() as c:
        c.command('hex 110 alloc-mem value buf  buf 110 55 fill')
        c.command(': show buf 8 bounds do i c@ . loop ;')
        assert '3 61 62 63 0 55 55 55' in c.command('" abc" buf pack drop show')
        assert '1 7a 0 63 0 55' in c.command('" z" buf pack drop show').lower()
        assert '0 0 0 63' in c.command('buf 0 buf pack drop show')
        c.command('110 alloc-mem value src  src 110 41 fill')
        assert number(c, 'src ff buf pack buf = 1 and') == 1
        assert number(c, 'buf c@') == 0xff
        assert number(c, 'buf ff + c@') == 0x41
        assert number(c, 'buf 100 + c@') == 0x55


@case('fcode-module-memory')
def test_fcode_module_memory(t):
    """The memory of an unpacked module is free again when nobody needs it,
    but not before."""
    with t.boot() as c:
        if 'deblocker' not in c.command('.fcode-modules'):
            raise Skip('no module deblocker')
        c.command('0 value m1  0 value m2')
        c.command(': get " deblocker" find-fcode-module 0= abort" none" drop ;')
        c.command('get to m1  get to m2')
        first = number(c, 'm1 c@')
        assert number(c, 'm1 m2 = 1 and') == 1
        c.command('m1 release-fcode-module')
        assert number(c, 'm2 c@') == first
        assert number(c, 'get m2 = 1 and') == 1
        c.command('m2 release-fcode-module  m2 release-fcode-module')
        # Much more than there is, if it would not come back
        c.command(': many d# 20000 0 do get release-fcode-module loop ;')
        c.command('many', 50)
        assert number(c, 'get c@') == first


@case('sparc-client-setprop', 'sparc')
def test_sparc_client_setprop(t):
    """A kernel can change a setting, as with "eeprom" in Solaris. It is still
    there after a reset. Other properties can be changed, too."""
    if t.machine.target == 'sparc64':
        raise Skip('no romvec')
    if t.machine.target != 'sparc32':
        # No option -kernel, but the word has to be there for the C code
        with t.boot() as c:
            c.command('device-end')
            out = c.command('" fromprog" " boot-file" " /options" '
                            'find-package drop client-setprop .')
            assert '-1' in out, out
            assert 'fromprog' in c.command('boot-file type')
        return
    path = t.path('client')
    with open(path, 'wb') as f:
        f.write(image.sparc32_client(image.SETPROP_CLIENT))
    data = '%x' % image.SETPROP_DATA
    with t.boot(['-kernel', path], reset=True) as c:
        # No node is active when a real kernel calls
        c.command('hex device-end')
        assert "Type 'go'" in c.command('boot', 20)
        for node, result in (('" /options"', '9'), ('" /aliases"', '9'),
                             ('" /none"', 'ffffffff')):
            c.command('%s find-package 0= if 0 then %s !' % (node, data))
            c.command('go', 20)
            assert result in c.command('%s 4 + @ u.' % data).lower(), node
        assert 'fromprog' in c.command('boot-file type')
        assert 'fromprog' in c.command('dev /aliases .properties device-end')
        start = len(c.log)
        c.send('reset-all')
        c.wait(re.compile(rb'(?s)OpenBIOS.*[\r\n]0 > $'), 30, start)
        assert 'fromprog' in c.command('boot-file type')


@case('sparc-version', 'sparc')
def test_sparc_version(t):
    """A running system can read the version of the firmware from the tree"""
    if t.machine.target == 'sparc64':
        raise Skip('kernels for sparc64 need a version like the one of a Sun')
    with t.boot() as c:
        out = c.command('dev /openprom .properties device-end')
        assert re.search(r'version\s+"?OpenBIOS v[\d.]+ \(\d{4}-', out), out


@case('sparc-client-sync', 'sparc')
def test_sparc_client_sync(t):
    """The command sync calls the function that a kernel has left for it,
    with the page tables and the global registers of the kernel."""
    if t.machine.target != 'sparc32':
        raise Skip('no option -kernel')
    path = t.path('client')
    with open(path, 'wb') as f:
        f.write(image.sparc32_client(image.SYNC_CLIENT))
    with t.boot(['-kernel', path]) as c:
        assert 'Aborted' in c.command('sync')
        assert "Type 'go'" in c.command('boot', 20)
        for _ in range(2):
            out = c.command('sync')
            assert 'Ksync' in out, out
        assert '5' in c.command('2 3 + .')
        assert 'Program terminated' in c.command('go', 20)
        assert 'Aborted' in c.command('sync')


@case('sparc-large-map', 'sparc',
      params=lambda m: ('SS-5',)
      if m.name in ('sparc32-ss5', 'ss5-rom') else ())
def test_sparc_large_map(t, machine):
    """The memory of a large display, such as the S24, is not in the addresses
    below the image. Solaris 2.6 panics if it finds mappings there."""
    with t.boot(['-M', machine]) as c:
        c.command('0 value bus " /iommu/sbus" open-dev to bus')
        c.command(': large 0 3 400000 " map-in" bus $call-method ;')
        found = [number(c, 'large') % (1 << 32) for _ in range(3)]
        for address in found:
            assert 0xd0800000 <= address < 0xd2000000, hex(address)
        equal(len(set(found)), 3, 'addresses')
        c.command('%x 400000 " map-out" bus $call-method' % found[1])
        equal(number(c, 'large') % (1 << 32), found[1], 'free again')


@case('sparc-screen-kept', 'sparc',
      params=lambda m: ('SS-5',)
      if m.name in ('sparc32-ss5', 'ss5-rom') else ())
def test_sparc_screen_kept(t, machine):
    """The display stays open if the output goes to the serial port, because
    drivers turn off the picture when it is closed."""
    with t.boot(['-M', machine]) as c:
        c.command('variable closed  0 closed !')
        c.command('" screen" find-device')
        c.command(': close 1 closed +! ;')
        c.command('device-end')
        c.command('0 value first  0 value second')
        c.command('" screen" output stdout @ to first '
                  '" ttya" output '
                  '" screen" output stdout @ to second " ttya" output')
        equal(number(c, 'closed @'), 0, 'calls of close')
        equal(number(c, 'first second = first 0<> and 1 and'), 1,
              'same instance')
        # With two instances, one of them is closed
        c.command('" screen" output " screen" output " ttya" output')
        equal(number(c, 'closed @'), 1, 'calls of close')


# What the machines have on their boards, and where
SBUS_DEVICES = {
    'SS-5': 'espdma@5,8400000 ledma@5,8400010 SUNW,tcx@3,800000 '
            'SUNW,CS4231@4,c000000 power-management@4,a000000',
    'SS-4': 'espdma@4,8400000 ledma@4,8400010 SUNW,tcx@2,800000 '
            'SUNW,CS4231@3,c000000 power-management@3,a000000',
    'LX': 'espdma@4,8400000 ledma@4,8400010 SUNW,tcx@2,800000',
    'Voyager': 'espdma@4,8400000 ledma@4,8400010 SUNW,tcx@2,800000 '
               'SUNW,pmc@4,1300000',
    'SS-10': 'espdma@f,400000 ledma@f,400010 SUNW,tcx@2,800000',
    'SS-20': 'espdma@f,400000 ledma@f,400010 SUNW,tcx@2,800000',
    'SS-600MP': 'ledma@f,81010 SUNW,tcx@2,800000 dma@f,81000',
}


@case('sparc-sbus-devices', 'sparc',
      params=lambda m: {'sparc32-ss5': tuple(SBUS_DEVICES),
                        'ss5-rom': ('SS-5',)}.get(m.name, ()))
def test_sparc_sbus_devices(t, machine):
    """Each machine has its own devices on SBus, at its own slot numbers, and
    none of another machine."""
    with t.boot(['-M', machine]) as c:
        out = c.command('dev /iommu/sbus ls')
        found = re.findall(r'^[0-9A-Fa-f]{8} (\S+)', out, re.M)
        # QEMU has these only in some versions
        found = [n for n in found if not re.match('SUNW,(DBRIe|bpp)@', n)]
        equal(sorted(found), sorted(SBUS_DEVICES[machine].split()), 'devices')
        if machine == 'SS-5':
            out = c.command('dev SUNW,CS4231 " intr" active-package '
                            'get-package-property drop decode-int .h 2drop')
            assert '39 ' in out, out


@case('esp-units', 'sparc',
      params=lambda m: ('scsi',) if m.name in ('sparc32-ss5', 'ss5-rom')
      else ())
def test_esp_units(t, _):
    """Logical units, writing, and another try after an error."""
    args = []
    for n, (target, unit) in enumerate(((3, 0), (1, 0), (1, 2), (5, 0))):
        path = t.path('disk%d' % n)
        with open(path, 'wb') as f:
            f.write(bytes(5 * 512) + b'disk %d' % n + bytes((1 << 20) - 2566))
        if target == 5:
            conf = t.path('errors')
            with open(conf, 'w') as f:
                f.write('[inject-error]\nevent = "read_aio"\nerrno = "5"\n'
                        'once = "on"\nsector = "5"\n')
            path = 'blkdebug:%s:%s' % (conf, path)
        args += ['-drive', 'if=none,id=d%d,format=raw,file=%s' % (n, path),
                 '-device', 'scsi-hd,drive=d%d,scsi-id=%d,lun=%d'
                 % (n, target, unit)]
    args += ['-device', 'scsi-cd,scsi-id=6']
    esp = '/iommu/sbus/espdma/esp'
    with t.boot(args) as c:
        out = c.command('dev %s ls' % esp)
        equal(sorted(re.findall(r'(sd@\S+)', out)),
              ['sd@1,0', 'sd@1,2', 'sd@3,0', 'sd@5,0', 'sd@6,0'], 'nodes')
        c.command('hex 0 value ih 0 value buf 1000 alloc-mem to buf')
        c.command(': sel ( $ -- ) open-dev to ih ; '
                  ': rd buf 200 erase buf swap 1 " read-blocks" ih '
                  '$call-method . buf 6 type ;')
        for unit, n in ('1,0', 1), ('1,2', 2), ('3,0', 0), ('5,0', 3):
            c.command('" %s/sd@%s" sel' % (esp, unit))
            out = c.command('5 rd')
            assert '1 disk %d' % n in out, out
            c.command('ih close-dev')
        # No medium
        assert '0 0 ' in c.command('" %s/sd@6,0" open-dev . depth .' % esp, 10)
        c.command('" %s/sd@1,2" sel' % esp)
        c.command('" hello " buf swap move')
        out = c.command('buf 7 2 " write-blocks" ih $call-method . 7 rd')
        assert '2 1 hello' in out, out
        out = c.command('fffffff rd')
        assert '0 ' in out.split('rd')[-1], out
        c.command('ih close-dev')
    with open(t.path('disk2'), 'rb') as f:
        f.seek(7 * 512)
        equal(f.read(6), b'hello ', 'data on the disk')


@case('esp-commands', 'sparc',
      params=lambda m: ('scsi',) if m.name in ('sparc32-ss5', 'ss5-rom')
      else ())
def test_esp_commands(t, _):
    """SCSI commands as in the recommended practice for SCSI-3."""
    path = t.path('disk')
    with open(path, 'wb') as f:
        f.write(bytes(1 << 20))
    with t.boot(['-drive', 'if=none,id=d,format=raw,file=' + path, '-device',
                 'scsi-hd,drive=d,scsi-id=3']) as c:
        def run(line):
            return ' '.join(c.command(line).split())

        c.command('hex 0 value ih " /iommu/sbus/espdma/esp" open-dev to ih')
        c.command(': m ih $call-method ; '
                  'create inq 12 c, 0 c, 0 c, 0 c, 24 c, 0 c, '
                  'create tur 6 allot tur 6 erase '
                  'create bad f8 c, 0 c, 0 c, 0 c, 0 c, 0 c,')
        c.command('0 value buf 100 " dma-alloc" m to buf 0 3 " set-address" m')
        out = run('24 inq 6 " short-data-command" m . 8 + 1c type depth .')
        assert re.search(r'0 QEMU .*0 ', out), out
        out = run('buf 24 -1 inq 6 " execute-command" m . . '
                        'buf 8 + 1c type depth .')
        assert re.search(r'0 0 QEMU .*0 ', out), out
        out = run('buf 24 -1 inq 6 3 " retry-command" m . depth .')
        assert out.startswith('0 0 '), out
        out = run('tur " no-data-command" m . depth .')
        assert out.startswith('0 0 '), out
        # Illegal request: status 2, and the sense data has the key 5
        out = run('0 0 0 bad 6 3 " retry-command" m . . 2+ c@ . depth .')
        assert out.startswith('2 0 5 0 '), out
        out = run('0 0 0 bad 6 " execute-command" m . . depth .')
        assert out.startswith('0 2 0 '), out
        # Nobody there
        c.command('0 4 " set-address" m')
        out = run('buf 24 -1 inq 6 3 " retry-command" m . 0<> . depth .')
        assert out.startswith('-1 -1 0 '), out
        out = run('tur " no-data-command" m 0<> . depth .')
        assert out.startswith('-1 0 '), out


def tape_image(path, files):
    """Tape files of records, in the format of SIMH."""
    with open(path, 'wb') as f:
        for records in files:
            for r in records:
                f.write(struct.pack('<I', len(r)) + r +
                        struct.pack('<I', len(r)))
            f.write(bytes(4))


def tape_files(path):
    with open(path, 'rb') as f:
        data = f.read()
    files = [[]]
    while data:
        n = struct.unpack('<I', data[:4])[0]
        if n:
            files[-1].append(data[4:4 + n])
            data = data[8 + n:]
        else:
            files.append([])
            data = data[4:]
    return files[:-1]


@case('scsi-tape', 'sparc',
      params=lambda m: ('any-length', '512')
      if m.name in ('sparc32-ss5', 'ss5-rom') else ())
def test_scsi_tape(t, kind):
    """Read, write and boot from tape."""
    known = subprocess.run([t.machine.command('')[0], '-device', 'help'],
                           stdout=subprocess.PIPE, text=True).stdout
    if '"scsi-tape"' not in known:
        raise Skip('this version of QEMU has no tape drive')
    path = t.path('tape')
    text = b''.join(b'%5d ' % n for n in range(4000))
    fixed = kind == '512'
    if fixed:
        text = text[:46 * 512]
        size = [512] * 46
    else:
        size = [10240, 7, 4000, len(text) - 14247]
    records, rest = [], text
    for n in size:
        records.append(rest[:n])
        rest = rest[n:]
    program = b': hi ." from the tape" cr ; hi'
    program = b'\\ Forth\n' + program + bytes(0)
    program += b' ' * (-len(program) % 512)
    tape_image(path, [[b'first'.ljust(512)], records, [program]])
    node = '/iommu/sbus/espdma/esp/st@4,0'
    with t.boot(['-device', 'scsi-tape,scsi-id=4,file=%s%s' %
                 (path, ',blocksize=512' if fixed else '')]) as c:
        def run(line):
            return ' '.join(c.command(line, 20).split())

        assert node in run('devalias tape')
        c.command('hex 0 value ih : m ih $call-method ; '
                  '10000 alloc-mem value buf')
        c.command('" tape:1" open-dev to ih')
        # A few bytes, and then more than one record
        assert run('buf 3 " read" m . buf c " read" m . buf c type') \
            .startswith('3 C ' + ' '.join(text[3:15].decode().split()))
        assert run('buf 10000 " read" m .').startswith('%X ' % (len(text) - 15))
        assert run('buf 10 " read" m .').startswith('0 ')
        # Back in the same file, forward, and to another one
        for offset in 60, 12000, 6:
            out = run('%x 1 " seek" m . buf 5 " read" m . buf 5 type' % offset)
            equal(out.split()[:3], ['0', '5', '%d' % (offset // 6)], 'seek')
        assert run('0 0 " seek" m . buf 5 " read" m . buf 5 type') \
            .startswith('0 5 first')
        # Behind the end
        assert not run('0 9 " seek" m .').startswith('0 ')
        assert run('buf 5 " read" m . ih close-dev depth .').split()[1] == '0'
        out = run('boot tape:2')
        assert 'from the tape' in out, out
        # Write a file behind the first one
        c.command('" tape:1" open-dev to ih buf 10000 ascii x fill')
        assert run('buf 3000 " write" m . buf 5 " write" m . ih close-dev '
                   'depth .').startswith('3000 5 0 ')
    files = tape_files(path)
    equal(len(files), 2, 'number of files')
    equal(b''.join(files[1]), b'x' * (0x3005) + bytes(0x1fb if fixed else 0),
          'what was written')


@case('sparc-serial-settings', 'sparc')
def test_sparc_serial_settings(t):
    """Each serial port has its own settings. A kernel finds some of them in
    the node of the ports."""
    if t.machine.name != 'sparc32-ss5':
        raise Skip('one machine is enough')
    log = t.path('escc.log')
    args = ['-serial', 'null', '-D', log, '-trace', 'escc_update_parameters']
    with t.boot(args) as c:
        for mode, line in (('1200,7,e,2,-', 'speed=1200 parity=E data=7 stop=2'),
                           ('4800,8,o,1,-', 'speed=4800 parity=O data=8 stop=1'),
                           ('9600,8,n,1,-', 'speed=9600 parity=N data=8 stop=1')):
            c.command('setenv ttyb-mode ' + mode)
            assert c.command('" ttyb" open-dev dup . close-dev').split()[0] != '0'
            with open(log) as f:
                last = f.read().splitlines()[-1]
            assert 'channel b: ' + line in last, last
        show = 'tty-properties dev ttya .properties device-end'
        out = c.command(show)
        assert 'port-a-ignore-cd' in out and 'port-b-ignore-cd' in out, out
        assert 'rts-dtr-off' not in out, out
        c.command('setenv ttya-ignore-cd false')
        c.command('setenv ttyb-rts-dtr-off true')
        out = c.command(show)
        assert 'port-a-ignore-cd' not in out and 'port-b-ignore-cd' in out, out
        assert 'port-b-rts-dtr-off' in out, out
        assert 'port-a-rts-dtr-off' not in out, out


@case('sparc-net-connector', 'sparc')
def test_sparc_net_connector(t):
    """The user can choose the connector of the Ethernet controller, and a
    kernel sees which one was used, and the address."""
    if t.machine.name not in ('sparc32-ss5', 'ss5-rom'):
        raise Skip('one machine is enough')
    with t.boot(['-nic', 'user']) as c:
        for name in 'tpe', 'aui':
            out = c.command('dhcp net-' + name, 20)
            assert 'Address 10.0.2.15' in out, out
            out = c.command('dev /iommu/sbus/ledma .properties device-end')
            assert re.search(r'cable-selection +"%s"' % name, out), out
        out = c.command('dev net .properties device-end')
        assert re.search(r'mac-address .*52 54 00 12 34 56', out), out
        start = len(c.log)
        c.send('watch-net')
        c.wait(re.compile(rb'Any key ends this'), 10, start)
        c.send('')
        c.wait(re.compile(rb'[\r\n]0 > $'), 10, start)
        equal(c.command('3 4 + .').split()[0], '7', 'prompt after watch-net')


@case('sparc-floppy-eject', 'sparc')
def test_sparc_floppy_eject(t):
    """The motor that ejects the disk is turned on, and off again."""
    if t.machine.name not in ('sparc32-ss5', 'ss5-rom'):
        raise Skip('one machine is enough')
    log = t.path('fdc.log')
    with t.boot(['-D', log, '-trace', 'fdc_ioport_write']) as c:
        c.command('eject floppy')
        with open(log) as f:
            dor = [int(m.group(1), 16) for m in re.finditer(
                r'reg 0x0?2 val 0x([0-9a-f]+)', f.read())]
    eject = [i for i, val in enumerate(dor) if val & 0x80]
    assert eject and not dor[eject[-1] + 1] & 0x80, dor


@case('pci-map-out', 'pci', 'sparc')
def test_pci_map_out(t):
    """A released mapping of a PCI device is gone, and its addresses are used
    again. A second mapping of the same device stays."""
    with t.boot() as c:
        c.command('hex 0 value a 0 value b dev /pci " /pci" open-dev to my-self')
        c.command(': m 0 0 2000000 2000 " map-in" my-self $call-method ;')
        c.command(': u 2000 " map-out" my-self $call-method ;')
        c.command(': there? " translate" " /virtual-memory" open-dev '
                  'dup >r $call-method r> close-dev '
                  'if 3drop true else false then ;')
        c.command('m to a m to b')
        out = c.command('a b <> . a there? . b there? .')
        equal(out.split()[:3], ['-1'] * 3, 'two mappings')
        out = c.command('a u a there? . b there? .')
        equal(out.split()[:2], ['0', '-1'], 'one mapping left')
        out = c.command('m a = . a u a u b u b there? . depth .')
        equal(out.split()[:3], ['-1', '0', '0'], 'the same address again')
        out = c.command(': many 4000 0 do m u loop ; many m a = .', 30)
        assert '-1' in out, out


@case('sparc-late-disk', 'sparc',
      params=lambda m: ('boot', 'probe-scsi')
      if m.name in ('sparc32-ss5', 'ss5-rom') else ())
def test_sparc_late_disk(t, command):
    """A disk that is not in the device tree, because it was not ready when
    the firmware has started, is found later."""
    path = t.path('disk')
    with open(path, 'wb') as f:
        f.write(bytes(1 << 20))
    node = '/iommu/sbus/espdma/esp/sd@1,0'
    with t.boot(['-drive', 'file=%s,format=raw,if=none,id=late' % path,
                 '-device', 'scsi-hd,drive=late,scsi-id=1']) as c:
        find = '" %s" find-package if drop ." there" else ." gone" then' % node
        c.command('" %s" find-package drop delete-device' % node)
        assert 'gone' in c.command(find).split('then')[-1]
        c.command('%s %s' % (command, node if command == 'boot' else ''), 30)
        assert 'there' in c.command(find).split('then')[-1]
        assert node in c.command('devalias disk')


@case('see-base')
def test_see_base(t):
    """"see" does not change the number base."""
    with t.boot() as c:
        c.command('hex see dup see stdin', 20)
        assert ' 10 ' in c.command('d# 16 .').split(' .', 1)[-1]


@case('sparc-client-map', 'sparc')
def test_sparc_client_map(t):
    """The firmware chooses the address of a mapping if the kernel gives 0."""
    if t.machine.target != 'sparc32':
        raise Skip('no option -kernel')
    path = t.path('client')
    with open(path, 'wb') as f:
        f.write(image.sparc32_client(image.CLIENT_MAP))
    with t.boot(['-kernel', path]) as c:
        out = c.command('boot')
        virt, data = re.search(r'map (\w+) (\w+) \|', out).groups()
        assert int(virt, 16) >= 0x10000000, out
        equal(data.lower(), '9de3bfa0', 'the program at the new address')


@case('no-display', 'sparc')
def test_no_display(t):
    """Without a display the console is on the serial port."""
    with t.boot(['-vga', 'none', '-display', 'none'],
                without=['-nographic']) as c:
        out = c.command('printenv output-device')
        assert 'ttya' in out, out


def screendump(monitor, name):
    """A picture of the display, as (width, height, pixels)."""
    if os.path.exists(name):
        os.unlink(name)
    monitor.sendall(b'screendump %s\n' % name.encode())
    end = time.monotonic() + 10
    while time.monotonic() < end:
        time.sleep(0.2)
        try:
            with open(name, 'rb') as f:
                data = f.read()
        except FileNotFoundError:
            continue
        m = re.match(rb'P6\s+(\d+)\s+(\d+)\s+255\s', data)
        if m:
            width, height = int(m[1]), int(m[2])
            pixels = data[m.end():]
            if len(pixels) == width * height * 3:
                return width, height, pixels
    raise ConsoleError('no picture of the display')


@case('sbus-display', params=lambda m: ('tcx', 'cg3', 'cg3-1152x900',
                                        'bw2-1152x900', 'cg6-1280x1024')
      if m.name == 'sparc32-ss5' else ())
def test_sbus_display(t, param):
    """A display on SBus without FCode of its own gets the right driver."""
    card, _, size = param.partition('-')
    known = subprocess.run([t.machine.command('')[0], '-vga', 'help'],
                           stdout=subprocess.PIPE, text=True).stdout
    if card not in known.split():
        raise Skip('this version of QEMU does not have the card')
    for name in 'tcx', 'cgthree':
        with open(t.path('QEMU,%s.bin' % name), 'wb') as f:
            f.write(bytes(4))
    path = os.path.join(t.dir, 'mon')
    with t.boot(['-L', t.dir, '-g', size or '1024x768', '-vga', card,
                 '-display', 'none', '-chardev',
                 'socket,id=mon,server=on,wait=off,path=' + path,
                 '-mon', 'chardev=mon'], without=['-nographic'],
                prompt=False) as c, \
            socket.socket(socket.AF_UNIX) as monitor:
        c.wait(re.compile(rb'UUID'), 20)
        monitor.connect(path)
        # The banner is black on white
        end = time.monotonic() + 40
        while True:
            pixels = screendump(monitor, t.path('screen'))[2]
            if pixels[-3:] == b'\xff\xff\xff' and \
                    len(set(pixels)) > (1 if card == 'bw2' else 2):
                break
            assert 'Exception' not in c.text(), c.text()[-200:]
            assert time.monotonic() < end, 'nothing on the screen'
            time.sleep(.5)


@case('am7930', params=lambda m: ('ss600mp',) if m.name == 'sparc32-ss5'
      else ())
def test_am7930(t, param):
    """The sound chip of the 600MP plays what the driver writes."""
    path = t.path('sound.wav')
    args = ['-M', 'SS-600MP', '-audiodev', 'wav,id=snd,path=' + path,
            '-global', 'am7930.audiodev=snd']
    with t.boot(args) as c:
        if '/obio/audio' not in c.command('show-devs', 60):
            raise Skip('this version of QEMU does not have the chip')
        out = c.command('test /obio/audio', 20)
        assert 'ok.' in out, out
    with open(path, 'rb') as f:
        data = f.read()[44:]
    left = [s[0] for s in struct.iter_unpack('<hh', data[:len(data) & ~3])]
    assert max(left) > 4000 and min(left) < -4000, (min(left), max(left))
    # 0.2 seconds with 500 Hz
    periods = sum(a <= 0 < b for a, b in zip(left, left[1:]))
    assert 80 <= periods <= 110, periods


@case('two-consoles', 'sound')
def test_two_consoles(t):
    """The screen and the serial port show the same, and both can be used."""
    path = os.path.join(t.dir, 'mon')
    with t.boot(['-monitor', 'unix:%s,server=on,wait=off' % path]) as c, \
            socket.socket(socket.AF_UNIX) as monitor:
        monitor.connect(path)
        # A comma does not always start another device
        for name, first in (('screen,ttya', 'screen'),
                            ('ttya:9600,8,n,1', 'ttya:9600,8,n,1'),
                            ('/pci/pci8086,9d10@1c', '/pci/pci8086,9d10@1c'),
                            ('/pci8086,1/x,ttya', '/pci8086,1/x')):
            equal(c.command('" %s" (split-consoles) type 2drop' % name)
                  .replace(' ok', '').split()[-1], first, name)
        c.command('" keyboard,ttya" input')
        c.command('" screen,ttya" output')
        c.command('d# 100 ms')
        before = screendump(monitor, os.path.join(t.dir, 'before'))
        assert '1234' in c.command('d# 1230 4 + .d'), c.text()
        after = screendump(monitor, os.path.join(t.dir, 'after'))
        assert before != after, 'nothing new on the screen'
        # The first is the console for others
        assert '-1' in c.command('(stdout-display?) .'), c.text()
        # Type on the keyboard, and see it on the serial port
        start = len(c.log)
        for key in ('7', '7', 'spc', 'dot', 'ret'):
            monitor.sendall(b'sendkey %s\n' % key.encode())
            time.sleep(.2)
        end = time.time() + 10
        while '77 . 77' not in c.text(start) and time.time() < end:
            c._fill(.2)
        assert '77 . 77' in c.text(start), c.text(start)
        c.command('" ttya" input " ttya" output')
        equal(c.command('more-stdin @ more-stdout @ or .').split()[0], '0',
              'closed')
        equal(c.command('depth .').split()[0], '0', 'stack depth')


@case('menu-leave', params=lambda m: ('boot-menu', 'password-screen'))
def test_menu_leave(t, word):
    """The menu and the password screen leave the banner and the text about
    the help on the screen, and nothing on the stack."""
    with t.boot() as c:
        if 'yes' not in c.command('" screen" find-dev '
                                  '[if] drop ." y" ." es" [then]'):
            raise Skip('no display')
        if not has_menu(c):
            raise Skip('no boot menu')
        c.command('0 value lines 0 value helps '
                  ':noname helps 1+ to helps ; DIAG-initializer')
        # Not every machine has its serial console at ttya
        serial = c.command('output-device type')
        serial = re.search(r'(/\S+?|ttya) +ok', serial).group(1)
        start = len(c.log)
        c.send('" screen" output %s line# to lines " %s" output' %
               (word, serial))
        time.sleep(3)
        c.proc.stdin.write(b'\x1b' if word == 'boot-menu' else b'\r')
        c.wait(PROMPT, 20, start)
        assert number(c, 'lines') > 3, 'no banner'
        equal(number(c, 'helps'), 1, 'texts about the help')
        equal(number(c, 'depth'), 0, 'depth')


@case('password-prompt', 'efi', params=lambda m: ('screen', 'serial'))
def test_password_prompt(t, where):
    """With the password for changes, it has to be typed before the prompt
    appears. Esc goes to the boot menu instead, where the system that starts
    by itself needs no password, but another one does."""
    if 'virt' in t.machine.name:
        raise Skip('no display')
    disks = []
    for label in 'ONE', 'TWO':
        app = image.efi_app('x86_64', label + ' has started\r\n')
        esp = image.fat16({'EFI/BOOT/BOOTX64.EFI': app}, label=label)
        disks.append(image.gpt([(image.ESP, esp)]))
    args = t.disk(first_disk(t.machine)[0], disks[0])
    stick = os.path.join(t.dir, 'stick')
    with open(stick, 'wb') as f:
        f.write(disks[1])
    args += ['-device', 'qemu-xhci', '-drive',
             'if=none,id=stick,format=raw,file=' + stick,
             '-device', 'usb-storage,drive=stick']
    path = os.path.join(t.dir, 'mon')
    args += ['-monitor', 'unix:%s,server=on,wait=off' % path]
    with t.boot(args) as c, socket.socket(socket.AF_UNIX) as monitor:
        monitor.connect(path)
        monitor.settimeout(60)

        def picture():
            """What is on the screen"""
            name = os.path.join(t.dir, 'screen')
            monitor.sendall(b'screendump %s\ninfo name\n' % name.encode())
            answer = b''
            while not re.search(rb'info name.*\(qemu\) $', answer, re.S):
                answer += monitor.recv(4096)
            with open(name, 'rb') as f:
                return f.read()

        def run(*steps):
            """Send keys, and wait for a text after each, or for another
            picture that stays."""
            start = len(c.log)
            for keys, wanted in steps:
                here = len(c.log)
                before = last = None if wanted else picture()
                c.proc.stdin.write(keys)
                if wanted:
                    c.wait(re.compile(wanted), 30, here)
                    continue
                same = 0
                end = time.monotonic() + 60
                while same < 3:
                    assert time.monotonic() < end, 'the screen after %r' % keys
                    time.sleep(.3)
                    now = picture()
                    same = same + 1 if now == last != before else 0
                    last = now
            return c.text(start)

        c.command('s" secret" s" security-password" $setenv')
        serial = c.command('output-device type')
        serial = re.search(r'(/\S+?|ttya) +ok', serial).group(1)
        # "enter" is a command that needs the password as well
        c.command(': enter ( -- ) (security-reset) (security-prompt) '
                  '." entered" cr ;')
        c.command('s" command" s" security-mode" $setenv '
                  'true to security-verified?')
        if where == 'serial':
            out = run((b'enter\r', rb'Password: $'),
                      (b'wrong\r', rb'Incorrect password\.\s+Password: $'),
                      (b'\x1b', rb'Select \[1-'))
            order = {name: digit.encode() for digit, name in
                     re.findall(r'(\d) (ONE|TWO) ', out)}
            equal(sorted(order), ['ONE', 'TWO'], 'systems in the menu')
            out = run((order['TWO'], rb'Password: $'),
                      (b'\x1b', rb'Select \[1-'),
                      (order['ONE'], rb'ONE has started[^!]*any key'),
                      (b' ', rb'Select \[1-'),
                      (order['TWO'], rb'Password: $'),
                      (b'secret\r', rb'TWO has started[^!]*any key'),
                      (b' ', rb'Select \[1-'),
                      (b'q', rb'entered'))
            assert out.count('Password:') == 2, out
        else:
            # The menu, and back to the question, which wants the password
            run((b'" screen" output enter " %s" output '
                 b'security-verified? .\r' % serial.encode(), None),
                (b'nonsense\r', None), (b'\x1b', None), (b'\x1b', None),
                (b'secret\r', PROMPT.pattern))
            equal(number(c, 'security-#badlogins'), 1, 'wrong passwords')
            equal(number(c, 'depth'), 0, 'depth')


@case('password-first', 'efi')
def test_password_first(t):
    """The system starts after the first question for the password."""
    if 'virt' in t.machine.name:
        raise Skip('no display')
    app = image.efi_app('x86_64', 'ONE has started\r\n')
    esp = image.fat16({'EFI/BOOT/BOOTX64.EFI': app}, label='ONE')
    disk = image.gpt([(image.ESP, esp)])
    with t.boot(t.disk(first_disk(t.machine)[0], disk)) as c:
        # Without the alias, it is not the system that needs no password
        c.command('dev /aliases " disk" delete-property device-end')
        c.command('s" secret" s" security-password" $setenv')
        c.command(': menu ( -- ) false to security-verified? boot-menu ;')
        c.command('s" command" s" security-mode" $setenv '
                  'true to security-verified?')
        for keys, wanted in ((b'menu\r', rb'Select \[1-'),
                             (b'1', rb'Password: $'),
                             (b'secret\r', rb'ONE has started[^!]*any key')):
            start = len(c.log)
            c.proc.stdin.write(keys)
            c.wait(re.compile(wanted), 30, start)


@case('setup-list')
def test_setup_list(t):
    """Without a display, setup is a list with numbers. A setting is changed
    there, and changed back."""
    with t.boot() as c:
        if not has_menu(c):
            raise Skip('no boot menu')

        def ask(keys):
            start = len(c.log)
            c.proc.stdin.write(keys)
            c.wait(re.compile(rb'Quit: $'), 20, start)
            return c.text(start)
        before = 'true' in c.command('printenv auto-boot?').split('=')[1]
        out = ask(b'setup\r')
        for word in ('Startup', 'Security', 'System', 'OpenBIOS v'):
            assert word in out, out
        assert re.search(r'1\. Start automatically +%s' %
                         ('On' if before else 'Off'), out), out
        out = ask(b'1')
        assert re.search(r'1\. Start automatically +%s' %
                         ('Off' if before else 'On'), out), out
        start = len(c.log)
        c.proc.stdin.write(b'q')
        c.wait(PROMPT, 20, start)
        out = c.command('printenv auto-boot?').split('=')[1]
        equal('true' in out, not before, 'auto-boot? afterwards')
        ask(b'setup\r')
        ask(b'1')
        start = len(c.log)
        c.proc.stdin.write(b'\x1b')
        c.wait(PROMPT, 20, start)
        equal(number(c, 'depth'), 0, 'depth')


@case('setup-screen')
def test_setup_screen(t):
    """The setup screen changes settings, sets a password, asks for it when
    it is entered again, and removes it."""
    with t.boot() as c:
        if 'yes' not in c.command('" screen" find-dev '
                                  '[if] drop ." y" ." es" [then]'):
            raise Skip('no display')
        if not has_menu(c):
            raise Skip('no boot menu')
        serial = c.command('output-device type')
        serial = re.search(r'(/\S+?|ttya) +ok', serial).group(1)

        def setup(*keys, after=''):
            start = len(c.log)
            c.send('(security-reset) " screen" output setup " %s" output '
                   '%s' % (serial, after))
            time.sleep(2)
            for key in keys:
                c.proc.stdin.write(key)
                time.sleep(0.3)
            c.wait(PROMPT, 20, start)

        right, down, enter, leave = b'\x1b[C', b'\x1b[B', b'\r', b'\x1b'
        before = number(c, 'auto-boot? 1 and')
        # System comes first, then Startup and Security
        setup(right, enter, leave)
        equal(number(c, 'auto-boot? 1 and'), 1 - before, 'auto-boot?')
        # Two different passwords are not accepted
        setup(right, right, enter, b'one\r', b'two\r', *[b''] * 8, leave)
        equal(number(c, 'security-password nip'), 0, 'length after a mistake')
        setup(right, right, enter, b'one\r', b'one\r', down, enter,
              leave)
        # The prompt asks as well
        start = len(c.log)
        c.send('security-password type')
        c.wait(re.compile(rb'Password: $'), 20, start)
        c.proc.stdin.write(b'one\r')
        c.wait(PROMPT, 20, start)
        assert 'one' in c.text(start), c.text(start)
        # With a password that is wrong, there is no way in
        setup(b'two\r', *[b''] * 2, leave,
              after='true to security-verified?')
        equal(number(c, 'security-#badlogins'), 1, 'wrong passwords')
        setup(b'one\r', right, right, down, down, enter, enter, leave)
        equal(number(c, 'security-password nip'), 0, 'length afterwards')
        equal(number(c, 'security-mode'), 0, 'mode afterwards')
        equal(number(c, 'depth'), 0, 'depth')


@case('setup-still', 'smbios')
def test_setup_still(t):
    """The list of settings is not drawn again when there is nowhere to go:
    lines over it, which are not from the menu, stay."""
    path = os.path.join(t.dir, 'mon')
    # Alarms go off while the menu waits, but not while it asks a mouse
    with t.boot(['-machine', 'i8042=off', '-monitor',
                 'unix:%s,server=on,wait=off' % path]) as c, \
            socket.socket(socket.AF_UNIX) as monitor:
        monitor.connect(path)
        serial = c.command('output-device type')
        serial = re.search(r'(/\S+?|ttya) +ok', serial).group(1)

        def picture(name='screen'):
            return screendump(monitor, os.path.join(t.dir, name))

        c.command('" screen" open-dev close-dev')
        # Every instance has a frame-buffer-adr of its own
        for name, prop_name in ('pixels', 'address'), ('line', 'linebytes'):
            c.command('dev screen " %s" active-package get-package-property '
                      'drop decode-int nip nip device-end value %s' %
                      (prop_name, name))
        # Draw when we ask for it, through a spare register of the serial port
        c.command(': mark 3ff ioc@ 5a = if 0 3ff ioc! '
                  'pixels line d# 200 * + line d# 100 * ff fill then ;')

        def settled():
            """The picture, when it has not changed for a while"""
            last, since = picture(), time.monotonic()
            end = since + 60
            while time.monotonic() < min(since + 2, end):
                time.sleep(.3)
                now = picture()
                if now != last:
                    last, since = now, time.monotonic()
            return last

        def has_lines(shown):
            width, _, pixels = shown
            lines = pixels[200 * width * 3:300 * width * 3]
            return lines == lines[:3] * (100 * width)

        # Up in the first row, and down in the last one
        for key, moves in ((b'\x1b[A', 1), (b'\x1b[B', 30)):
            start = len(c.log)
            c.send("' mark d# 100 alarm \" screen\" output setup \" %s\" "
                   "output ' mark 0 alarm" % serial)
            time.sleep(1.5)
            c.proc.stdin.write(b'\x1b[C')      # from System to Startup
            settled()
            for i in range(moves):
                c.proc.stdin.write(key)
                time.sleep(.1)
            settled()
            monitor.sendall(b'o /b 0x3ff 0x5a\n')
            end = time.monotonic() + 20
            while not has_lines(picture()):
                assert time.monotonic() < end, 'no lines drawn'
                time.sleep(.3)
            marked = settled()
            equal(has_lines(marked), True, 'lines drawn')
            c.proc.stdin.write(key)
            time.sleep(1)
            equal(settled() == marked, True, 'the same after %r' % key)
            c.proc.stdin.write(b'\x1b')
            c.wait(PROMPT, 20, start)


@case('display', params=lambda m: ('normal', '1280x1024', '1600x1200',
                                   '1800x1200', '1920x1080'))
def test_display(t, size):
    """What is written to the display can be seen there. The text is larger on
    a large screen, and so is the logo."""
    # The name of a socket has a limited length
    path = os.path.join(t.dir, 'mon')
    with t.boot(['-chardev', 'socket,id=mon,server=on,wait=off,path=' + path,
                 '-mon', 'chardev=mon']) as c:
        if 'yes' not in c.command('" screen" find-dev '
                                  '[if] drop ." y" ." es" [then]'):
            raise Skip('no display')
        c.command('" screen" open-dev value display')
        assert 'yes' in c.command('display [if] ." y" ." es" [then]')
        cell = 8 * 16
        if size != 'normal':
            width, height = map(int, size.split('x'))
            font = {1280: 10, 1600: 12, 1800: 14, 1920: 16}[width]
            if 'yes' not in c.command('" set-mode" display ihandle>phandle '
                                      'find-method [if] drop ." y" ." es" '
                                      '[then]'):
                raise Skip('one mode only')
            if not number(c, 'd# %d d# %d depth-bits " set-mode" display '
                             '$call-method' % (width, height)):
                raise Skip('no large mode')
            cell = 2 * font * font
            equal([number(c, w) for w in ('char-width', 'char-height',
                                          '(logo-scale)')],
                  [font, 2 * font + 1, 1 + (width >= 1600)],
                  'size of the text')
        bits = number(c, '0 ascii H >font char-height 1- fontbytes * bounds '
                      'do i c@ 8 0 do dup 1 and rot + swap 2/ loop drop loop')
        with socket.socket(socket.AF_UNIX) as monitor:
            monitor.connect(path)
            c.command('" "(0c)" " write" display $call-method drop')
            before = screendump(monitor, os.path.join(t.dir, 'before'))
            c.command('" %s" " write" display $call-method drop' % ('H' * 32))
            after = screendump(monitor, os.path.join(t.dir, 'after'))
    equal(after[:2], before[:2], 'size of the display')
    old, new = before[2], after[2]
    changed = sum(old[i:i + 3] != new[i:i + 3] for i in range(0, len(old), 3))
    # The cursor moves from the first to the last cell
    assert abs(changed - 32 * bits) <= 2 * cell, (changed, bits)


# PCI Bus Binding to Open Firmware, revision 2.1

PCI_NAMES = {                   # table 1, without the display classes
    0x0100: 'scsi', 0x0101: 'ide', 0x0102: 'fdc', 0x0103: 'ipi',
    0x0104: 'raid', 0x0200: 'ethernet', 0x0201: 'token-ring',
    0x0202: 'fddi', 0x0203: 'atm', 0x0400: 'video', 0x0401: 'sound',
    0x0500: 'memory', 0x0501: 'flash', 0x0600: 'host', 0x0601: 'isa',
    0x0602: 'eisa', 0x0603: 'mca', 0x0604: 'pci', 0x0605: 'pcmcia',
    0x0606: 'nubus', 0x0607: 'cardbus', 0x0700: 'serial',
    0x0701: 'parallel', 0x0800: 'interrupt-controller',
    0x0801: 'dma-controller', 0x0802: 'timer', 0x0803: 'rtc',
    0x0900: 'keyboard', 0x0901: 'pen', 0x0902: 'mouse', 0x0c00: 'firewire',
    0x0c01: 'access-bus', 0x0c02: 'ssa', 0x0c03: 'usb',
    0x0c04: 'fibre-channel',
}

PCI_METHODS = ('open close map-in map-out dma-alloc dma-free dma-map-in '
               'dma-map-out dma-sync probe-self decode-unit encode-unit '
               'config-l@ config-l! config-w@ config-w! config-b@ config-b! '
               'assign-package-addresses intr-ack special-!').split()

PCI_DUMP = r'''
0 value pci-bus
: .bytes ( addr len -- ) bounds ?do i c@ 100 or u. loop ;
: .prop ( name len ph -- ) >r ." P:" 2dup type ." : " r> get-package-property 0= if .bytes then cr ;
: .props ( ph -- ) >r 0 0 begin r@ next-property while 2dup r@ .prop repeat r> drop ;
: .config ( ph -- ) " reg" rot get-package-property if exit then decode-int nip nip ." C: " 40 bounds do i " config-b@" pci-bus $call-method 100 or u. loop cr ;
: .method ( name len ph -- ) >r 2dup r> find-method if drop ." M:" type cr else 2drop then ;
: .node ( ph -- ) dup get-package-path ." N:" type cr .props ;
: .bus-of ( ph -- ) child begin ?dup while dup .node dup .config peer repeat ;
'''


def with_bridge(machine):
    return ['bridge'] if machine.name in (
        'x86-pc', 'amd64-pc', 'ppc-g3beige', 'arm64-virt',
        'riscv64-virt') else []


@case('path-behind', 'pci', params=with_bridge)
def test_path_behind_bridge(t, _):
    """A path leads to the same device whatever device is active."""
    dev = ['-device', 'pci-bridge,id=br,chassis_nr=1',
           '-device', 'virtio-rng-pci,bus=br,addr=3']
    with t.boot(dev) as c:
        path = re.search(r'(/pci\S*/pci\S*/\S+@3)\s', c.command('show-devs'))
        assert path, 'no device behind the bridge'
        path = path.group(1)
        host = path[:path.index('/', 1)]
        expected = number(c, '" %s" find-package drop' % path)
        assert expected
        c.command(': look ( -- ph ) " %s" find-package 0= if 0 then ;' % path)
        equal(number(c, 'look'), expected, 'with no active device')
        c.command('0 value found')
        for active in host, '/':
            c.command('" %s" open-dev to my-self look to found '
                      'my-self 0 to my-self close-dev' % active)
            equal(number(c, 'found'), expected, 'with %s active' % active)


@case('open-fails')
def test_open_fails(t):
    """A package that asks for an interposer and then does not open must not
    disturb the next one."""
    with t.boot() as c:
        c.command('dev / new-device " bad" device-name external : open '
                  '" x" " disk-label" find-package drop interpose false ; '
                  ': close ; finish-device')
        c.command('new-device " good" device-name external : open true ; '
                  ': close ; finish-device device-end')
        equal(number(c, '" /bad" open-dev'), 0, 'bad device')
        assert number(c, '" /good" open-dev dup close-dev'), 'good device'
        # There is no instance to have a property
        assert number(c, '0 to my-self " reg" get-my-property'), 'property'
        equal(c.command('depth .').split()[0], '0', 'depth')


@case('encode-unit-bad')
def test_encode_unit_bad(t):
    """A driver whose encode-unit takes too many cells."""
    with t.boot() as c:
        c.command('dev / new-device " odd" device-name '
                  '1 encode-int " #address-cells" property '
                  ': encode-unit ( 6 cells ) 2drop 2drop 2drop " five" ; '
                  'new-device " leaf" device-name 5 encode-int " reg" property '
                  'finish-device finish-device device-end')
        out = c.command('dev /odd ls device-end')
        assert 'leaf@five' in out, out
        equal(c.command('depth .').split()[0], '0', 'depth')


@case('disk-raw', params=lambda m: m.disks[:1])
def test_disk_raw(t, kind):
    """Partition 0 of a disk starts at its first byte, with and without a
    partition table. The packages in between have the disk's address."""
    raw = image.pattern(1 << 20, 3)
    label = image.gpt([(image.BASIC, raw)])
    for disk in raw, label:
        with t.boot(t.disk(kind, disk)) as c:
            c.command('hex 0 value ih 200 alloc-mem value buf')
            c.command('" disk:0" open-dev to ih')
            equal(number(c, 'buf 4 " read" ih $call-method'), 4, 'read')
            for i in range(4):
                equal(number(c, 'buf %d + c@' % i), disk[i], 'byte')
            c.command(': unit ( ih -- ) >in.my-unit 4 cells dump ;')
            words = [c.command('%s unit' % where).split('\n')[1:]
                     for where in ('ih', 'ih >in.my-parent @')]
            words = [[line.split(None, 1)[-1] for line in part if line.strip()]
                     for part in words]
            equal(words[0], words[1], 'unit address')
            c.command('ih close-dev')


@case('prep', 'mac', params=lambda m: m.disks[:1])
def test_prep(t, kind):
    """A PReP partition holds a program behind two header blocks."""
    prep = uuid.UUID('9e1a2d38-c612-4316-aa26-8b49521e5a8b')
    code = bytes(range(256)) * 8
    good = bytes(512) + struct.pack('<II', 0x400, 0x400 + len(code)) + \
        bytes(504) + code
    with t.boot(t.disk(kind, image.gpt([(prep, good)]))) as c:
        if not number(c, '" prep-loader" find-package if drop 1 else 0 then'):
            raise Skip('this build has no loader for PReP')
        c.command('load hd:1')
        equal(number(c, 'load-state >ls.entry @ load-base -'), 0x400, 'entry')
        equal(number(c, 'load-base 405 + c@'), 5, 'code')


@case('prep-elf', 'mac', params=lambda m: m.disks[:1])
def test_prep_elf(t, kind):
    """IBM's POWER machines have an ELF program in the PReP partition."""
    prep = uuid.UUID('9e1a2d38-c612-4316-aa26-8b49521e5a8b')
    code = bytes(range(256)) * 8
    base = 0x1000000
    program = b'\x7fELF' + bytes([1, 2, 1]) + bytes(9) + \
        struct.pack('>HHIIIIIHHHHHH', 2, 20, 1, base + 0x10, 52, 0, 0,
                    52, 32, 1, 0, 0, 0) + \
        struct.pack('>8I', 1, 0x200, base, base, len(code), len(code), 5, 4)
    program = program.ljust(0x200, b'\0') + code
    with t.boot(t.disk(kind, image.gpt([(prep, program)]))) as c:
        c.command('load hd:1')
        equal(number(c, 'load-state >ls.entry @'), base + 0x10, 'entry')
        equal(number(c, '%x c@' % (base + 5)), 5, 'code')


def client_service(c):
    c.command('hex : cs ( ... name len -- ... ) " /openprom/client-services" '
              'find-package 0= abort" none" find-method 0= abort" none" '
              'execute ;')


def several_cpus(t, model):
    args = ['-smp', '4', '-cpu', model]
    try:
        # It ends at once when it does not know this many
        subprocess.run(t.machine.command(t.objdir, args + ['-S']),
                       stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL,
                       stderr=subprocess.DEVNULL, timeout=2)
        raise Skip('this version of QEMU has one processor')
    except subprocess.TimeoutExpired:
        pass
    return args


def cpu_node(c):
    c.command(': node ( n -- ph ) " /" find-package drop child begin '
              '" upa-portid" 2 pick get-package-property 0= if '
              'decode-int nip nip 2 pick = if nip exit then then '
              'peer dup 0= abort" no cpu" again ;')


@case('start-cpu', params=lambda m: ('TI-UltraSparc-II', 'Sun-UltraSparc-III')
      if m.name == 'sparc64-sun4u' else ())
def test_start_cpu(t, model):
    """A client starts the other processors, and each one can use memory that
    needs the firmware for its TLB misses."""
    args = several_cpus(t, model)
    # Store the number of the processor + 1, and then count
    code = ('d2d80940 93327011 920a601f 92026001 d2720000 '
            'd65a2008 9602e001 d6722008 10bffffd 01000000')
    with t.boot(args) as c:
        client_service(c)
        equal(len(re.findall(r'UltraSPARC-\S+@\S+ \(cpu\)',
                             c.command('show-devs'))), 4, 'nodes')
        c.command('2000 a000 0 " claim" cs value mem mem a000 erase')
        for i, word in enumerate(code.split()):
            c.command('%s mem %x + l!' % (word, i * 4))
        cpu_node(c)
        for cpu in 1, 2, 3:
            c.command('mem %d 2000 * + mem %d node " SUNW,start-cpu" cs' %
                      (cpu, cpu))
        for cpu in 1, 2, 3:
            equal(number(c, 'mem %d 2000 * + x@' % cpu), cpu + 1, 'number')
            # On a busy host it can take a while until it gets its turn
            c.command(': runs ( -- flag ) mem %d 2000 * + 8 + dup x@ '
                      'd# 5000 0 do over x@ over <> if 2drop 1 unloop exit '
                      'then 1 ms loop 2drop 0 ;' % cpu)
            equal(number(c, 'runs'), 1, 'it runs')
        # It runs already, and the first one always does
        for cpu in 0, 1:
            assert number(c, 'mem mem %d node " SUNW,start-cpu" '
                          "['] cs catch >r clear r>" % cpu), 'started again'


@case('cpus-in-firmware', params=lambda m: ('TI-UltraSparc-II',)
      if m.name == 'sparc64-sun4u' else ())
def test_cpus_in_firmware(t, model):
    """Four processors call the client interface at the same time."""
    args = several_cpus(t, model)
    # The first one starts the others. Each looks up /memory 1000 times and
    # counts the right answers, and the first one leaves with exit when all
    # are done.
    code = ('a1414000 a02c2fff ae10000c ee742400 a2102001 90042500 '
            '932c7003 92024010 d25a6420 d2722018 92042050 d2722020 '
            'e2722028 9fc5c000 01000000 a2046001 80a46004 12bffff4 '
            '01000000 90102000 a1414000 a02c2fff a2100008 ee5c2400 '
            'a52c700d a4048010 27000008 a4048013 a61023e8 c074a020 '
            '90100012 9fc5c000 01000000 d25ca020 d45c2410 d65ca100 '
            '80a2400a 22680002 9602e001 d674a100 a6a4e001 12bffff4 '
            '01000000 96102001 d674a108 0acc400f 27000008 a2102000 '
            'a4048013 d65ca108 02faffff a2046001 90042600 13000020 '
            '92040009 80a48009 0a6ffff8 01000000 9fc5c000 01000000 '
            '10800000 01000000')
    with t.boot(args) as c:
        client_service(c)
        c.command('2000 a000 0 " claim" cs value mem mem a000 erase')
        for i, word in enumerate(code.split()):
            c.command('%s mem %x + l!' % (word, i * 4))
        cpu_node(c)
        c.command(': str ( str len offs -- ) mem + swap move ;')
        c.command('" SUNW,start-cpu" 700 str " finddevice" 720 str')
        c.command('" exit" 740 str " /memory" 760 str')
        c.command(': call ( nret nargs name offs -- ) mem + >r mem + r@ x! '
                  'r@ 8 + x! r> 10 + x! ;')
        c.command('0 3 700 500 call 0 0 740 600 call')
        for cpu in 1, 2, 3:
            c.command('%d node mem %x + x!' % (cpu, 0x420 + cpu * 8))
        for cpu in range(4):
            area = 0x2000 * (cpu + 1)
            c.command('1 1 720 %x call mem 760 + mem %x + x!' %
                      (area, area + 24))
        c.command('" /memory" find-package drop mem 410 + x!')
        c.command('mem load-state >ls.entry ! -1 state-valid ! '
                  '(arch-init-program)')
        c.command('go', 40)
        for cpu in range(4):
            equal(number(c, 'mem %x + x@' % (0x2000 * (cpu + 1) + 0x100)),
                  1000, 'answers')


def has_claim(machine):
    return [256, 4096] if machine.name == 'sparc64-sun4u' else \
        ['default'] if 'newworld' in machine.traits else []


@case('claim', params=has_claim)
def test_claim(t, megs):
    """Clients get memory, and can give a part of it back."""
    with t.boot(['-m', str(megs)] if megs != 'default' else []) as c:
        client_service(c)
        for size in (0x100000, 0x100000, 0x1000000):
            base = number(c, '2000 %x 0 " claim" cs' % size)
            assert base < 0xff000000, 'size %x: %x' % (size, base)
        base = number(c, '2000 10000 0 " claim" cs')
        assert base % 0x2000 == 0 and base & 0xffffffff != 0xffffffff, \
            hex(base)
        c.command('12345678 %x l!' % base)
        equal(number(c, '%x l@' % base), 0x12345678, 'memory')
        if megs != 4096:
            # The part in the middle is free then, and the others are not
            c.command('4000 %x " release" cs' % (base + 0x4000))
            for offset, free in ((0, 0), (0xc000, 0), (0x4000, 1), (0x4000, 0)):
                got = number(c, '0 2000 %x " claim" cs' % (base + offset))
                equal(got & 0xffffffff,
                      (base + offset if free else -1) & 0xffffffff,
                      'claim at offset %x' % offset)
            got = number(c, '0 2000 %x " claim" cs' % (base + 0x6000))
            equal(got, base + 0x6000, 'the rest')


@case('big-memory', params=lambda m: m.nics + tuple(m.disks[2:])
      if m.name == 'sparc64-sun4u' else ())
def test_big_memory(t, device):
    """Devices cannot reach memory above 4 GB"""
    more = ['-m', '8192']
    if device in t.machine.nics:
        with t.boot(more + t.network(device, {}, '')) as c:
            out = c.command('ping net:10.0.2.2')
            assert 'is alive' in out, out
    else:
        with t.boot(more + t.disk(device, image.pattern(1 << 20, 3))) as c:
            assert re.search(r'/(disk|sd)@\d', c.command('show-devs')), 'no disk'


@case('sparc64-cpu', params=lambda m: ('Sun-UltraSparc-III',
      'Sun-UltraSparc-III-Cu', 'Sun-UltraSparc-IIIi', 'TI-UltraSparc-IIe')
      if m.name == 'sparc64-sun4u' else ())
def test_sparc64_cpu(t, cpu):
    """Systems want to know the caches of all of these."""
    with t.boot(['-cpu', cpu]) as c:
        for name in ('ecache-size', 'dcache-size', 'icache-line-size',
                     '#dtlb-entries'):
            assert number(c, '" /" find-device active-package child begin dup '
                          'while dup " device_type" rot get-package-property '
                          '0= if 1- " cpu" $= else false then 0= while peer '
                          'repeat then " %s" rot get-package-property drop '
                          'decode-int nip nip device-end' % name), name
        # Linux divides by this one on UltraSPARC III
        equal(number(c, '" /" find-package drop " stick-frequency" rot '
                     'get-package-property drop decode-int nip nip'),
              100000000, 'stick-frequency')


@case('virt-available', params=lambda m: ('top',)
      if m.name == 'sparc64-sun4u' else ())
def test_virt_available(t, _):
    """Solaris counts the pages it has mapped from the gaps in this list, also
    those above the addresses that we allocate."""
    with t.boot([]) as c:
        def free():
            value = prop(c, '/virtual-memory', 'available')
            return struct.unpack('>%dQ' % (len(value) // 8), value)

        old = free()
        equal(old[-2:], (0xfffff80000000000, 0x80000000000), 'above the hole')
        equal(old[-4] + old[-3], 0x80000000000, 'below the hole')
        c.command('" /virtual-memory" open-dev value mmu')
        c.command('30000000000 2000 0 " claim" mmu $call-method .')
        assert (0x30000002000, 0x80000000000 - 0x30000002000) in \
            zip(free()[::2], free()[1::2])
        c.command('30000000000 2000 " release" mmu $call-method')
        equal(free(), old, 'after the release')
        # Only whole pages are free. Solaris rounds start and size down.
        c.command('30000000a2e 10 0 " claim" mmu $call-method .')
        assert all(x % 0x2000 == 0 for x in free()), free()
        assert 0x30000002000 in free()[::2], free()


@case('client-tte', params=lambda m: ('trap',)
      if m.name == 'sparc64-sun4u' else ())
def test_client_tte(t, _):
    """Solaris has its own word for TLB misses. It runs in a trap handler and
    must leave the stacks of the interrupted word alone."""
    with t.boot([]) as c:
        c.command('0 value misses')
        c.command(': my-tte ( va cnum -- 0 | tte true ) misses 1+ to misses '
                  'drop 1 2 3 3drop pgmap@ dup if true then ;')
        c.command(': touch ( -- sum ) 11 22 33 44 55 100 0 do '
                  '200000 i 2000 * + c@ drop loop + + + + ;')
        c.command("' my-tte to va>tte-data")
        equal(number(c, 'touch touch +'), 2 * 0xff, 'sum')
        assert number(c, 'misses') > 0x40, 'no misses'


@case('sun-paths', params=lambda m: ('names',)
      if m.name == 'sparc64-sun4u' else ())
def test_sun_paths(t, _):
    """Solaris wants the device paths of a real Ultra 5."""
    ide = '/pci@1f,0/pci@1,1/ide@3/'
    args = []
    for index, media in (0, 'disk'), (1, 'disk'), (2, 'cdrom'):
        name = t.path('d%d.img' % index)
        with open(name, 'wb') as f:
            f.write(image.pattern(1 << 20, index + 1))
        args += ['-drive', 'file=%s,if=ide,index=%d,media=%s,format=raw' %
                 (name, index, media)]
    with t.boot(args) as c:
        out = c.command('show-devs')
        got = re.findall(re.escape(ide) + r'(\S+)', out)
        equal(got, ['disk@0,0', 'disk@1,0', 'cdrom@2,0'], 'drives')
        assert re.search(r'/floppy@14,3f0\s', out), out
        out = c.command('devalias')
        assert re.search(r'disk +%sdisk@0,0\s' % ide, out), out
        assert re.search(r'cdrom +%scdrom@2,0:f\s' % ide, out), out
        # The unit address that older versions had in saved paths, too
        for path in ide + 'disk@1,0', ide.replace('1f', '1fe') + 'disk@1':
            equal(number(c, '" %s" find-package drop " %sdisk@1,0" '
                            'find-package drop = 1 and' % (path, ide)), 1,
                  path)


@case('softint', params=lambda m: ('reset',)
      if m.name == 'sparc64-sun4u' else ())
def test_softint(t, _):
    """A software interrupt that a system leaves pending, and a reset."""
    code = [0x9190200f,                 # wrpr  0xf, %pil
            0x92102001,                 # mov   1, %o1
            0x932a700a,                 # sllx  %o1, 10, %o1
            0xad826000,                 # wr    %o1, 0, %softint
            0x1100003c,                 # sethi %hi(0xf000), %o0
            0x941021fe,                 # mov   0x1fe, %o2
            0x90122020,                 # or    %o0, 0x20, %o0
            0x952ab020,                 # sllx  %o2, 0x20, %o2
            0x9012000a,                 # or    %o0, %o2, %o0
            0x13080000,                 # sethi %hi(0x20000000), %o1
            0xd2f202a0,                 # stxa  %o1, [%o0] 0x15
            0x10800000, 0x01000000]     # ba    .
    base = 0x200000
    program = b'\x7fELF' + bytes([2, 2, 1]) + bytes(9) + \
        struct.pack('>HHIQQQIHHHHHH', 2, 43, 1, base, 64, 0, 0,
                    64, 56, 1, 0, 0, 0) + \
        struct.pack('>IIQQQQQQ', 1, 7, 0x80, base, base, 4 * len(code),
                    4 * len(code), 0x2000)
    program = program.ljust(0x80, b'\0') + \
        b''.join(struct.pack('>I', word) for word in code)
    with t.boot(reset=True) as c:
        c.command('hex')
        for n in range(0, len(program), 4):
            c.command('%x load-base %x + l!' %
                      (int.from_bytes(program[n:n + 4], 'big'), n))
        c.command('init-program')
        equal(number(c, 'load-state >ls.entry @'), base, 'entry')
        start = len(c.log)
        c.send('go')
        c.wait(re.compile(rb'(?s)go.*OpenBIOS.*[\r\n]0 > $'), 30, start)


@case('pci-binding', 'pci')
def test_pci_binding(t):
    """The nodes of PCI devices describe what is in their registers."""
    # A bridge with a card behind it, where the machine has a place for it
    extra = []
    if t.machine.name in ('x86-pc', 'amd64-pc', 'ppc-g3beige', 'arm64-virt',
                          'riscv64-virt', 'visionfive2'):
        extra = ['-device', 'pci-bridge,id=br,chassis_nr=1',
                 '-device', 'virtio-rng-pci,bus=br,addr=3']
    errors = []
    count = 0
    with t.boot(extra) as c:
        for line in PCI_DUMP.strip().split('\n'):
            c.command(line)
        c.command(': pci? ( ph -- pci? ) " device_type" rot '
                  'get-package-property if false else decode-string 2swap '
                  '2drop " pci" $= then ;')
        out = c.command('0 begin iterate-tree ?dup while dup pci? if '
                        '." =" dup get-package-path type cr then repeat')
        buses = re.findall(r'(?:^| )=(/\S*)', out, re.M)
        assert buses, 'no PCI bus'
        for bus in buses:
            c.command('" %s" open-dev to pci-bus' % bus)
            c.command('" %s" find-package drop value ph' % bus)
            node = c.command('ph .node')
            methods = c.command(' '.join('" %s" ph .method' % m
                                         for m in PCI_METHODS[:11]))
            methods += '\n' + c.command(' '.join('" %s" ph .method' % m
                                          for m in PCI_METHODS[11:]))
            missing = [m for m in PCI_METHODS
                       if not re.search('^ ?M:%s$' % re.escape(m), methods,
                                        re.M)]
            if missing:
                errors.append('%s: no methods %s' % (bus, missing))
            _, props, _ = pci_nodes(node)[0]
            if cells(props.get('#address-cells', b'')) != [3] or \
                    cells(props.get('#size-cells', b'')) != [2]:
                errors.append('%s: numbers of cells' % bus)
            if len(props.get('bus-range', b'')) != 8:
                errors.append('%s: bus-range' % bus)
            for path, props, config in pci_nodes(c.command('ph .bus-of', 60)):
                count += 1
                errors += ['%s: %s' % (path, e)
                           for e in pci_errors(path, props, config,
                                               t.machine)]
    assert count, 'no PCI devices'
    assert not errors, '\n'.join([''] + errors)


def pci_nodes(text):
    nodes = []
    for line in text.split('\n'):
        line = line.strip()
        if line.startswith('N:'):
            nodes.append([line[2:], {}, None])
        elif line.startswith(('P:', 'C:')):
            kind, name, data = ('C:', '', line[2:]) if line[0] == 'C' else \
                re.match(r'(P:)(.*?): ?(.*)', line + ' ').groups()
            data = bytes(int(x, 16) & 0xff
                         for x in re.findall(r'\b1..\b', data))
            if kind == 'C:':
                nodes[-1][2] = data
            else:
                nodes[-1][1][name] = data
    return nodes


def pci_errors(path, props, config, machine):
    def reg(offset, size):
        return int.from_bytes(config[offset:offset + size], 'little')

    errors = []
    if config is None:
        return ['no "reg" property']
    vendor, device, revision = reg(0, 2), reg(2, 2), reg(8, 1)
    header = reg(14, 1) & 0x7f
    want = {'vendor-id': vendor, 'device-id': device, 'revision-id': revision,
            'class-code': reg(9, 3), 'devsel-speed': reg(6, 2) >> 9 & 3}
    for name, offset in (('min-grant', 0x3e), ('max-latency', 0x3f)):
        want[name] = reg(offset, 1) if header == 0 else None
    want['cache-line-size'] = reg(12, 1) or None
    want['latency-timer'] = reg(13, 1)
    if 'mac' not in machine.traits:     # they have interrupt numbers there
        want['interrupts'] = reg(0x3d, 1) or None
    subvendor = subsystem = 0
    if header == 0:
        subvendor, subsystem = reg(0x2c, 2), reg(0x2e, 2)
        want['subsystem-vendor-id'] = subvendor or None
        want['subsystem-id'] = subsystem or None
    for name, value in want.items():
        got = cells(props[name]) if name in props else None
        if got != (None if value is None else [value]):
            errors.append('%s: %s, register %s' % (name, got, value))
    for name, bit in (('fast-back-to-back', 7), ('66mhz-capable', 5),
                      ('udf-supported', 6)):
        if (name in props) != bool(reg(6, 2) >> bit & 1):
            errors.append('%s: %s' % (name, name in props))

    code = reg(9, 3)
    names = []
    if subvendor:
        names += ['pci%x,%x.%x.%x.%x' % (vendor, device, subvendor,
                                         subsystem, revision),
                  'pci%x,%x.%x.%x' % (vendor, device, subvendor, subsystem),
                  'pci%x,%x' % (subvendor, subsystem)]
    names += ['pci%x,%x.%x' % (vendor, device, revision),
              'pci%x,%x' % (vendor, device),
              'pciclass,%06x' % code, 'pciclass,%04x' % (code >> 8)]
    got = props.get('compatible', b'').decode('latin-1').split('\0')[:-1]
    got = [n for n in got if n.startswith('pci')]
    if (machine.name == 'ppc-40p' or machine.target == 'sparc64') and \
            'pci%x,%x' % (vendor, device) in got:
        names = [n for n in names if n in got]  # as the real machines do
    if 'mac' not in machine.traits and got != names:
        errors.append('compatible: %s, expected %s' % (got, names))

    regs = cells(props.get('reg', b''))
    entries = [regs[i:i + 5] for i in range(0, len(regs), 5)]
    if len(regs) % 5 or entries[0][0] & 0xff0000ff or any(entries[0][1:]):
        errors.append('reg: %s' % entries)
    unit = re.search(r'@([0-9a-f]+)(?:,([0-7]))?$', path)
    devfn = entries[0][0] >> 8 & 0xff
    if not unit or int(unit[1], 16) != devfn >> 3 or \
            int(unit[2] or '0') != devfn & 7 or unit[2] == '0':
        errors.append('unit address')
    for e in entries[1:]:
        if (e[0] >> 29 != 5 if reg(9, 3) == 0x030000 and not e[0] & 0xff
                else e[0] >> 31 or e[1] or e[2]):
            errors.append('reg: %s' % [hex(x) for x in e])
    if reg(9, 3) == 0x030000 and [0xa0000, 0, 0x20000] not in \
            [e[2:] for e in entries]:
        errors.append('reg: no VGA memory')
    assigned = cells(props.get('assigned-addresses', b''))
    if len(assigned) % 5:
        errors.append('assigned-addresses: %d cells' % len(assigned))
        assigned = []
    for i in range(0, len(assigned), 5):
        hi, mid, lo, _, size = assigned[i:i + 5]
        bar, space = hi & 0xff, hi >> 24 & 3
        if not hi >> 31 or not space or size & (size - 1) or \
                hi & 0xffff00 != entries[0][0] & 0xffff00:
            errors.append('assigned-addresses: %08x size %x' % (hi, size))
            continue
        have = reg(bar, 4) & (~3 if space == 1 else ~15) & 0xffffffff
        if bar == (0x38 if header else 0x30):
            have &= ~0x7ff
        if have != lo:
            errors.append('assigned-addresses: %x at %02x, register %x' %
                          (lo, bar, have))
    return errors


def read_tree(console):
    """All nodes, as a dictionary of properties by phandle."""
    for line in (
            ': .node-props ( ph -- ) >r 0 0 begin r@ next-property while '
            '2dup ." P:" type ." : " 2dup r@ get-package-property 0= if '
            'dup 1000 > if 2drop else bounds ?do i c@ 100 or u. loop then '
            'then cr repeat r> drop ;',
            ': .tree ( -- ) 0 begin iterate-tree ?dup while dup ." N:" u. '
            'dup parent u. dup get-package-path type cr '
            'dup .node-props repeat ;'):
        console.command('hex ' + line)
    nodes = {}
    for line in console.command('.tree', 60).split('\n'):
        line = line.strip()
        if line.startswith('N:'):
            phandle, parent, path = line[2:].split(' ', 2)
            props = {'': path.strip(), '..': int(parent, 16)}
            nodes[int(phandle, 16)] = props
        elif line.startswith('P:'):
            name, data = line[2:].split(': ', 1) if ': ' in line else \
                (line[2:].rstrip(':'), '')
            props[name] = bytes(int(x, 16) & 0xff
                                for x in re.findall(r'\b1..\b', data))
    return nodes


# Interrupt Mapping, version 0.9

@case('interrupt-tree', params=lambda m: ('all',)
      if 'newworld' in m.traits or m.name in (
          'ppc-40p', 'arm64-virt', 'riscv64-virt',
          'visionfive2') else ())
def test_interrupt_tree(t, _):
    """Interrupts of devices lead to an interrupt controller."""
    with t.boot() as c:
        nodes = read_tree(c)
    assert any('interrupt-controller' in n for n in nodes.values()), \
        'no interrupt controller'
    errors = []
    count = 0
    for phandle, props in nodes.items():
        if 'interrupts' not in props or 'interrupt-map' in props:
            continue
        where = '%s: %s' % (props[''], cells(props['interrupts']))
        error = resolve_interrupt(nodes, phandle)
        count += 1
        if error:
            errors.append('%s: %s' % (where, error))
    assert count, 'no interrupts'
    assert not errors, '\n'.join([''] + errors)
    if t.machine.name == 'ppc-40p':
        lines = {cells(props['reg'])[0]: cells(props['interrupts'])
                 for props in nodes.values()
                 if '/isa@' in props[''] and 'interrupts' in props
                 and 'vendor-id' not in props}
        equal(lines, {0x3f8: [4, 3], 0x60: [1, 3, 12, 3],
                      1: [14, 3], 2: [15, 3]}, 'ISA interrupts')


@case('interrupt-bridge', params=lambda m: (1, 2)
      if m.name in ('ppc-mac99', 'ppc-g5', 'ppc-g3beige', 'ppc-40p',
                    'arm64-virt', 'riscv64-virt') else ())
def test_interrupt_bridge(t, depth):
    """A bridge connects the pins of the devices to different own pins."""
    slots = {'ppc-40p': [6, 2, 3]}.get(t.machine.name, [0x15, 2, 3])
    lines = {'ppc-40p': [15] * 4, 'ppc-g3beige': [21, 22, 23, 24],
             'ppc-mac99': [0x1b, 0x1c, 0x1d, 0x1e],
             'ppc-g5': [0x1b, 0x1c, 0x1d, 0x1e],
             'arm64-virt': [3, 4, 5, 6],             # shared, number second
             'riscv64-virt': [0x20, 0x21, 0x22, 0x23]}[t.machine.name]
    args, bus = [], ''
    for i in range(depth):
        args += ['-device', 'pci-bridge,id=b%d,chassis_nr=%d,addr=0x%x%s' %
                 (i, i + 1, slots[i], bus)]
        bus = ',bus=b%d' % i
    for slot in 4, 5, 6, 7:
        args += ['-device', 'usb-ehci,addr=%d%s' % (slot, bus)]
    with t.boot(args) as c:
        nodes = read_tree(c)
    seen = []
    for phandle, props in nodes.items():
        if props[''].count('/') != depth + 2 or 'vendor-id' not in props:
            continue
        slot = cells(props['reg'])[0] >> 11 & 31
        if slot not in (4, 5, 6, 7) or \
                cells(props['class-code'])[0] != 0xc0320:
            continue
        want = lines[(sum(slots[:depth]) + slot + 3) % 4]   # it has pin D
        if 'AAPL,interrupts' in props:
            got = cells(props['AAPL,interrupts'])[0]
        else:
            found = []
            error = resolve_interrupt(nodes, phandle, found)
            assert not error, '%s: %s' % (props[''], error)
            got = found[0][t.machine.name == 'arm64-virt']
        equal(got, want, props[''])
        seen.append(slot)
    equal(sorted(seen), [4, 5, 6, 7], 'devices behind the bridge')


def interrupt_parent(nodes, phandle):
    while phandle in nodes:
        props = nodes[phandle]
        if 'interrupt-parent' in props:
            phandle = cells(props['interrupt-parent'])[0]
        else:
            phandle = props['..']
        if '#interrupt-cells' in nodes.get(phandle, {}):
            return phandle
    return None


def resolve_interrupt(nodes, phandle, found=None):
    """An error or None. The cells for the controller are added to FOUND."""
    def value(node, name, default):
        return cells(node[name])[0] if name in node else default

    props = nodes[phandle]
    parent = interrupt_parent(nodes, phandle)
    if parent is None:
        return 'no interrupt parent'
    count = value(nodes[parent], '#interrupt-cells', 1)
    spec = cells(props['interrupts'])
    if not spec or len(spec) % count:
        return '%d cells for %s' % (len(spec), nodes[parent][''])
    spec = spec[:count]
    unit = cells(props.get('reg', b''))
    for _ in range(8):
        node = nodes[parent]
        if 'interrupt-controller' in node:
            if found is not None:
                found.append(spec)
            return None
        if 'interrupt-map' not in node:
            return 'no interrupt-map in ' + node['']
        address = value(node, '#address-cells', 2)
        size = address + len(spec)
        mask = cells(node.get('interrupt-map-mask', b'\xff' * size * 4))
        key = [a & b for a, b in zip(unit[:address] + spec, mask)]
        table = cells(node['interrupt-map'])
        match = None
        while table:
            child, up = table[:size], table[size]
            if up not in nodes:
                return 'unknown controller %x in %s' % (up, node[''])
            up_size = (value(nodes[up], '#address-cells', 0)
                       + value(nodes[up], '#interrupt-cells', 1))
            entry, table = (table[size + 1:size + 1 + up_size],
                            table[size + 1 + up_size:])
            if child == key and match is None:
                match = up, entry
        if match is None:
            return 'nothing for %s in %s' % (['%x' % k for k in key],
                                             node[''])
        parent, entry = match
        cut = value(nodes[parent], '#address-cells', 0)
        unit, spec = entry[:cut], entry[cut:]
    return 'too deep'


@case('clock')
def test_clock(t):
    """Firmware milliseconds pass as fast as real ones."""
    with t.boot() as c:
        # The difference of two runs leaves out the time for the console
        def run(ms):
            start = time.monotonic()
            out = c.command('decimal get-msecs %d ms get-msecs swap - . hex'
                            % ms, 40)
            return time.monotonic() - start, int(out.split()[0])
        short, _ = run(100)
        long, counted = run(2100)
        assert 2100 <= counted < 2200, counted
        assert 1.8 < long - short < 2.6, \
            '2 s took %.2f s' % (long - short)


@case('old-cards', 'sparc', unless=('pci',))
def test_old_cards(t):
    """Commands of the first SBus cards."""
    if t.machine.target == 'mrcoffee':
        raise Skip('no slots for cards')
    sun4d = t.machine.name == 'sparc32-ss1000'
    bus = '/io-unit/sbi' if sun4d else '/iommu/sbus'
    with t.boot() as c:
        c.command('hex 0 value sb " %s" open-dev to sb' % bus)
        for line in ('dev %s sb to my-self new-device' % bus,
                     '" old-card" device-name',
                     ': ints ( str len -- ) active-package '
                     'get-package-property if ." none " else begin dup while '
                     'decode-int u. repeat 2drop then ;'):
            out = c.command(line)
            assert not BAD.search(out), out
        # sun4m marks the interrupts that come from SBus
        high = '' if sun4d else '3'
        equal(c.command('5 7 intr " intr" ints " interrupts" ints').split()[:3],
              [high + '9', '7', '5'], 'intr')
        equal(c.command('3 1 intr " intr" ints " interrupts" ints').split()[:3],
              [high + '5', '1', '5'], 'intr with interrupts')
        if not sun4d:
            # The FCode of the display in slot 3
            out = c.command('0 3 100 memmap dup c@ . 100 free-virtual depth .')
            assert out.lower().split()[:2] in (['f1', '0'], ['fd', '0']), out
            out = c.command('10 3 100 memmap >physical u. u. depth .')
            equal(out.split()[:3], ['0', '50000010', '0'], '>physical')
        c.command('finish-device')
        # Nothing answers there
        out = c.command('" " " 1,0" 2dup probe depth .')
        assert not BAD.search(out) and out.split()[0] == '0', out
        c.command('0 to my-self device-end')


@case('sbus', 'sparc', unless=('pci',))
def test_sbus(t):
    """Methods and commands of the SBus binding."""
    sun4d = t.machine.name == 'sparc32-ss1000'
    with t.boot() as c:
        c.command('0 value sb " %s" open-dev to sb' %
                  ('/io-unit/sbi' if sun4d else '/iommu/sbus'))
        c.command(': key? " unique-key" sb $call-method ;')
        out = c.command('hex key? key? swap - . key? 1 f0 within .')
        equal(out.split()[:2], ['1', '-1'], 'keys')
        # Nothing answers in slot 1
        c.command('1 probe-slot')
        c.command('0 0 " 1,0" 2dup " probe-self" sb $call-method')
        equal(c.command('depth .').split()[0], '0', 'stack depth')
        if sun4d:
            return
        # The display is found once more
        c.command('3 probe-slot')
        out = c.command('dev /iommu/sbus ls')
        assert out.count('@3,') == 2, out
