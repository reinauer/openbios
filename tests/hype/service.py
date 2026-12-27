"""Exercise a private block service with a minimal guest split ring."""


def check_service(expect, pinned=False):
    expect('d# 32 mb create-domain', 'Created domain 1')
    expect('d# 32 mb create-domain', 'Created domain 2')
    expect('1 1 serve-disk', 'Need two distinct domains')
    expect('1 2 serve-disk', 'Disk service connected')
    expect('2 1 serve-disk', 'Need an unused server')
    if pinned:
        expect('1 pin-service', 'pinned to APIC 1')
    expect('1 start-domain', 'Domain started')
    expect('1 console', 'Disk service has no console')
    expect('2 start-domain', 'Domain started')
    expect('2 console', 'OF Hype guest')
    # Table, available ring, used ring, header, payload and status.
    for cmd in (
        ': vr! disk-base + rl! ;',
        '100000 6000 erase 1 24 vr! 1 20 vr! f 70 vr!',
        '8 38 vr! 100000 80 vr! 101000 90 vr! 102000 a0 vr!',
        '103000 100000 l! 10 100008 l! 10001 10000c l!',
        '104000 100010 l! 200 100018 l!',
        '105000 100020 l! 1 100028 l! 2 10002c l!',
        '1 44 vr! 7fff 103008 l!',
        ': submit ff 105000 c! 101002 dup w@ 1+ swap w! 0 50 vr! 105000 c@ . ;',
        ': fetch 0 103000 l! 20003 10001c l! 0 104000 l! submit 104000 l@ . ;',
    ):
        expect(cmd, ' ok')
    expect('1 103000 l! 20001 10001c l! 12345678 104000 l! submit', ' 0  ok')
    expect('fetch', ' 0 12345678  ok')
    expect('8000 103008 l! fetch', ' 1 0  ok')
    expect('detach', 'Detached from domain 2')
    expect('1 show-registers', f'requests=2 cpu={int(pinned)}')
    expect('1 stop-domain', 'Domain stopped')
    expect('2 console', 'Ctrl-]')
    expect('7fff 103008 l! fetch', ' 1 0  ok')
    expect('detach', 'Detached from domain 2')
    expect('1 start-domain', 'Domain started')
    expect('2 console', 'Ctrl-]')
    expect('fetch', ' 0 12345678  ok')
    expect('detach', 'Detached from domain 2')
    expect('1 stop-domain', 'Domain stopped')
    expect('1 destroy-domain', 'Domain destroyed')
    expect('d# 32 mb create-domain', 'Created domain 1')
    expect('show-domains', 'vda (offline)')
    expect('2 console', 'Ctrl-]')
    expect('fetch', ' 1 0  ok')
    expect('detach', 'Detached from domain 2')
    expect('2 reset-domain', 'Domain reset')
    expect('1 2 serve-disk', 'Disk service connected')
    for domain in (1, 2):
        expect(f'{domain} destroy-domain', 'Domain destroyed')
