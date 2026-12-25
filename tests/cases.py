# The tests
#
# Copyright (C) 2026 Stefan Reinauer
#
# See the file "COPYING" for further information about
# the copyright and warranty status of this work.

import os
import re
import shutil
import subprocess

import image
import machines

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
        run_source(c, os.path.join(ROOT, 'forth/bootstrap/hayes.fs'))
        run_source(c, os.path.join(HERE, 'forth/ieee1275.fs'))
        equal(c.command('depth .').split()[0], '0', 'stack depth')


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
    code[2:4] = (sum(code[8:]) & 0xffff).to_bytes(2, 'big')
    return bytes(code)


def load_fcode(t, console, name):
    source = os.path.join(HERE, 'fcode', name + '.fth')
    out = t.path(name + '.fc')
    if not shutil.which(os.environ.get('TOKE', 'toke')):
        raise Skip('no toke')
    toke = subprocess.run([os.environ.get('TOKE', 'toke'), '-o', out, source],
                          stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
    assert toke.returncode == 0, toke.stdout.decode('latin-1')
    with open(out, 'rb') as f:
        code = link_branches(f.read())
    console.command('hex create fcode-test')
    for i in range(0, len(code), 16):
        console.command(' '.join('%x c,' % b for b in code[i:i + 16]))
    console.command('" /" find-device new-device " fcode-test" device-name')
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
                           ('t-inner', 13), ('t-while-if', 3)):
            got = prop(c, node, name)
            equal(got and cells(got), [want], name)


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


def first_disk(machine):
    return [k for k in machine.disks if k not in ('usb', 'sbus')][:1]


def writable_disks(machine):
    # The drivers for the SCSI controllers of the old machines only read
    return [k for k in machine.disks if k not in ('scsi', 'sbus')]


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
    disk = image.sun([(2, FILES[0]), (4, FILES[1]), None, (8, FILES[2])])
    with t.boot(t.disk(kind, disk)) as c:
        check_partitions(c, {'': 'PART1', '0': 'PART1', 'a': 'PART1',
                             '1': 'PART2', 'b': 'PART2', 'd': 'PART3',
                             'c': None, 'h': None})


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


@case('net', params=lambda m: m.nics)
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
        out = c.command('" net:,missing" open-dev to ih '
                        'buf " load" ih $call-method .')
        assert 'TFTP error: File not found' in out, out
        out = c.command('ih close-dev boot net:,hi.fth')
        assert 'BOOTED 42' in out, out
        equal(c.command('depth .').split()[0], '0',
              'stack depth')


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


@case('chosen-cpu', 'mac')
def test_chosen_cpu(t):
    with t.boot() as c:
        out = c.command('" cpu" " /chosen" find-package drop '
                        'get-package-property drop decode-int nip nip '
                        'ihandle>phandle " device_type" rot '
                        'get-package-property drop type')
        assert out.strip().startswith('cpu'), out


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


@case('nvram-reset', 'newworld')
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
    args, name, numbers, props = SPARC_CPUS[t.machine.target]
    with t.boot(args) as c:
        words = c.command('show-devs', 60).split()
        nodes = [n for n in words if n.startswith('/' + name)]
        equal(len(nodes), len(numbers), 'CPUs')
        number_prop = 'mid' if t.machine.target == 'sparc32' else 'upa-portid'
        # Unit addresses do not tell the nodes apart, so walk the children
        out = c.command('hex 0 begin " cpu" iterate-device-type ?dup while '
                        '" %s" 2 pick get-package-property 0= if '
                        'decode-int ." =" u. 2drop then repeat' % number_prop)
        equal(sorted(int(x, 16) for x in re.findall(r'=([0-9A-F]+)', out)),
              numbers, number_prop)
        for key, value in props.items():
            equal(cells(prop(c, nodes[0], key)), [value], key)


@case('no-display', 'sparc')
def test_no_display(t):
    """Without a display the console is on the serial port."""
    with t.boot(['-vga', 'none', '-display', 'none'],
                without=['-nographic']) as c:
        out = c.command('printenv output-device')
        assert 'ttya' in out, out
