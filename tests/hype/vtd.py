"""Test VT-d translation in a disposable Q35 VM with QEMU's EDU device.

No firmware word enables VT-d. This fixture controls a machine created
only for this test and uses the legacy root and context table format.
"""

import re


def check_dma(c, number):
    def forth(line):
        out = c.command(line)
        assert out.strip() == 'ok', (line, out)

    def value(expr):
        return number(c, expr)

    # The only endpoint in the test's translation tables is 00:05.0.
    report = c.command('.vtd')
    assert 'translation-on=0 remap-on=0' in report, report
    match = re.search(r'DRHD segment=0 base=([0-9a-fA-F]+)', report)
    assert match and report.count('DRHD') == 1, report
    assert value('80002800 cf8 iol! cfc iol@') == 0x11e81234
    bar = value('80002810 cf8 iol! cfc iol@') & 0xfffffff0
    assert bar and value(f'{bar:x} rl@ ffff and') == 0xed
    forth(f'{bar:x} constant edu')
    forth(f'{match[1]} constant iommu')
    assert value('iommu 8 + rl@ 400 and') == 0x400  # four levels
    assert value('iommu 1c + rl@') == 0
    assert value('iommu 34 + rl@') == 0

    # Root, context, four levels of translation, two test pages.
    mem = value('9000 alloc-mem')
    assert 0 < mem < 0xffff7000
    forth(f'{(mem+4095)&~4095:x} constant pages')
    forth('pages 8000 erase')
    forth('pages 1001 + pages !')
    forth('pages 2001 + pages 1280 + ! 102 pages 1288 + !')
    for level in range(2, 5):
        forth(f'pages {level+1}003 + pages {level}000 + !')
    forth('pages 6003 + pages 5008 + ! pages 7001 + pages 5010 + !')
    forth('12345678 pages 6000 + l! 55555555 pages 7000 + l!')
    forth('pages iommu 20 + ! 40000000 iommu 18 + rl!')
    assert value('iommu 1c + rl@ 40000000 and') == 0x40000000
    forth('80000000 iommu 18 + rl!')
    assert value('iommu 1c + rl@ 80000000 and') == 0x80000000
    forth('80002804 cf8 iol! cfc iow@ 4 or cfc iow!')
    forth(': dma edu 98 + rl! 100 0 do edu 98 + rl@ 1 and 0= if leave then 1 ms loop ;')
    forth('4 edu 90 + rl! 1000 edu 80 + rl! 40000 edu 88 + rl! 1 dma')
    assert value('edu 98 + rl@ 1 and') == 0
    forth('40000 edu 80 + rl! 1004 edu 88 + rl! 3 dma')
    assert value('edu 98 + rl@ 1 and') == 0
    assert value('pages 6004 + l@') == 0x12345678
    assert value('iommu 34 + rl@') == 0

    # A write to a read-only page must leave the sentinel intact and
    # report the correct requester and IOVA in the fault record.
    # QEMU may print the expected permission fault to the serial log.
    out = c.command('2000 edu 88 + rl! 3 dma')
    assert out.strip().endswith('ok'), out
    assert value('edu 98 + rl@ 1 and') == 0
    assert value('pages 7000 + l@') == 0x55555555
    assert value('iommu 34 + rl@ 2 and') == 2
    forth('iommu 8 + @ 18 rshift 3ff and 4 lshift iommu + constant record0')
    assert value('record0 @ fff invert and') == 0x2000
    assert value('record0 8 + rl@ ffff and') == 0x28
    # Revoke the first mapping while the device is idle. Move the same
    # IOVA to a different page and verify that the old page stays intact.
    forth('80002804 cf8 iol! cfc iow@ 4 invert and cfc iow!')
    forth('80000000 record0 c + rl!')
    assert value('iommu 34 + rl@ 2 and') == 0
    forth('0 pages 5010 + ! pages 7003 + pages 5008 + !')
    forth('iommu 10 + rl@ 8 rshift 3ff and 4 lshift iommu + 8 + constant iotlb')
    forth('9000000000000000 iotlb !')
    assert value('iotlb @ 8600000000000000 and') == 0x0200000000000000
    forth('80002804 cf8 iol! cfc iow@ 4 or cfc iow!')
    forth('1008 edu 88 + rl! 3 dma')
    assert value('edu 98 + rl@ 1 and') == 0
    assert value('pages 6008 + l@') == 0
    assert value('pages 7008 + l@') == 0x12345678
    assert value('iommu 34 + rl@') == 0
    forth('80002804 cf8 iol! cfc iow@ 4 invert and cfc iow!')
    forth('0 iommu 18 + rl!')
    assert value('iommu 1c + rl@ 80000000 and') == 0
    # The harness terminates the emulator here. No table or page reuse.
