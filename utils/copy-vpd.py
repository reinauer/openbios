#!/usr/bin/env python3
"""Copy the vital product data of a Chromebook into an OpenBIOS image.

The factory writes the serial number, the transmit limits of the Wi-Fi card
and the calibration of the sensors to the area RO_VPD of the flash. A new
coreboot image with OpenBIOS has this area, but it is empty. Fill it from a
copy of the flash of the same machine, with the firmware from Google or any
other that kept the area:

    copy-vpd.py chromeos.rom openbios.rom               # changes openbios.rom
    copy-vpd.py chromeos.rom openbios.rom -o new.rom    # makes a new file

Everything outside of RO_VPD stays as it is. The area is copied as a whole,
because operating systems read it, too. It holds secrets of the machine, so
do not share an image with it. A recovery image from Google does not help:
the data exists only in the flash of the machine.

Copyright (C) 2026 Stefan Reinauer

See the file "COPYING" for further information about
the copyright and warranty status of this work.
"""

import argparse
import os
import struct
import sys

AREA = 'RO_VPD'
MAX_FLASH = 64 << 20
INFO_OFFSET = 0x600                     # where OpenBIOS expects the list
INFO_MAGIC = b'\xfe\x09\x01gVpdInfo\x04'
USED = {'serial_number': 'the serial number is not shown',
        'wifi_sar': 'Wi-Fi does not know the transmit limits'}


def read_image(name):
    if os.path.getsize(name) > MAX_FLASH:
        raise ValueError(f'{name}: too large for a copy of the flash')
    with open(name, 'rb') as f:
        return f.read()


def flash_map(data, name):
    """Return {area: (offset, size)} of the flash map."""
    pos = data.find(b'__FMAP__')
    while pos >= 0:
        areas = {}
        if pos + 56 <= len(data) and data[pos + 8] == 1:
            count, = struct.unpack_from('<H', data, pos + 54)
            if pos + 56 + 42 * count <= len(data):
                for i in range(count):
                    offset, size, area = struct.unpack_from(
                        '<II32s', data, pos + 56 + 42 * i)
                    area = area.split(b'\0')[0].decode('latin1')
                    areas[area] = (offset, size)
        # The map says where it is, this tells it from a stray copy
        if AREA in areas and areas.get('FMAP', (pos,))[0] == pos:
            if sum(areas[AREA]) > len(data):
                raise ValueError(f'{name}: {AREA} is not within the file')
            return areas
        pos = data.find(b'__FMAP__', pos + 1)
    raise ValueError(f'{name}: no flash map with the area {AREA}')


def entries(vpd, name):
    """Return {key: value} of the strings in the area."""
    pos = INFO_OFFSET + len(INFO_MAGIC) + 4
    if vpd[INFO_OFFSET:pos - 4] != INFO_MAGIC:
        raise ValueError(f'{name}: {AREA} holds no product data')
    end = pos + struct.unpack_from('<I', vpd, pos - 4)[0]
    if end > len(vpd):
        raise ValueError(f'{name}: {AREA} is damaged')

    def string():
        nonlocal pos
        length = 0
        while True:
            if pos >= end:
                raise ValueError(f'{name}: {AREA} is damaged')
            byte = vpd[pos]
            pos += 1
            length = length << 7 | byte & 0x7f
            if not byte & 0x80:
                break
        if length > end - pos:
            raise ValueError(f'{name}: {AREA} is damaged')
        pos += length
        return vpd[pos - length:pos]

    found = {}
    while pos < end and vpd[pos] in (0x01, 0xfe):
        kind = vpd[pos]
        pos += 1
        key, value = string(), string()
        if kind == 0x01:
            found[key.decode('latin1')] = value
    if pos < end and vpd[pos] not in (0x00, 0xff):
        raise ValueError(f'{name}: {AREA} is damaged')
    return found


def main():
    parser = argparse.ArgumentParser(
        description=__doc__,
        formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('source', help='copy of the flash of the Chromebook')
    parser.add_argument('image', help='coreboot image with OpenBIOS')
    parser.add_argument('-o', '--output',
                        help='write the result here, do not change the image')
    parser.add_argument('-f', '--force', action='store_true',
                        help='replace other product data in the image')
    args = parser.parse_args()

    source = read_image(args.source)
    offset, size = flash_map(source, args.source)[AREA]
    vpd = source[offset:offset + size]
    found = entries(vpd, args.source)
    if not any(key in found for key in USED):
        raise ValueError(f'{args.source}: {AREA} has nothing that OpenBIOS uses')

    image = read_image(args.image)
    offset, room = flash_map(image, args.image)[AREA]
    if room != size:
        raise ValueError(f'{AREA} has {size:#x} bytes in {args.source}, '
                         f'but {room:#x} in {args.image}')
    old = image[offset:offset + size]
    if old != vpd and old.strip(b'\xff') and old.strip(b'\0') \
            and not args.force:
        raise ValueError(f'{args.image}: {AREA} has other data already, '
                         'use --force to replace it')

    if args.output:
        if os.path.exists(args.output) and \
                os.path.samefile(args.output, args.source):
            raise ValueError('the output would replace the source')
        fd = os.open(args.output, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
        with os.fdopen(fd, 'wb') as f:
            f.write(image[:offset] + vpd + image[offset + size:])
    elif old != vpd:
        with open(args.image, 'r+b') as f:
            f.seek(offset)
            f.write(vpd)

    # The values are private, so only show the names
    for key, value in found.items():
        print(f'  {key} ({len(value)} bytes)')
    for key, effect in USED.items():
        if key not in found:
            print(f'warning: no {key}, {effect}', file=sys.stderr)
    print(f'{AREA} is in {args.output or args.image} at {offset:#x}')


if __name__ == '__main__':
    try:
        main()
    except (OSError, ValueError) as error:
        sys.exit(f'copy-vpd.py: {error}')
