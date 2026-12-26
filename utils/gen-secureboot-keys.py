#!/usr/bin/env python3
"""Make the files with the keys for UEFI Secure Boot.

The setup screen installs them from the CBFS of coreboot. Each file is a list
of signatures as the UEFI specification has it. The keys can be certificates
(DER), such lists, or signed updates of a list, for example of dbx. Of the
latter only the list is used.

    gen-secureboot-keys.py --pk pk.der --kek a.der b.der --db c.der \
        --dbx dbxupdate.bin -o keys
    cbfstool coreboot.rom add -t raw -f keys/PK -n secureboot/PK

Copyright (C) 2026 Stefan Reinauer

See the file "COPYING" for further information about
the copyright and warranty status of this work.
"""

import argparse
import os
import struct
import sys
import uuid

X509 = uuid.UUID('a5c059a1-94e4-4aa7-87b5-ab155c2bf072').bytes_le
PKCS7 = uuid.UUID('4aafd29d-68df-49ee-8aa9-347d375665a7').bytes_le
MICROSOFT = '77fa9abd-0359-4d32-bd60-28f4e78f784b'


def entries(data, name):
    """Yields (type, entry with its owner)."""
    while data:
        if len(data) < 28:
            sys.exit('%s: the list is cut off' % name)
        kind = data[:16]
        size, header, each = struct.unpack_from('<III', data, 16)
        if (size > len(data) or size < 28 + header or each <= 16 or
                (size - 28 - header) % each):
            sys.exit('%s: not a list of signatures' % name)
        for at in range(28 + header, size, each):
            yield kind, data[at:at + each]
        data = data[size:]


def read(name, owner):
    with open(name, 'rb') as f:
        data = f.read()
    # The certificate is all of the file
    if data[:2] == b'\x30\x82' and len(data) == 4 + int.from_bytes(
            data[2:4], 'big'):
        return [(X509, owner + data)]
    # A time and a signature come before the list
    if data[24:40] == PKCS7:
        size, revision, kind = struct.unpack_from('<IHH', data, 16)
        if (revision, kind) == (0x200, 0xef1):
            data = data[16 + size:]
    return list(entries(data, name))


def make_list(found):
    """Entries of the same type and size share a header."""
    groups = {}
    for kind, entry in found:
        group = groups.setdefault((kind, len(entry)), [])
        # The owner does not make a difference
        if entry[16:] not in [e[16:] for e in group]:
            group.append(entry)
    return b''.join(
        kind + struct.pack('<III', 28 + size * len(group), 0, size) +
        b''.join(group) for (kind, size), group in groups.items())


def main():
    parser = argparse.ArgumentParser(
        description=__doc__.split('\n')[0])
    parser.add_argument('--pk', nargs=1, required=True)
    for name in 'kek', 'db':
        parser.add_argument('--' + name, nargs='+', required=True)
    parser.add_argument('--dbx', nargs='+', default=[])
    parser.add_argument('--owner', default=MICROSOFT, type=uuid.UUID,
                        help='GUID for certificates (default: Microsoft)')
    parser.add_argument('-o', '--output', default='.')
    args = parser.parse_args()
    os.makedirs(args.output, exist_ok=True)
    for name, files in (('PK', args.pk), ('KEK', args.kek), ('db', args.db),
                        ('dbx', args.dbx)):
        found = [e for file in files for e in read(file, args.owner.bytes_le)]
        if not found:
            continue
        data = make_list(found)
        with open(os.path.join(args.output, name), 'wb') as f:
            f.write(data)
        print('%-4s%5d entries, %6d bytes' % (
            name, sum(1 for _ in entries(data, name)), len(data)))


if __name__ == '__main__':
    main()
