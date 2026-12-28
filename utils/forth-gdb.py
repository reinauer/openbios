# Forth words of a running OpenBIOS in gdb
#
# Copyright (C) 2026 Stefan Reinauer
#
# See the file "COPYING" for further information about
# the copyright and warranty status of this work.
#
# Load the ELF file with the symbols (*.nostrip in the obj-* directory) into
# gdb, then "source utils/forth-gdb.py". See Documentation/README.debugger.

import re

import gdb

# struct vtf_hdr in kernel/vtf_image.h, in cells
LINK, FLAGS, XT, CLEN, NLEN, NAMEPTR, BODY, HDR_CELLS = 0, 1, 2, 3, 8, 9, 10, 11
FLG_PRIM = 2
# VTF_ARENA_*: the headers begin where the code ends
ARENA_DATA_OFF = 0x200000
ARENA_DATA_MAX = {4: 0x100000, 8: 0x200000}

# The registers of kernel/vtforth/backend_*.fs: top of the stack, data stack
# pointer, return stack pointer, CPU stack pointer, link register if there is
# one, and what to add to the CPU stack pointer
REGISTERS = (
    ('aarch64',     ('x19', 'x20', 'x21', 'sp', 'x30', 0)),
    ('arm',         ('r10', 'r8', 'r9', 'sp', 'lr', 0)),
    ('powerpc:common64', ('r14', 'r15', 'r16', 'r1', 'lr', 0)),
    ('powerpc',     ('r30', 'r27', 'r28', 'r1', 'lr', 0)),
    ('riscv',       ('s2', 's3', 's4', 'sp', 'ra', 0)),
    ('sparc:v9',    ('l2', 'l0', 'l1', 'sp', 'o7', 2047)),
    ('sparc',       ('l2', 'l0', 'l1', 'sp', 'o7', 0)),
    ('i386:x86-64', ('rbx', 'rbp', 'r13', 'rsp', None, 0)),
    ('i386',        ('ebx', 'ebp', 'esi', 'esp', None, 0)),
)

# The table of the exceptions on x86, and the code for the first one
X86_TABLES = {4: ('_idt', 'vec0'), 8: ('idt', 'exception_vectors')}

PAGE = 1024


class Image:
    """OpenBIOS on x86 moves itself to the end of the memory. The symbols have
    to follow it, and go back when the machine is restarted."""

    offset = 0

    @classmethod
    def move(cls, offset):
        if offset == cls.offset:
            return
        name = gdb.current_progspace().filename
        gdb.execute('symbol-file -o %#x "%s"' % (offset, name),
                    to_string=True)
        cls.offset = offset

    @classmethod
    def follow(cls):
        """Compare the table of the exceptions that the CPU uses with the
        symbols. An operating system has its own, then nothing changes."""
        target = Target()
        if not target.x86():
            return
        text = gdb.execute('monitor info registers', to_string=True)
        table = re.search(r'IDT= *([0-9a-f]+)', text)
        if not table:
            return
        table = int(table.group(1), 16)
        symbol, handler = [target.symbol(name) - cls.offset
                           for name in X86_TABLES[target.cell]]
        try:
            gate = target.read(table, 8)
        except gdb.MemoryError:
            return
        code = int.from_bytes(gate[:2] + gate[6:], 'little')
        if table - symbol == code - handler >= 0:
            cls.move(table - symbol)


class Target:
    """Memory and registers, as they are during one command"""

    def __init__(self):
        self.cell = gdb.lookup_type('long').sizeof
        self.mask = (1 << 8 * self.cell) - 1
        endian = gdb.execute('show endian', to_string=True)
        self.order = 'big' if 'big endian' in endian else 'little'
        self.pages = {}

    def read(self, addr, length):
        data = b''
        while length > 0:
            base = addr - addr % PAGE
            if base not in self.pages:
                memory = gdb.selected_inferior().read_memory(base, PAGE)
                self.pages[base] = bytes(memory)
            part = self.pages[base][addr - base:][:length]
            data += part
            addr += len(part)
            length -= len(part)
        return data

    def cells(self, addr, count):
        data = self.read(addr, count * self.cell)
        return [int.from_bytes(data[i:i + self.cell], self.order)
                for i in range(0, len(data), self.cell)]

    def fetch(self, addr):
        return self.cells(addr, 1)[0]

    def symbol(self, name):
        try:
            value = gdb.parse_and_eval('(unsigned long)&' + name)
        except gdb.error:
            raise gdb.GdbError('No symbol %s. Load the .nostrip file of '
                               'OpenBIOS.' % name)
        return int(value) & self.mask

    def register(self, name):
        value = gdb.selected_frame().read_register(name)
        return int(value.cast(gdb.lookup_type('unsigned long'))) & self.mask

    def registers(self):
        arch = gdb.selected_frame().architecture().name()
        for prefix, names in REGISTERS:
            if arch.startswith(prefix):
                return names
        raise gdb.GdbError('No support for the architecture ' + arch)

    def x86(self):
        return gdb.selected_frame().architecture().name().startswith('i386')

    def pc(self):
        return self.register('pc')


