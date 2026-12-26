#!/usr/bin/env python3
#
# Make the fonts of the console from the BDF files of the Terminus Font
#
# Copyright (C) 2026 Stefan Reinauer
#
# See the file "COPYING" for further information about
# the copyright and warranty status of this work.
#
"""Usage: gen-fonts.py <directory with ter-u16b.bdf ...> [<output directory>]

Writes font_<width>x<height>.bin with 256 characters in the order of code
page 437. Each line of a character starts at a new byte, and the leftmost
pixel is the highest bit.

The strokes are two pixels wide in all sizes. In the largest one, that is
the normal weight and not the bold one.
"""

import os
import re
import sys

FILES = ['ter-u16b.bdf', 'ter-u20b.bdf', 'ter-u24b.bdf', 'ter-u28b.bdf',
         'ter-u32n.bdf']

# What the PC shows for the control characters
LOW = ('\0\u263a\u263b\u2665\u2666\u2663\u2660\u2022\u25d8\u25cb\u25d9\u2642'
       '\u2640\u266a\u266b\u263c\u25ba\u25c4\u2195\u203c\u00b6\u00a7\u25ac'
       '\u21a8\u2191\u2193\u2192\u2190\u221f\u2194\u25b2\u25bc')


def codepoints():
    chars = LOW + bytes(range(32, 256)).decode('cp437')
    return [ord(c) for c in chars.replace('\x7f', '\u2302')]


def convert(path):
    with open(path, encoding='latin-1') as f:
        text = f.read()
    width, height = map(int, re.search(r'FONTBOUNDINGBOX (\d+) (\d+)',
                                       text).groups())
    glyphs = {}
    for code, box, rows in re.findall(
            r'ENCODING (\d+)\n.*?BBX (\d+ \d+) .*?BITMAP\n(.*?)ENDCHAR',
            text, re.S):
        assert box == '%d %d' % (width, height), (path, code, box)
        glyphs[int(code)] = bytes.fromhex(rows.replace('\n', ''))
    size = (width + 7) // 8 * height
    data = bytes(size)                  # character 0 is empty
    for code in codepoints()[1:]:
        assert len(glyphs[code]) == size, (path, code)
        data += glyphs[code]
    return width, height, data


def main():
    if len(sys.argv) not in (2, 3):
        sys.exit(__doc__)
    out = sys.argv[2] if len(sys.argv) == 3 else '.'
    for name in FILES:
        width, height, data = convert(os.path.join(sys.argv[1], name))
        with open(os.path.join(out, 'font_%dx%d.bin' % (width, height)),
                  'wb') as f:
            f.write(data)


if __name__ == '__main__':
    main()
