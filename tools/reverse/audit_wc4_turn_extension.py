"""Read-only ELF audit of the WC4 turn extension; never loads native code."""
import argparse
import hashlib
import io
import json
from pathlib import Path
import re
import sys
import zipfile

sys.path.insert(0, str(Path.home() / '.codex/tools/ew4-inspect-deps'))
from elftools.elf.elffile import ELFFile
from capstone import Cs, CS_ARCH_ARM64, CS_MODE_ARM


def elf_info(data):
    elf = ELFFile(io.BytesIO(data))
    needed = [t.needed for t in elf.get_section_by_name('.dynamic').iter_tags()
              if t.entry.d_tag == 'DT_NEEDED']
    dynsym = elf.get_section_by_name('.dynsym')
    imports = sorted({s.name for s in dynsym.iter_symbols()
                      if s.name and s.entry.st_shndx == 'SHN_UNDEF'})
    return elf, {'size': len(data), 'sha256': hashlib.sha256(data).hexdigest(),
                 'needed': needed, 'imports': imports}


def instructions(elf, data, symbol):
    address, size = symbol.entry.st_value, symbol.entry.st_size
    for segment in elf.iter_segments():
        if (segment.header.p_type == 'PT_LOAD'
                and segment.header.p_vaddr <= address
                and address + size <= segment.header.p_vaddr + segment.header.p_filesz):
            offset = segment.header.p_offset + address - segment.header.p_vaddr
            return list(Cs(CS_ARCH_ARM64, CS_MODE_ARM).disasm(data[offset:offset + size], address))
    raise ValueError(f'Unmapped symbol: {symbol.name}')


def audit(apk, disassemble=None):
    members = ['lib/arm64-v8a/libwc4ext.so',
               'lib/arm64-v8a/libworld-conqueror-4.so',
               'assets/stage/libworld-conqueror-4.so']
    with zipfile.ZipFile(apk) as archive:
        blobs = [archive.read(member) for member in members]
    inspected = [elf_info(blob) for blob in blobs]
    ext, ext_info = inspected[0]
    symtab = ext.get_section_by_name('.symtab')
    if symtab is None:
        raise ValueError('Extension has no full symbol table')
    symbols = {s.name: s for s in symtab.iter_symbols() if s.name}
    ext_info['source_files'] = [s.name for s in symbols.values() if s.entry.st_info.type == 'STT_FILE']
    ext_info['logs'] = [s.decode('ascii') for s in re.findall(rb'[ -~]{8,}', blobs[0])
                        if b'FF75' in s]
    names = ['wc4ext_constructor', 'install_one_hook', 'bounded_scene_update',
             'bounded_gui_update', 'bounded_native_render', 'snapshot_scene', 'monotonic_ns',
             'wc4ext_outer_slice_max_extra_per_frame', 'wc4ext_outer_slice_budget_us']
    ext_info['functions'] = {}
    for name in names:
        symbol = symbols[name]
        code = instructions(ext, blobs[0], symbol)
        ext_info['functions'][name] = {
            'address': hex(symbol.entry.st_value), 'size': symbol.entry.st_size,
            'calls': [f'{i.address:#x}: {i.mnemonic} {i.op_str}' for i in code
                      if i.mnemonic in ('bl', 'blr')],
        }
        if name.startswith('wc4ext_outer_slice_'):
            ext_info['functions'][name]['instructions'] = [f'{i.mnemonic} {i.op_str}' for i in code]
    ext_info['counter_symbols'] = sorted(n for n in symbols if n.startswith('g_'))
    main, stage = blobs[1:]
    different = [i for i, (a, b) in enumerate(zip(main, stage)) if a != b]
    ranges = []
    for i in different:
        if ranges and ranges[-1][1] == i:
            ranges[-1][1] = i + 1
        else:
            ranges.append([i, i + 1])
    result = {
        'apk': {'path': str(apk.resolve()), 'size': apk.stat().st_size},
        'method': 'ZIP/ELF/static ARM64 disassembly; no installation or native execution',
        'members': {name: info for name, (_, info) in zip(members, inspected)},
        'main_vs_stage': {'same_length': len(main) == len(stage),
                          'differing_paired_bytes': len(different), 'ranges': len(ranges),
                          'first_ranges_end_exclusive': [[hex(a), hex(b)] for a, b in ranges[:12]]},
    }
    if disassemble:
        symbol = symbols[disassemble]
        result['disassembly'] = [f'{i.address:#x}: {i.mnemonic} {i.op_str}'
                                 for i in instructions(ext, blobs[0], symbol)]
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('apk', type=Path)
    parser.add_argument('--output', type=Path)
    parser.add_argument('--disassemble', help='Include one extension symbol in the output')
    args = parser.parse_args()
    result = audit(args.apk, args.disassemble)
    text = json.dumps(result, ensure_ascii=False, indent=2) + '\n'
    if args.output:
        args.output.write_text(text, encoding='utf-8')
        print(json.dumps({'output': str(args.output), 'functions': len(result['members'][
            'lib/arm64-v8a/libwc4ext.so']['functions']), 'main_vs_stage': result['main_vs_stage']},
            ensure_ascii=False))
    else:
        print(text)


if __name__ == '__main__':
    main()