class Word:
    def __init__(self, name, xt, clen, flags, body, wid):
        self.name, self.xt, self.clen = name, xt, clen
        self.flags, self.body, self.wid = flags, body, wid


class Dictionary:
    def __init__(self, target):
        self.t = target
        self.words = []
        self.nodes = {}                 # word list: path of the device node
        latest = self.t.fetch(self.t.symbol('vtf_latest_ptr'))
        self.arena = self.t.fetch(self.t.symbol('vtf_arena'))
        # There can be anything in the memory before the start
        if not self.in_data(latest) or not self.in_data(self.t.fetch(latest)):
            raise gdb.GdbError('The dictionary has not been loaded yet. '
                               'See "help forth-wait".')
        self.forth = latest
        self.add_list(latest)
        self.names = {}
        for word in self.words:         # the newest one is the first
            self.names.setdefault(word.name.lower(), word)
        wid = self.variable('voc-link')
        while wid:
            if wid != latest:
                self.add_list(wid)
            wid = self.t.fetch(wid + self.t.cell)
        try:
            root = self.variable('device-tree')
            if root:
                self.add_node(root, None)
        except (KeyError, gdb.MemoryError):
            pass                        # not there yet

    def add_list(self, wid):
        link = self.t.fetch(wid)
        while self.in_data(link):
            hdr = self.t.cells(link, HDR_CELLS)
            name = self.t.read(hdr[NAMEPTR], hdr[NLEN]).decode('latin-1')
            if hdr[XT]:
                self.words.append(Word(name, hdr[XT], hdr[CLEN], hdr[FLAGS],
                                       hdr[BODY], wid))
            if hdr[LINK] >= link:       # older ones are always below
                break
            link = hdr[LINK]

    def variable(self, name):
        return self.t.fetch(self.names[name].body)

    def field(self, struct, name):
        """A field of a struct, whose offset is in the body of the word"""
        return self.t.fetch(struct + self.variable(name))

    def node_name(self, node):
        prop = self.field(node, '>dn.properties')
        while prop:
            if self.string(self.field(prop, '>prop.name')) == 'name':
                return self.string(self.field(prop, '>prop.addr'))
            prop = self.field(prop, '>prop.next')
        return '?'

    def string(self, addr):
        text = b''
        while len(text) < 64:
            char = self.t.read(addr + len(text), 1)
            if char == b'\0':
                break
            text += char
        return text.decode('latin-1')

    def add_node(self, node, parent):
        while node:
            path = '' if parent is None else (parent + '/' +
                                              self.node_name(node))
            for name in '>dn.methods', '>dn.priv-methods':
                self.nodes[self.field(node, name)] = path or '/'
            child = self.field(node, '>dn.child')
            if child:
                self.add_node(child, path)
            node = self.field(node, '>dn.peer')

    def path(self, word):
        """A name that forth-break accepts"""
        if not word.name:
            return '(noname)'
        if word.wid in self.nodes:
            return self.nodes[word.wid] + ':' + word.name
        return word.name

    def find(self, name):
        """The words with a name, the newest one of each word list"""
        node = None
        found = self.matches(name)
        if not found and name.startswith('/') and ':' in name:
            node, name = name.split(':', 1)
            found = [w for w in self.matches(name)
                     if self.nodes.get(w.wid) == node]
        newest = {}
        for word in found:
            newest.setdefault(word.wid, word)
        return list(newest.values())

    def matches(self, name):
        return [w for w in self.words if w.name.lower() == name.lower()]

    def at(self, addr):
        """The word whose code is at an address"""
        for word in self.words:
            if word.xt <= addr < word.xt + max(word.clen, 1):
                return word
        return None

    def in_data(self, addr):
        return (self.arena and self.arena + ARENA_DATA_OFF <= addr <
                self.arena + ARENA_DATA_OFF + ARENA_DATA_MAX[self.t.cell])

    def in_code(self, addr):
        return self.arena <= addr < self.arena + ARENA_DATA_OFF

    def describe(self, addr):
        word = self.at(addr)
        if not word:
            return None
        offset = addr - word.xt
        return self.path(word) + ('+%d' % offset if offset else '')


