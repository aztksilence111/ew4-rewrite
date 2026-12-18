"""Static, in-memory ELF inspection helpers for user-provided Easytech APKs."""
import bisect
import hashlib
import io
from pathlib import Path
import re
import struct
import sys
import zipfile

sys.path.insert(0, str(Path.home() / '.codex/tools/ew4-inspect-deps'))
from capstone import Cs, CS_ARCH_ARM64, CS_MODE_ARM
from elftools.elf.elffile import ELFFile
from elftools.dwarf.callframe import FDE


class Native:
    def __init__(self, apk, member):
        with zipfile.ZipFile(apk) as archive:
            self.data = archive.read(member)
        self.elf = ELFFile(io.BytesIO(self.data))
        self.member = member
        self.labels = {}
        self.relocations = {}
        self.functions = {}
        for section in self.elf.iter_sections():
            if section['sh_type'] in ('SHT_SYMTAB', 'SHT_DYNSYM'):
                for symbol in section.iter_symbols():
                    if symbol.entry.st_value and symbol.name:
                        self.labels.setdefault(symbol.entry.st_value, symbol.name)
                    if symbol.entry.st_info.type == 'STT_FUNC' and symbol.entry.st_size:
                        self.functions[symbol.entry.st_value] = symbol.entry.st_size
            if section['sh_type'] == 'SHT_RELA':
                table = self.elf.get_section(section['sh_link'])
                for item in section.iter_relocations():
                    if item['r_info_sym'] == 0:
                        self.relocations[item['r_offset']] = item['r_addend']
                    elif table:
                        self.labels[item['r_offset']] = table.get_symbol(item['r_info_sym']).name + '@GOT'
        plt = self.elf.get_section_by_name('.plt')
        rela = self.elf.get_section_by_name('.rela.plt')
        if plt and rela:
            table = self.elf.get_section(rela['sh_link'])
            for index, item in enumerate(rela.iter_relocations()):
                self.labels[plt['sh_addr'] + 32 + 16 * index] = table.get_symbol(item['r_info_sym']).name + '@PLT'
        try:
            for item in self.elf.get_dwarf_info().EH_CFI_entries():
                if isinstance(item, FDE):
                    self.functions.setdefault(item['initial_location'], item['address_range'])
        except (KeyError, ValueError):
            pass
        self.starts = sorted(self.functions)

    def read(self, address, size):
        for segment in self.elf.iter_segments():
            if (segment.header.p_type == 'PT_LOAD'
                    and segment.header.p_vaddr <= address
                    and address + size <= segment.header.p_vaddr + segment.header.p_filesz):
                offset = segment.header.p_offset + address - segment.header.p_vaddr
                return self.data[offset:offset + size]
        raise ValueError(f'Unmapped address {address:#x}')

    def owner(self, address):
        index = bisect.bisect_right(self.starts, address) - 1
        if index >= 0:
            start = self.starts[index]
            if address < start + self.functions[start]:
                return start
        return None

    def code(self, address, size=None):
        if size is None:
            size = self.functions[address]
        return list(Cs(CS_ARCH_ARM64, CS_MODE_ARM).disasm_lite(self.read(address, size), address))

    def disasm(self, address, size=None):
        lines = []
        for pc, _, mnemonic, operands in self.code(address, size):
            extra = ''
            if mnemonic in ('bl', 'b') and operands.startswith('#'):
                extra = self.labels.get(int(operands[1:], 16), '')
            lines.append(f'{pc:#x}: {mnemonic} {operands}' + (f' ; {extra}' if extra else ''))
        return lines

    def classes(self, pattern):
        reverse = {}
        for address, target in self.relocations.items():
            reverse.setdefault(target, []).append(address)
        result = {}
        for match in re.finditer(rb'\b\d+[A-Za-z_]\w+\x00', self.data):
            name = match.group()[:-1].decode('ascii')
            if not re.search(pattern, name):
                continue
            # Convert string file offset to virtual address.
            offset = match.start()
            targets = [s.header.p_vaddr + offset - s.header.p_offset for s in self.elf.iter_segments()
                       if s.header.p_type == 'PT_LOAD' and s.header.p_offset <= offset
                       < s.header.p_offset + s.header.p_filesz]
            for target in targets:
                for name_pointer in reverse.get(target, []):
                    for table in reverse.get(name_pointer - 8, []):
                        methods = []
                        cursor = table + 8
                        while cursor in self.relocations and self.relocations[cursor] in self.functions:
                            method = self.relocations[cursor]
                            methods.append({'slot': len(methods), 'address': hex(method),
                                            'size': self.functions[method]})
                            self.labels.setdefault(method, f'{name}.virtual{len(methods)-1}')
                            cursor += 8
                        if methods:
                            result.setdefault(name, []).append({'vtable': hex(table + 8), 'methods': methods})
        return result

    def branches_to(self, targets):
        result = []
        for segment in self.elf.iter_segments():
            if segment.header.p_type != 'PT_LOAD' or not segment.header.p_flags & 1:
                continue
            data = segment.data()
            for index, (word,) in enumerate(struct.iter_unpack('<I', data[:len(data) // 4 * 4])):
                if word & 0x7c000000 != 0x14000000:
                    continue
                displacement = word & 0x3ffffff
                if displacement & (1 << 25):
                    displacement -= 1 << 26
                pc = segment.header.p_vaddr + index * 4
                target = pc + displacement * 4
                if target in targets:
                    result.append({'pc': hex(pc), 'target': hex(target),
                                   'owner': hex(self.owner(pc) or 0),
                                   'kind': 'bl' if word & 0x80000000 else 'b'})
        return result

    def flow(self, address, window=0x6000, limit=2200):
        """Follow direct basic blocks; bound unknown injected functions conservatively."""
        decoder = Cs(CS_ARCH_ARM64, CS_MODE_ARM)
        pending = [address]
        seen = {}
        while pending and len(seen) < limit:
            pc = pending.pop()
            while address <= pc < address + window and pc not in seen and len(seen) < limit:
                decoded = list(decoder.disasm_lite(self.read(pc, 4), pc))
                if not decoded:
                    break
                item = decoded[0]
                seen[pc] = item
                _, _, mnemonic, operands = item
                if mnemonic in ('ret', 'br', 'udf'):
                    break
                if mnemonic == 'b' or mnemonic.startswith('b.') or mnemonic in ('cbz', 'cbnz', 'tbz', 'tbnz'):
                    target = int(operands.rsplit('#', 1)[1], 16)
                    if address <= target < address + window:
                        pending.append(target)
                    if mnemonic == 'b':
                        break
                pc += 4
        return [seen[k] for k in sorted(seen)]

    def summary(self):
        dynamic = self.elf.get_section_by_name('.dynamic')
        return {'member': self.member, 'size': len(self.data),
                'sha256': hashlib.sha256(self.data).hexdigest(),
                'needed': [t.needed for t in dynamic.iter_tags() if t.entry.d_tag == 'DT_NEEDED'],
                'known_function_ranges': len(self.functions)}

    def strings(self, pattern, limit=30):
        result = []
        for match in re.finditer(rb'[ -~]{5,}', self.data):
            text = match.group().decode('ascii')
            if len(text) < 250 and re.search(pattern, text, re.I) and text not in result:
                result.append(text)
            if len(result) >= limit:
                break
        return result
