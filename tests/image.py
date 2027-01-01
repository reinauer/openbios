# Disk images for the tests
#
# Copyright (C) 2026 Stefan Reinauer
#
# See the file "COPYING" for further information about
# the copyright and warranty status of this work.

import hashlib
import binascii
import struct
import uuid

SECTOR = 512


def pattern(size, seed=1):
    """SIZE bytes that differ from sector to sector."""
    out = bytearray()
    x = seed
    while len(out) < size:
        x = (x * 1103515245 + 12345) & 0xffffffff
        out += struct.pack('<I', x)
    return bytes(out[:size])


def _short_name(name):
    base, _, ext = name.upper().partition('.')
    assert len(base) <= 8 and len(ext) <= 3, name
    return base.ljust(8).encode() + ext.ljust(3).encode()


def fat16(files, mib=8, label='TEST'):
    """A FAT16 volume. FILES maps 'DIR/NAME.EXT' to the contents."""
    total = mib * 1024 * 1024 // SECTOR
    per_cluster, reserved, root_entries = 2, 1, 512
    root_sectors = root_entries * 32 // SECTOR
    fat_sectors = (total // per_cluster * 2 + SECTOR - 1) // SECTOR
    first_data = reserved + 2 * fat_sectors + root_sectors
    clusters = (total - first_data) // per_cluster
    assert 4085 <= clusters < 65525
    fat = [0xfff8, 0xffff] + [0] * clusters
    data = bytearray(clusters * per_cluster * SECTOR)
    size = per_cluster * SECTOR
    used = [2]

    def store(contents):
        if not contents:
            return 0
        first = used[0]
        count = (len(contents) + size - 1) // size
        for i in range(count):
            fat[first + i] = first + i + 1 if i < count - 1 else 0xffff
        data[(first - 2) * size:(first - 2) * size + len(contents)] = contents
        used[0] += count
        return first

    def entry(name, attr, cluster, length):
        # 2026-01-02 03:04:06
        return struct.pack('<11sBBBHHHHHHHI', name, attr, 0, 0, 0, 0, 0, 0,
                           3 << 11 | 4 << 5 | 3, 46 << 9 | 1 << 5 | 2,
                           cluster, length)

    def directory(tree, parent, is_root):
        entries = b''
        for name, node in tree.items():
            if isinstance(node, dict):
                first = used[0]
                used[0] += 1
                fat[first] = 0xffff
                body = (entry(b'.          ', 0x10, first, 0) +
                        entry(b'..         ', 0x10, parent, 0) +
                        directory(node, first, False))
                assert len(body) <= size
                data[(first - 2) * size:(first - 2) * size + len(body)] = body
                entries += entry(_short_name(name), 0x10, first, 0)
            else:
                entries += entry(_short_name(name), 0x20, store(node),
                                 len(node))
        return entries

    tree = {}
    for path, contents in files.items():
        node = tree
        *dirs, name = path.split('/')
        for d in dirs:
            node = node.setdefault(d, {})
        node[name] = contents
    root = (entry(label.upper().ljust(11).encode(), 0x08, 0, 0) +
            directory(tree, 0, True))

    boot = bytearray(SECTOR)
    boot[0:3] = b'\xeb\x3c\x90'
    struct.pack_into('<8sHBHBHHBHHHII', boot, 3, b'OPENBIOS', SECTOR,
                     per_cluster, reserved, 2, root_entries,
                     total if total < 65536 else 0, 0xf8, fat_sectors, 32, 64,
                     0, total if total >= 65536 else 0)
    struct.pack_into('<BBBI11s8s', boot, 36, 0x80, 0, 0x29, 0x12345678,
                     label.upper().ljust(11).encode(), b'FAT16   ')
    boot[510:512] = b'\x55\xaa'
    table = struct.pack('<%dH' % len(fat), *fat).ljust(fat_sectors * SECTOR,
                                                       b'\0')
    out = bytes(boot) + table * 2 + root.ljust(root_sectors * SECTOR, b'\0')
    return (out + bytes(data)).ljust(total * SECTOR, b'\0')


def read_fat16(image):
    """The files of a volume made by fat16(), with the consistency checked.

    Returns a dictionary like the one fat16() takes. Directories end in '/'
    and contain None."""
    per_cluster, reserved, fats, root_entries = struct.unpack_from(
        '<BHBH', image, 13)
    fat_sectors, = struct.unpack_from('<H', image, 22)
    size = per_cluster * SECTOR
    fat_bytes = fat_sectors * SECTOR
    root = reserved * SECTOR + fats * fat_bytes
    first_data = root + root_entries * 32
    clusters = (len(image) - first_data) // size
    tables = [image[reserved * SECTOR + i * fat_bytes:][:fat_bytes]
              for i in range(fats)]
    assert all(t == tables[0] for t in tables), 'the FATs are different'
    fat = struct.unpack_from('<%dH' % (clusters + 2), tables[0])
    used = set()

    def chain(cluster):
        data = b''
        while cluster < 0xfff8:
            assert 2 <= cluster < clusters + 2, 'bad cluster %#x' % cluster
            assert cluster not in used, 'cluster %#x used twice' % cluster
            used.add(cluster)
            start = first_data + (cluster - 2) * size
            data += image[start:start + size]
            cluster = fat[cluster]
        return data

    files = {}

    def directory(data, path, this, parent):
        long_name = ''
        checksum = None
        for pos in range(0, len(data), 32):
            entry = data[pos:pos + 32]
            if entry[0] == 0:
                break
            if entry[0] == 0xe5:
                assert not long_name, 'long name without a file'
                continue
            if entry[11] == 0x0f:
                part = (entry[1:11] + entry[14:26] + entry[28:32]).decode(
                    'utf-16le')
                long_name = part.split('\0')[0] + long_name
                assert checksum in (None, entry[13]), 'checksum'
                checksum = entry[13]
                continue
            if entry[11] & 8:
                continue
            cluster, length = struct.unpack_from('<HI', entry, 26)
            name = entry[:8].decode().strip()
            if entry[8:11].strip():
                name += '.' + entry[8:11].decode().strip()
            if name in ('.', '..'):
                assert cluster == (this if name == '.' else parent), name
                continue
            if long_name:
                total = 0
                for byte in entry[:11]:
                    total = ((total & 1) << 7) + (total >> 1) + byte & 0xff
                assert total == checksum, 'checksum of ' + long_name
                name = long_name
            long_name, checksum = '', None
            if entry[11] & 0x10:
                files[path + name + '/'] = None
                directory(chain(cluster), path + name + '/', cluster, this)
            else:
                contents = chain(cluster) if cluster else b''
                assert (len(contents) + size - 1) // size == (
                    length + size - 1) // size, 'clusters of ' + name
                files[path + name] = contents[:length]
    directory(image[root:first_data], '', 0, 0)
    lost = {n for n in range(2, clusters + 2) if fat[n]} - used
    assert not lost, 'lost clusters: %s' % sorted(lost)[:10]
    return files