def data_stack(dictionary):
    """The data stack, with the top at the end"""
    t = dictionary.t
    if not dictionary.in_code(t.pc()):
        # C has its own copy
        count = t.fetch(t.symbol('dstackcnt'))
        if t.cell == 8:                 # an int
            count = int.from_bytes(t.read(t.symbol('dstackcnt'), 4), t.order)
        return t.cells(t.symbol('dstack') + t.cell, count) if count else []
    tos, dsp = [t.register(name) for name in t.registers()[:2]]
    sp0 = t.fetch(t.symbol('vtf_ctx') + 4 * t.cell)
    count = (sp0 - dsp) // t.cell
    if not 0 <= count < 0x10000:
        raise gdb.GdbError('The data stack pointer is not valid here.')
    if not count:
        return []
    # The cell at the bottom is not in use, since the top is in a register
    return t.cells(dsp, count - 1)[::-1] + [tos]


def return_stack(dictionary):
    t = dictionary.t
    rsp = t.register(t.registers()[2])
    rp0 = t.fetch(t.symbol('vtf_ctx') + 5 * t.cell)
    count = (rp0 - rsp) // t.cell
    if not 0 <= count < 0x10000:
        raise gdb.GdbError('The return stack pointer is not valid here.')
    return t.cells(rsp, count)[::-1]


def show_stack(cells):
    return '( ' + ''.join('%x ' % cell for cell in cells) + ')'


class ForthBreakpoint(gdb.Breakpoint):
    def __init__(self, dictionary, word):
        self.word = dictionary.path(word)
        super().__init__('*0x%x' % word.xt)


def stopped(event):
    """Show the word and the stack, gdb only knows the address"""
    for breakpoint in getattr(event, 'breakpoints', ()):
        if isinstance(breakpoint, ForthBreakpoint):
            try:
                stack = show_stack(data_stack(Dictionary(Target())))
            except (gdb.error, gdb.GdbError) as error:
                stack = str(error)
            print('Forth word %s %s' % (breakpoint.word, stack))


class ForthCommand(gdb.Command):
    def __init__(self):
        super().__init__(self.name, self.kind)

    def invoke(self, argument, from_tty):
        self.dont_repeat()
        try:
            Image.follow()
            self.run(argument.strip())
        except gdb.MemoryError as error:
            raise gdb.GdbError('%s. Is OpenBIOS running?' % error)


class ForthBreak(ForthCommand):
    """Set a breakpoint at a Forth word: forth-break [-a] NAME

The name of a method can start with its device node: /packages/disk-label:open
If more than one word has the name, they are listed. -a takes all of them.
The breakpoint is a normal one for "condition", "delete" and so on. Small
words of the kernel, for example dup, are usually compiled as inline code
and do not get there."""

    name = 'forth-break'
    kind = gdb.COMMAND_BREAKPOINTS

    def run(self, argument):
        every = argument.startswith('-a ')
        name = argument[3:].strip() if every else argument
        if not name:
            raise gdb.GdbError('forth-break needs the name of a word.')
        dictionary = Dictionary(Target())
        words = dictionary.find(name)
        if not words:
            raise gdb.GdbError('There is no word %s.' % name)
        if len(words) > 1 and not every:
            print('More than one word has this name. Use -a for all, or:')
            for word in words:
                print('  %s' % dictionary.path(word) if word.wid in
                      dictionary.nodes or word.wid == dictionary.forth
                      else '  break *0x%x' % word.xt)
            return
        for word in words:
            ForthBreakpoint(dictionary, word)
            if word.flags & FLG_PRIM:
                print('%s is part of the kernel and may be inline code '
                      'elsewhere.' % word.name)


class Loaded(gdb.Breakpoint):
    """The C code looks for initialize-of after it has loaded the words"""

    def __init__(self):
        super().__init__('findword', internal=True)
        self.silent = True

    def stop(self):
        try:
            return 'initialize-of' in Dictionary(Target()).names
        except (gdb.error, gdb.GdbError):
            return False


class ForthWait(ForthCommand):
    """Continue until the words that are built in have been loaded

Use this after the start of QEMU with -S. Packages and drivers define more
words later. To stop in one of them during the start, set the breakpoint when
OpenBIOS is at its prompt, and restart it with "monitor system_reset". The
words get the same addresses again."""

    name = 'forth-wait'
    kind = gdb.COMMAND_RUNNING

    def run(self, argument):
        if Target().x86():
            self.wait_for_move()
        loaded = Loaded()
        try:
            gdb.execute('continue', to_string=True)
        finally:
            loaded.delete()
        if 'initialize-of' in Dictionary(Target()).names:
            print('The built-in words have been loaded.')

    def wait_for_move(self):
        try:
            if 'initialize-of' in Dictionary(Target()).names:
                return
        except (gdb.error, gdb.GdbError):
            pass
        # There is one call on amd64 before the image has been copied
        Image.move(0)
        stop = gdb.Breakpoint('*apply_relocations', internal=True)
        stop.silent = True
        try:
            for i in range(2):
                gdb.execute('continue', to_string=True)
                target = Target()
                if target.cell == 8:
                    base = target.register('rdi')
                else:
                    base = target.fetch(target.register('esp') + 4)
                offset = base - target.symbol('_image_base')
                if offset:
                    break
        finally:
            stop.delete()
        Image.move(offset)


class ForthWords(ForthCommand):
    """List Forth words: forth-words [REGEXP]

Shows the address, the length of the code and the name. A word can be there
more than once if it has been defined again."""

    name = 'forth-words'
    kind = gdb.COMMAND_DATA

    def run(self, argument):
        try:
            wanted = re.compile(argument, re.I)
        except re.error as error:
            raise gdb.GdbError('%s: %s' % (argument, error))
        dictionary = Dictionary(Target())
        for word in dictionary.words:
            if wanted.search(word.name):
                print('0x%x %6d  %s' % (word.xt, word.clen,
                                        dictionary.path(word)))


class ForthStack(ForthCommand):
    """Show the Forth data stack and return stack, with the top on the right

This is exact at the start of a word. In the middle of one, some cells can be
in other registers. In C code, this is the stack that PUSH() and POP() use."""

    name = 'forth-stack'
    kind = gdb.COMMAND_STACK

    def run(self, argument):
        dictionary = Dictionary(Target())
        print('Data:   ' + show_stack(data_stack(dictionary)))
        if dictionary.in_code(dictionary.t.pc()):
            print('Return: ' + show_stack(return_stack(dictionary)))


class ForthBacktrace(ForthCommand):
    """Show which Forth words have called each other

These are the addresses on the stack of the CPU that are in a word, so there
can be some that are left over from earlier calls, above all on SPARC. Words
of the kernel are not shown, except for the current one."""

    name = 'forth-bt'
    kind = gdb.COMMAND_STACK

    def run(self, argument):
        t = Target()
        dictionary = Dictionary(t)
        sp, link, bias = t.registers()[3:]
        here = [t.pc()] + ([t.register(link)] if link else [])
        addr = (t.register(sp) + bias) & -t.cell
        for i in range(512):
            try:
                here.append(t.fetch(addr + i * t.cell))
            except gdb.MemoryError:
                break
        number = 0
        last = None
        for addr in here:
            if not dictionary.in_code(addr) or addr == last:
                continue
            word = dictionary.at(addr)
            # A call does not return to the start of a word
            if not word or (addr != here[0] and
                            (addr == word.xt or word.flags & FLG_PRIM)):
                continue
            print('#%-2d 0x%x %s' % (number, addr, dictionary.describe(addr)))
            number += 1
            last = addr


class ForthWhere(ForthCommand):
    """Show the Forth word at an address: forth-where [EXPRESSION]"""

    name = 'forth-where'
    kind = gdb.COMMAND_DATA

    def run(self, argument):
        t = Target()
        addr = int(gdb.parse_and_eval('(unsigned long)(%s)' %
                                      (argument or '$pc'))) & t.mask
        print('0x%x %s' % (addr, Dictionary(t).describe(addr) or
                           'is not in a Forth word'))


class ForthItem(gdb.Function):
    """$forth(N) is a cell of the data stack, 0 is the top"""

    def __init__(self):
        super().__init__('forth')

    def invoke(self, number):
        stack = data_stack(Dictionary(Target()))
        number = int(number)
        if not 0 <= number < len(stack):
            raise gdb.GdbError('The stack has %d cells.' % len(stack))
        return gdb.Value(stack[-1 - number])


for command in (ForthBreak, ForthWait, ForthWords, ForthStack, ForthBacktrace,
                ForthWhere, ForthItem):
    command()
gdb.events.stop.connect(stopped)