def mbr(primary, logical=(), start=2048):
    """A disk with an MBR. Partitions are (type, contents) pairs."""
    def entry(kind, lba, sectors):
        return struct.pack('<B3sB3sII', 0, b'\xfe\xff\xff', kind,
                           b'\xfe\xff\xff', lba, sectors)

    disk = bytearray(start * SECTOR)
    table = []

    def add(contents):
        lba = len(disk) // SECTOR
        disk.extend(contents)
        return lba

    for kind, contents in primary:
        lba = add(contents)
        table.append(entry(kind, lba, len(contents) // SECTOR))
    if logical:
        ext = len(disk) // SECTOR
        for i, (kind, contents) in enumerate(logical):
            ebr = len(disk) // SECTOR
            sectors = len(contents) // SECTOR
            disk.extend(bytes(SECTOR))
            add(contents)
            rec = entry(kind, 1, sectors)
            if i < len(logical) - 1:
                rec += entry(5, ebr + 1 + sectors - ext,
                             1 + len(logical[i + 1][1]) // SECTOR)
            at = ebr * SECTOR + 446
            disk[at:at + len(rec)] = rec
            disk[ebr * SECTOR + 510:ebr * SECTOR + 512] = b'\x55\xaa'
        table.append(entry(5, ext, len(disk) // SECTOR - ext))
    table = b''.join(table)
    disk[446:446 + len(table)] = table
    disk[510:512] = b'\x55\xaa'
    return bytes(disk)


def sun(parts, heads=16, sectors=63, first=1):
    """A disk with a Sun label. PARTS are (tag, contents) pairs or None. FIRST is
    the first cylinder. With 0 the first slice contains the label, too."""
    cylinder = heads * sectors
    label = bytearray(SECTOR)
    body = bytearray()
    cyl = first
    struct.pack_into('>I8xH', label, 128, 1, 8)
    struct.pack_into('>I', label, 188, 0x600ddeee)
    struct.pack_into('>HH', label, 436, heads, sectors)
    for i, part in enumerate(parts):
        if part is None:
            continue
        tag, contents = part
        count = (len(contents) // SECTOR + cylinder - 1) // cylinder
        struct.pack_into('>H', label, 142 + 4 * i, tag)
        struct.pack_into('>II', label, 444 + 8 * i, cyl,
                         len(contents) // SECTOR)
        body += contents.ljust(count * cylinder * SECTOR, b'\0')
        cyl += count
    struct.pack_into('>HH', label, 432, cyl, 2)
    struct.pack_into('>H', label, 508, 0xdabe)
    check = 0
    for word in struct.unpack('>255H', label[:510]):
        check ^= word
    struct.pack_into('>H', label, 510, check)
    if first == 0:
        return bytes(label) + bytes(body[SECTOR:])
    return bytes(label).ljust(cylinder * SECTOR, b'\0') + bytes(body)


def next_disk(parts, boot=None):
    """A disk with a NeXT label. PARTS are the contents of partitions or None.
    With BOOT it also has a Sun label, whose slice a has this contents."""
    disk = bytearray(sun([(2, boot)]) if boot else b'')
    front, size = 160, 1024
    start = max(front, (len(disk) + size - 1) // size)
    label = bytearray(size)
    label[:4] = b'dlV3'
    label[12:16] = b'Disk'
    struct.pack_into('>5I2H', label, 92, size, 4, 70, 100, 3600, front, 0)
    body = bytearray()
    for i in range(8):
        entry = 190 + 46 * i
        struct.pack_into('>ii', label, entry, -1, -1)
        if i < len(parts) and parts[i] is not None:
            count = (len(parts[i]) + size - 1) // size
            struct.pack_into('>ii', label, entry,
                             start - front + len(body) // size, count)
            body += parts[i].ljust(count * size, b'\0')
    disk = disk.ljust(start * size, b'\0')
    for block in (15, 30) if boot else (0, 15, 30):
        struct.pack_into('>I', label, 4, block)
        disk[block * SECTOR:block * SECTOR + size] = label
    return bytes(disk + body)


def ext2(label='', kib=256, name=None):
    """An ext2 volume with an empty root directory, or with one name in it."""
    size, inodes, root = 1024, 16, 7
    free = kib - 1 - root
    out = bytearray(kib * size)
    # 1: superblock, 2: group descriptor, 3 and 4: bitmaps, 5 and 6: inodes
    struct.pack_into('<11I', out, size, inodes, kib, 0, free, inodes - 10, 1,
                     0, 0, 8192, 8192, inodes)
    struct.pack_into('<HHH', out, size + 54, 0xffff, 0xef53, 1)
    struct.pack_into('<I', out, size + 76, 1)                  # revision
    struct.pack_into('<IH', out, size + 84, 11, 128)
    struct.pack_into('<I', out, size + 96, 2)                  # file types
    struct.pack_into('16s', out, size + 120, label.encode())
    struct.pack_into('<IIIHHH', out, 2 * size, 3, 4, 5, free, inodes - 10, 1)
    out[3 * size] = 0x7f
    out[4 * size:4 * size + 2] = b'\xff\x03'
    inode = 5 * size + 128                                     # number 2
    struct.pack_into('<HHI', out, inode, 0o40755, 0, size)
    struct.pack_into('<HI', out, inode + 26, 2, 2)
    struct.pack_into('<I', out, inode + 40, root)
    struct.pack_into('<IHBB4s', out, root * size, 2, 12, 1, 2, b'.')
    struct.pack_into('<IHBB4s', out, root * size + 12, 2, size - 12, 2, 2,
                     b'..')
    if name:
        entry = root * size + 12
        struct.pack_into('<H', out, entry + 4, 12)
        struct.pack_into('<IHBB', out, entry + 12, 2, size - 24, len(name), 2)
        out[entry + 20:entry + 20 + len(name)] = name.encode()
    return bytes(out)


def efi_app(arch, text, wait=0):
    """A UEFI application that prints TEXT and returns success. Before that it
    waits for an interrupt WAIT times."""
    if arch == 'x86_64':
        machine = 0x8664
        # sub rsp,40; mov rcx,[rdx+64]; lea rdx,[rip+18-n]; call [rcx+8]
        # xor eax,eax; add rsp,40; ret
        code = bytes.fromhex('4883ec28 488b4a40 488d15 11000000 ff5108'
                             '31c0 4883c428 c3').ljust(32, b'\xcc')
        code = b'\xf4' * wait + code            # hlt
    else:
        machine = 0xaa64
        # stp x29,x30,[sp,-16]!; ldr x0,[x1,64]; adr x1,.+24; ldr x2,[x0,8]
        # blr x2; mov x0,0; ldp x29,x30,[sp],16; ret
        code = struct.pack('<8I', 0xa9bf7bfd, 0xf9402020, 0x100000c1,
                           0xf9400402, 0xd63f0040, 0xd2800000, 0xa8c17bfd,
                           0xd65f03c0)
        code = struct.pack('<I', 0xd503207f) * wait + code     # wfi
    return _efi_file(machine, code + text.encode('utf-16le') + b'\0\0')


def efi_path_app():
    """A UEFI application for x86_64 that prints the path of its file and its
    options."""
    # push rbx; push rsi; sub rsp,56; mov rbx,rdx; mov rax,[rdx+96]
    # lea rdx,guid; lea r8,[rsp+32]; call [rax+152]; test rax,rax; jnz out
    # mov rsi,[rsp+32]; mov rdx,[rsi+32]; add rdx,4; mov rcx,[rbx+64]
    # call [rcx+8]; mov rdx,[rsi+56]; test rdx,rdx; jz out; mov rcx,[rbx+64]
    # call [rcx+8]; xor eax,eax; out: add rsp,56; pop rsi; pop rbx; ret
    code = bytes.fromhex(
        '53 56 4883ec38 4889d3 488b4260 488d153d000000 4c8d442420'
        'ff9098000000 4885c0 7526 488b742420 488b5620 4883c204 488b4b40'
        'ff5108 488b5638 4885d2 7409 488b4b40 ff5108 31c0 4883c438 5e 5b c3')
    loaded_image = uuid.UUID('5b1b31a1-9562-11d2-8e3f-00a0c969723b')
    return _efi_file(0x8664, code + loaded_image.bytes_le)


def efi_network_app(text):
    """A UEFI application for x86_64 that asks for the address of 10.0.2.2 with
    the first simple network protocol, and prints TEXT when it has an answer."""
    # push rbx; push rsi; sub rsp,72; mov rsi,rdx; mov rax,[rdx+96]
    # lea rcx,guid; xor edx,edx; lea r8,[rsp+56]; call [rax+320]  LocateProtocol
    # test rax,rax; jnz out; mov rbx,[rsp+56]; mov rcx,rbx; call [rbx+8]  Start
    # xor edx,edx; xor r8d,r8d; mov rcx,rbx; call [rbx+24]  Initialize
    # mov rax,[rbx+120]; mov rax,[rax+552]  CurrentAddress
    # lea r9,packet; mov [r9+22],eax; shr rax,32; mov [r9+26],ax
    # mov qword [rsp+32],0; lea rax,dst; mov [rsp+40],rax
    # lea rax,proto; mov [rsp+48],rax; mov edx,14; mov r8d,60; mov rcx,rbx
    # call [rbx+96]  Transmit; test rax,rax; jnz out
    # again: mov qword [rsp+56],256; xor eax,eax; mov [rsp+32],rax
    # mov [rsp+40],rax; mov [rsp+48],rax; xor edx,edx; lea r8,[rsp+56]
    # lea r9,packet; mov rcx,rbx; call [rbx+104]  Receive
    # test rax,rax; jnz again; cmp dword [packet+18],0x02000406; jne again
    # mov rcx,[rsi+64]; lea rdx,text; call [rcx+8]
    # mov rcx,rbx; call [rbx+40]  Shutdown
    # out: add rsp,72; pop rsi; pop rbx; ret
    code = bytes.fromhex(
        '53564883ec484889d6488b4260488d0ddc00000031d24c8d442438ff9040'
        '0100004885c00f85bf000000488b5c24384889d9ff530831d24531c04889'
        'd9ff5318488b4378488b80280200004c8d0db60000004189411648c1e820'
        '664189411a48c744242000000000488d05910000004889442428488d058b'
        '0000004889442430ba0e00000041b83c0000004889d9ff53604885c07553'
        '48c74424380001000031c048894424204889442428488944243031d24c8d'
        '4424384c8d0d4a0000004889d9ff53684885c075cd813d47000000060400'
        '0275c1488b4e40488d1528010000ff51084889d9ff53284883c4485e5bc3')
    guid = uuid.UUID('a19832b9-ac25-11d3-9a2d-0090273fc14d').bytes_le
    request = struct.pack('>14xHHBBH6x4x6x4B', 1, 0x800, 6, 4, 1, 10, 0, 2, 2)
    data = guid + b'\xff' * 6 + struct.pack('<H', 0x806) + request.ljust(256, b'\0')
    return _efi_file(0x8664, code + data + text.encode('utf-16le') + b'\0\0')


def efi_driver_app(text):
    """A UEFI application for x86_64 that installs a device and a driver, and
    connects them. The driver opens the device. Then it removes the device,
    for which the firmware has to stop the driver, and prints TEXT."""
    # push rbx; push rsi; sub rsp, 72; mov rsi, rdx; mov rbx, [rdx+96]; lea
    # rax, [rip+services]; mov [rax], rbx; lea rcx, [rip+device]; lea rdx,
    # [rip+own]; xor r8d, r8d; mov r9d, 1; call [rbx+128]; lea rcx,
    # [rip+driver]; lea rdx, [rip+binding_guid]; xor r8d, r8d; lea r9,
    # [rip+binding]; lea rax, [rip+supported]; mov [r9], rax; lea rax,
    # [rip+start]; mov [r9+8], rax; lea rax, [rip+stop]; mov [r9+16], rax;
    # call [rbx+128]; mov rcx, [rip+device]; xor edx, edx; xor r8d, r8d; xor
    # r9d, r9d; call [rbx+264]; test rax, rax; jnz out; mov rcx, [rip+device];
    # lea rdx, [rip+own]; mov r8d, 1; call [rbx+144]; test rax, rax; jnz out;
    # cmp dword ptr [rip+stopped], 1; jne out; mov rcx, [rsi+64]; lea rdx,
    # [rip+text]; call [rcx+8]; out:; mov rcx, [rip+driver]; lea rdx,
    # [rip+binding_guid]; lea r8, [rip+binding]; call [rbx+144]; add rsp, 72;
    # pop rsi; pop rbx; ret; supported:; xor eax, eax; cmp rdx, [rip+device];
    # setne al; ret; start:; sub rsp, 56; mov rcx, rdx; mov [rsp+32], rdx; mov
    # qword ptr [rsp+40], 16; lea rdx, [rip+own]; lea r8, [rsp+48]; mov r9,
    # [rip+driver]; mov rax, [rip+services]; call [rax+280]; add rsp, 56; ret;
    # stop:; sub rsp, 40; inc dword ptr [rip+stopped]; mov rcx, rdx; mov r9,
    # rdx; lea rdx, [rip+own]; mov r8, [rip+driver]; mov rax, [rip+services];
    # call [rax+288]; add rsp, 40; ret
    code = bytes.fromhex(
        '53564883ec484889d6488b5a60488d059c010000488918488d0d9a010000'
        '488d154b0100004531c041b901000000ff9380000000488d0d8501000048'
        '8d151e0100004531c04c8d0d34010000488d0591000000498901488d0594'
        '00000049894108488d05c300000049894110ff9380000000488b0d3f0100'
        '0031d24531c04531c9ff93080100004885c07536488b0d25010000488d15'
        'd600000041b801000000ff93900000004885c07517833d1601000001750e'
        '488b4e40488d1511010000ff5108488b0df7000000488d15900000004c8d'
        '05a9000000ff93900000004883c4485e5bc331c0483b15cb0000000f95c0'
        'c34883ec384889d1488954242048c744242810000000488d15630000004c'
        '8d4424304c8b0da7000000488b0590000000ff90180100004883c438c348'
        '83ec28ff05930000004889d14989d1488d152e0000004c8b057700000048'
        '8b0560000000ff90200100004883c428c30f1f440000')
    binding = uuid.UUID('18a031ab-b443-4d1a-a5c0-0c09261e9f71').bytes_le
    own = uuid.UUID('3f0c5a52-6d0e-4d0b-9a43-51f2c8a7e610').bytes_le
    # driver binding protocol, boot services, device, driver, stopped
    data = binding + own + bytes(48 + 4 * 8)
    return _efi_file(0x8664, code + data + text.encode('utf-16le') + b'\0\0')


GLOBAL = '8be4df61-93ca-11d2-aa0d-00e098032b8c'     # of the boot entries
SECURITY = 'd719b2cb-3d3a-4596-a3bc-dad00e67656f'   # of db and dbx


def efi_variables_app(variables, group=GLOBAL, attributes=6, status=False):
    """A UEFI application for x86_64 that sets variables. VARIABLES are (name,
    value) pairs. With STATUS it returns that of the last one."""
    group = uuid.UUID(group).bytes_le
    # push rbx; sub rsp,48; mov rbx,[rdx+88] ... xor eax,eax; add rsp,48
    # pop rbx; ret
    start = bytes.fromhex('53 4883ec30 488b5a58')
    end = bytes.fromhex(('9090' if status else '31c0') + '4883c430 5b c3')
    each = 7 + 7 + 6 + 6 + 7 + 5 + 3
    place = len(start) + each * len(variables) + len(end)
    code, data = start, group
    for name, value in variables:
        at = len(code)
        text = name.encode('utf-16le') + b'\0\0'
        name_at = place + len(data)
        data += text + value
        # lea rcx,name; lea rdx,group; mov r8d,6; mov r9d,size; lea rax,value
        # mov [rsp+32],rax; call [rbx+88]
        code += b'\x48\x8d\x0d' + struct.pack('<i', name_at - (at + 7))
        code += b'\x48\x8d\x15' + struct.pack('<i', place - (at + 14))
        code += b'\x41\xb8' + struct.pack('<I', attributes)
        code += b'\x41\xb9' + struct.pack('<I', len(value))
        code += b'\x48\x8d\x05' + struct.pack(
            '<i', name_at + len(text) - (at + 33))
        code += bytes.fromhex('4889442420 ff5358')
    return _efi_file(0x8664, code + end + data)


def boot_entry(path, partition, active=True):
    """A boot entry for a file on a partition of gpt(), counted from 1."""
    disk = struct.pack('<BBHIQQ16sBB', 4, 1, 42, partition, 0, 0,
                       uuid.UUID(int=partition).bytes_le, 2, 2)
    name = path.encode('utf-16le') + b'\0\0'
    nodes = (disk + struct.pack('<BBH', 4, 4, 4 + len(name)) + name +
             struct.pack('<BBH', 0x7f, 0xff, 4))
    return (struct.pack('<IH', int(active), len(nodes)) +
            'Test'.encode('utf-16le') + b'\0\0' + nodes)


# Machine code of multicast.c
MULTICAST = {
    'x86_64': '''
554889e541574156415541545657534881ece80600000f2975b0488b72404c8b6260488d
3d9b01000048b8b93298a125acd311488d8d60ffffff48890148b89a2d0090273fc14d48
8941084c8d45a831d241ff9424400100004885c00f8548010000488b4da8ff5108488b4d
a831db31d24531c0ff5118b83300000031c94883fb050f94c14883fb020f42c8888c1d70
ffffff48ffc34883fb2075e0488d45a466c7400200000f57f64c8d75984c8dbd20f9ffff
4531ed4183fd02742c4183fd017540488b4da8488d8570ffffff488944242848c7442420
01000000ba020000004531c04531c9eb17488b4da80f11742420ba1000000041b8020000
0041b101ff5130488b4da80f1174242048c74424300000000041b84600000031d24989f9
ff516066c745a42d00bb2c01000048c7459840060000488b4da80f1174242048c7442430
0000000031d24d89f04d89f9ff51684885c0740fb9e803000041ff9424f8000000eb2180
bd20f9ffff33751880bd25f9ffff01750f80bd56f9ffff86750666c745a42b00ffcb75a2
4889f1488d55a4ff560841ffc54183fd030f8514ffffff488b4da8ff512831c00f2875b0
4881c4e80600005b5f5e415c415d415e415f5dc3''',
    'aarch64': '''
fd7bbaa9fc6f01a9fd030091fa6702a9f85f03a9f65704a9f44f05a9ff431ad1285786d2
332040f9353040f90833b4f2a04300d1e2430091a884d5f2e1031faad40d0010683ae2f2
a8031ff848b385d20800b2f2e8e4c7f228b8e9f2a8831ff8a8a240f900013fd6600b00b5
e00b40f9080440f900013fd6e00b40f9e1031faae2031faa080c40f900013fd6e8031faa
69068052aad300d11f1500f1eb179f1a1f0900f12b318b1a4b692838080500911f8100f1
21ffff54f6031f2ab705805218c88052790680527a058052bfe31e78df0a007140010054
df06007101020054e00b40f9a5d300d141008052e2031f2ae3031f2a2400805207000014
e00b40f9010280524200805223008052e4031faae5031faa081840f900013fd6e00b40f9
e1031faac2088052e30314aae4031faae5031faa083040f9e6031faa00013fd69b258052
b7c31e78e00b40f9e2230091e3730091e1031faae4031faae5031faa083440f9e6031faa
f80700f900013fd6a00000b4a87e40f9007d805200013fd609000014e84b4139e9874039
ea7340391f1902712009417a4001597a41000054bac31e787b07007101fdff54680640f9
a15300d1e00313aa00013fd6d6060011df0e007161f8ff54e00b40f9081440f900013fd6
e0031faaff431a91f44f45a9f65744a9f85f43a9fa6742a9fc6f41a9fd7bc6a8c0035fd6''',
}


def router_solicitation(mac=bytes.fromhex('525400123456')):
    """An Ethernet frame that asks for IPv6 routers. They answer to all nodes,
    33:33:00:00:00:01."""
    source = bytes.fromhex('fe80000000000000') + bytes([mac[0] ^ 2]) + \
        mac[1:3] + b'\xff\xfe' + mac[3:]
    dest = bytes.fromhex('ff020000000000000000000000000002')
    message = struct.pack('>BBHI', 133, 0, 0, 0) + b'\x01\x01' + mac
    pseudo = source + dest + struct.pack('>II', len(message), 58) + message
    total = sum(struct.unpack('>%dH' % (len(pseudo) // 2), pseudo))
    while total >> 16:
        total = (total & 0xffff) + (total >> 16)
    message = message[:2] + struct.pack('>H', total ^ 0xffff) + message[4:]
    return (b'\x33\x33\0\0\0\2' + mac + b'\x86\xdd' +
            struct.pack('>IHBB', 0x60000000, len(message), 58, 255) +
            source + dest + message)


def efi_multicast_app(arch):
    """Receives multicasts with the simple network protocol, see
    multicast.c."""
    return _efi_file({'x86_64': 0x8664, 'aarch64': 0xaa64}[arch],
                     bytes.fromhex(MULTICAST[arch]) + router_solicitation())


# Machine code of kernel.c
KERNEL = {
    'x86_64': '''
554889e541574156415541545657534881ecb80000004889d7488b72404c8b4a604c8b7e
08488d8540ffffff488945b048c745b80000000049b8a1311b5b6295d211488d9560ffff
ff4c890249b88e3f00a0c969723b4c89420849b8c1c00640b3fc3e404c8945a049b8996d
4a6c8724e06d4c8945a849b80403140027e468554c890049b8fc683d4fac74ca554c8940
0849b85231cc687fff04004c894010488d9d78ffffff4989d84c894d9841ff9198000000
488b03488b50384889f141ffd7488d55c466c74202000066c7027c004889f141ffd7488b
47684885c074604531f641bd41000000488d5dc44531e4488b4f70428b0c3131d281f930
2d9deb0f95c281f971e868888d545241410f44d5668955c40fb755c46683fa41740881f9
d521b6b1750d4889f14889da41ffd7488b476849ffc44983c6184939c472b0488d55c466
c7027c004889f141ffd7488d4da0488d55b04c8d45884c8b659841ff9424b80000004885
c00f85bb000000488b4d88488d55a0488d7d804989f841ff942498000000488b0f488b55
b048c744242000000000488d5db84531c04989d9ff11488b134c8d7590b9040000004d89
f041ff542440488b0f488b55b0498b0648894424204531c04989d9ff114885c075584883
7db800744231db41be3b000000488d7dc4488b45900fb604188d5081b93f00000080faa1
720289c13c0a410f44ce0fb6c1668945c44889f14889fa41ffd748ffc3483b5db872ca48
8d55c466c7027c004889f141ffd731c04881c4b80000005b5f5e415c415d415e415f5dc3''',
    'aarch64': '''
ff8303d1fd7b08a9fd030291293486d2a8e300d16963abf2f44f0da9e81700f9c8f187d2
332040f90800b4f249acd2f2fc6f09a92839cdf2493ae2f2fa670aa9486ee7f2f85f0ba9
2a3040f9f6570ca9750640f9f40301aaff0f00f9a14300d1e2030191a9031ff8a8831ff8
281898d2c800a8f26896dff2c807e8f2a8031ef828b38dd24889adf2e890c4f208bcedf2
a8831ef8886080d28802a0f2e884dcf208adeaf2a8831cf8881f8dd2a8e7a9f28895cef2
48b9eaf2a8031df8482a86d28819adf2e8efdff28800e0f2a8831df8484d40f9ea0700f9
00013fd6e82340f9e00313aa011d40f9a0023fd6880f8052e1530091e00313aaff2f0079
e82b0079a0023fd6883640f9c80300b41aa685523b0e9d52b63a8452f8031faaf9031faa
ba73bd721b0db1729c08805237088052d636b672893a40f9296978b83f011a6b24115b7a
ea029c1aea2b0079ea2b40795f050171600000543f01166ba1000054e1530091e00313aa
a0023fd6883640f939070091186300913f0308ebc3fdff54880f8052e1530091e00313aa
e82b0079a0023fd6f40740f9a08300d1e1a30091e2e30091885e40f900013fd6200600b5
884e40f9e01f40f9a18300d1e2c3009100013fd6e18342a9e3630091e2031faae4031faa
080040f900013fd6882240f9e10f40f9e28300918000805200013fd6e18342a9e3630091
e41340f9e2031faa080040f900013fd6400300b5e80f40f9680200b4f4031faaf6078052
77078052e81340f9e1530091e00313aa0869743809fd01513f7d0131c932881a1f290071
e802891ae82b0079a0023fd6e80f40f9940600919f0208eb43feff54880f8052e1530091
e00313aae82b0079a0023fd6f44f4da9e0031faaf6574ca9f85f4ba9fa674aa9fc6f49a9
fd7b48a9ff830391c0035fd6''',
}


def efi_kernel(arch):
    """Stands in for a Linux kernel: prints its options, and the RAM disk that
    it gets from the firmware. See kernel.c."""
    return _efi_file({'x86_64': 0x8664, 'aarch64': 0xaa64}[arch],
                     bytes.fromhex(KERNEL[arch]))


# Machine code of client-sparc32.c
CLIENT = '''
841000088348000082286f1f81886d0001000000010000000100000081902002010000000100
0000010000001d00017f9c13a3a0bc10000010800002901000029de3bf6082102100fa06201c
c280408083286004c280440005000140832860040900014182087fc08220400286004002c680
c400c62080008400a00480a0800432bffffc8600400209000140390033ff84102000881123f8
353f800033004400b81723ff37000141c20100008608600380a0e00132800009821020008728
a0108610c01a8600c01980a0c01c388000878328600482102000c220801b8400a00480a0a100
32bffff2c2010000050000148410a04103000140370033ff861063f839000141c420c0008810
63fc84102000353fc00033004400b616e3ffb8172100c20100008608600380a0e00132800009
821020008728a0108610c01a8600c01980a0c01b3880006e8328600482102000c220801c8400
a00480a0a10032bffff2c2010000070001408610e3fc030000148810605182106001c820c000
07000100c220c0000300001086102400c2a08080c0a0c0609210200bc2062060110000109fc0
4000901223d8c2074000f80760049fc04000901020009fc7000001000000c207601413000010
9fc04000921263c0c2062094b41000084000006ff60040009210001a94100008f80620b89fc7
00009010001bc206206092102001350000109fc040009016a3e8c2074000901020009fc04000
37000010b616e3f0b8100008b416a3e880a720003280003ac2076008c206207c9a1020009810
2000961020009410200092102000110000109fc04000901223f8c406207003017d78c6008000
82106100c800800080a10003128000050100000082807fff12bffffb01000000c800800080a1
00031280003ac206206011000010901223b0c400800080a08003128000039210200b9210200e
9fc0400001000000c206206c9fc0400001000000c206206092102005110000119fc040009012
2008c20620749fc040000100000081c7e00881e8000082087fc082004002c280440010bfff7a
c220801b82087fc082004002c280440010bfff93c220801c9210001b9fc040009010001c80a2
203f1880000bb2100008c207600c9210001b9407bfc09fc040009010001cc206206092067fff
9fc040009007bfc0c2062060921020019fc040009010001ac20760049fc040009010001c10bf
ffafb81000081100001010bfffc9901223c8d082040081c3e00801000000912a200481c3e008
900a3fc082102000c44a000180a0a00032bffffe8200600181c3e008901000017c6e6f207469
636b737c656e647c000000000000000000007c7469636b737c656e647c00000000006f776e20
7461626c65737c00000000007c000000000000006e616d6500000000642320313233202e6400
0000000000006261636b7c00'''


# Machine code of client-map-sparc32.S
CLIENT_MAP = '''
9de3bfa0a0100018e20420a49010000092100000150000109fc4400017000400921000084000
00029003e01ce204207c9fc440000100000081c7e00881e800002e22206d6170202220647570
20752e206c4020752e202e22207c2200'''


# save %sp, -96, %sp; ld [%i0 + 0x7c], %g1; 1: call 2f; nop
# 2: jmpl %g1, %o7; add %o7, str - 1b, %o0; ret; restore
# str: .asciz "10 d# 16 = if .\" in hex|\" then not-a-word"
BAD_CLIENT = (
    '9de3bfa0c206207c40000002010000009fc040009003e01881c7e00881e80000'
    '3130206423203136203d206966202e2220696e206865787c22207468656e206e'
    '6f742d612d776f7264000000'
)

# save %sp, -96, %sp; ld [%i0 + 0x74], %g1; jmpl %g1, %o7; nop; ret; restore
HALT_CLIENT = '9de3bfa0c20620749fc040000100000081c7e00881e80000'

# Resets both serial chips, as Solaris does when it ends, and halts
RESET_HALT_CLIENT = (
    '9de3bfa0211c4400a0142004a2102009e2ac0400a21020c0e2ac0400211c4000'
    'a0142004a2102009e2ac0400a21020c0e2ac0400c20620749fc0400001000000'
)

# Gives the timer of an SS-5 to user programs, stops it, and halts
CLOCK_HALT_CLIENT = (
    '9de3bfa0211c7400a2102001251c7440a414a010e2a48400c0a40400c2062074'
    '9fc0400001000000'
)

# Sets the hook for "sync", switches to its own context table at 0x5000, puts
# "K" into %g7 and calls the prompt; halts after "go". The hook prints %g7, or
# "M" if the context table is not the one at 0x5000, and its argument, which it
# erases.
SYNC_CLIENT = (
    '9de3bfa040000002a203e058e0062078e2240000a4102100e6848080a72ce004'
    'e884c4002b000014e8a54400ab356004eaa48080a6102400c0a4c0608c100018'
    '8e10204be006206c9fc4000001000000e00620749fc40000010000009de3bfa0'
    'a4102100e684808080a4e50002800003901000079010204de001a05c9fc40000'
    'a8100018d00d000080a2200002800005c02d00009fc40000a805200130bffffa'
    '81c7e00881e80000'
)

# Calls the prompt, then setprop with the node at SETPROP_DATA, "boot-file" and
# "fromprog", and puts the result behind the node; again after each "go"
SETPROP_CLIENT = (
    '9de3bfa040000002a203e038e006206c9fc4000001000000e006201ce0042010'
    'd004400092046008940460149fc400009610200910bffff6d024600400000000'
    '00000000626f6f742d66696c6500000066726f6d70726f6700000000'
)
SETPROP_DATA = 0x4000 + 0x3c


def sparc32_client(code=CLIENT):
    """An ELF file for the option -kernel. QEMU loads it to 0x4000."""
    code = bytes.fromhex(code)
    base = 0xf0004000
    return b'\x7fELF' + bytes([1, 2, 1]) + bytes(9) + \
        struct.pack('>HHIIIIIHHHHHH', 2, 2, 1, base, 52, 0, 0,
                    52, 32, 1, 0, 0, 0) + \
        struct.pack('>8I', 1, 84, base, base, len(code), len(code), 7, 4) + \
        code


def _pages(data, size=4096):
    return data + bytes(-len(data) % size)


def android_boot(kernel=b'', ramdisk=b'', cmdline='', version=4):
    """An Android boot image"""
    head = struct.pack('<8sIIII16xI1536sI', b'ANDROID!', len(kernel),
                       len(ramdisk), 0, 1584 if version == 4 else 1580,
                       version, cmdline.encode(), 0)
    return _pages(_pages(head) + _pages(kernel) + _pages(ramdisk))


def android_vendor_boot(ramdisks, cmdline='', config=b'', version=4):
    """An Android vendor boot image. RAMDISKS are (type, contents) pairs."""
    data = b''.join(contents for _, contents in ramdisks)
    table = b''
    offset = 0
    for kind, contents in ramdisks:
        table += struct.pack('<III96x', len(contents), offset, kind)
        offset += len(contents)
    if version == 3:
        table = config = b''
    head = struct.pack('<8sIIIII2048sI16sIIQ', b'VNDRBOOT', version, 2048, 0,
                       0, len(data), cmdline.encode(), 0, b'',
                       2128 if version == 4 else 2112, 5, 0)
    if version == 4:
        head += struct.pack('<IIII', len(table), len(ramdisks), 108,
                            len(config))
    image = b''.join(_pages(part, 2048)
                     for part in (head, data, b'dtb..', table, config))
    return _pages(image)


def android_vbmeta(descriptors=b'', flags=0):
    """An AVB structure without a signature"""
    head = struct.pack('>4sIIQQI', b'AVB0', 1, 0, 64, len(descriptors), 0)
    head += bytes(64) + struct.pack('>QQQI', 0, len(descriptors), 0, flags)
    return head.ljust(256, b'\0') + b'A' * 64 + descriptors


def android_chain(partition, key=b''):
    """A descriptor for a partition that has its own AVB structure"""
    name = partition.encode()
    body = struct.pack('>IIII60x', 1, len(name), len(key), 0) + name + key
    body += bytes(-len(body) % 8)
    return struct.pack('>QQ', 4, len(body)) + body


def android_hash(partition, contents, salt=b'salt'):
    """A descriptor with the digest of a boot image"""
    name = partition.encode()
    digest = hashlib.sha256(salt + contents).digest()
    body = struct.pack('>Q32sIIII60x', len(contents), b'sha256', len(name),
                       len(salt), len(digest), 0) + name + salt + digest
    body += bytes(-len(body) % 8)
    return struct.pack('>QQ', 2, len(body)) + body


def android_footer(contents, vbmeta, size):
    """A partition of SIZE bytes with CONTENTS and its AVB structure"""
    footer = struct.pack('>4sIIQQQ28x', b'AVBf', 1, 0, len(contents),
                         len(_pages(contents)), len(vbmeta))
    return (_pages(contents) + vbmeta).ljust(size - 64, b'\0') + footer


def android_misc(slots=None, command=''):
    """The partition misc. SLOTS are (priority, tries, successful)."""
    data = command.encode().ljust(2048, b'\0')
    if slots:
        control = struct.pack('<4sIBBxx', b'_a', 0x42414342, 1, len(slots))
        for priority, tries, good in slots:
            control += bytes([priority | tries << 4 | good << 7, 0])
        control = control.ljust(28, b'\0')
        data += control + struct.pack('<I', binascii.crc32(control))
    return data.ljust(65536, b'\0')


def _efi_file(machine, code):
    size = (len(code) + 511) & ~511
    pages = (size + 4095) & ~4095
    code = code.ljust(size, b'\0')
    # An empty relocation block, so that the image can go anywhere
    reloc = struct.pack('<IIHH', 0x1000, 12, 0, 0).ljust(512, b'\0')
    dos = b'MZ'.ljust(60, b'\0') + struct.pack('<I', 64)
    coff = struct.pack('<4sHHIIIHH', b'PE\0\0', machine, 2, 0, 0, 0, 240,
                       0x22)
    optional = struct.pack('<HBBIIIIIQIIHHHHHHIIIIHHQQQQII', 0x20b, 0, 0,
                           size, 512, 0, 0x1000, 0x1000, 0x400000, 0x1000,
                           512, 0, 0, 0, 0, 0, 0, 0, 0x2000 + pages, 512, 0, 10, 0x140,
                           0x100000, 0x1000, 0x100000, 0x1000, 0, 16)
    dirs = [(0, 0)] * 16
    dirs[5] = (0x1000 + pages, 12)
    optional += b''.join(struct.pack('<II', *d) for d in dirs)
    assert len(optional) == 240

    def section(name, rva, offset, flags, size=512):
        return struct.pack('<8sIIIIIIHHI', name, size, rva, size, offset, 0, 0,
                           0, 0, flags)
    head = (dos + coff + optional +
            section(b'.text', 0x1000, 512, 0x60000020, size) +
            section(b'.reloc', 0x1000 + pages, 512 + size, 0x42000040))
    return head.ljust(512, b'\0') + code + reloc


ESP = uuid.UUID('c12a7328-f81f-11d2-ba4b-00a0c93ec93b')
BASIC = uuid.UUID('ebd0a0a2-b9e5-4433-87c0-68b6b72699c7')


def gpt(parts, start=2048):
    """A disk with a GPT. PARTS are (type uuid, contents) pairs, or have a name
    as well."""
    body = bytearray()
    entries = bytearray(128 * 128)
    lba = start
    for i, (kind, contents, *name) in enumerate(parts):
        name = name[0] if name else 'part%d' % (i + 1)
        sectors = len(contents) // SECTOR
        struct.pack_into('<16s16sQQQ72s', entries, i * 128, kind.bytes_le,
                         uuid.UUID(int=i + 1).bytes_le, lba, lba + sectors - 1,
                         0, name.encode('utf-16le'))
        body += contents
        lba += sectors
    total = lba + 33

    def header(mine, other, table):
        def pack(crc):
            return struct.pack('<8sIIIIQQQQ16sQIII', b'EFI PART', 0x10000, 92,
                               crc, 0, mine, other, 34, total - 34,
                               uuid.UUID(int=99).bytes_le, table, 128, 128,
                               binascii.crc32(entries))
        return pack(binascii.crc32(pack(0))).ljust(SECTOR, b'\0')

    protective = bytearray(SECTOR)
    protective[446:462] = struct.pack('<B3sB3sII', 0, b'\0\x02\0', 0xee,
                                      b'\xff\xff\xff', 1, total - 1)
    protective[510:512] = b'\x55\xaa'
    out = bytes(protective) + header(1, total - 1, 2) + bytes(entries)
    return (out.ljust(start * SECTOR, b'\0') + bytes(body) + bytes(entries) +
            header(total - 1, 1, total - 33))
