"""Static evidence for native AI selection, search bounds and repeated-plan handling."""
import argparse
import ast
import hashlib
import json
from pathlib import Path
import struct
import sys
import zipfile

from inspect_easytech_mod import Native

ROOT = Path(__file__).resolve().parents[2]


def capture(native, address, size=None):
    if size is None:
        code = native.flow(address, window=0x4000, limit=1100)
        method = 'bounded reachable direct control flow; may include tail-called helpers'
    else:
        code = native.code(address, size)
        method = 'specified byte range'
    return {'address': hex(address), 'method': method,
            'instruction_count': len(code),
            'instructions': [f'{pc:#x}: {mn} {op}' for pc, _, mn, op in code]}


def save(path, value):
    path.write_text(json.dumps(value, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output-dir', type=Path, required=True)
    args = parser.parse_args()
    sys.stdout.reconfigure(encoding='utf-8')
    ast.parse(Path(__file__).read_text(encoding='utf-8'))
    args.output_dir.mkdir(parents=True, exist_ok=True)
    ew6 = Native(ROOT / '欧陆战争6天堂之令11.14.2.apk', 'lib/arm64-v8a/libeuropean-war-6w.so')
    wc4 = Native(ROOT / '世四帝绍.apk', 'lib/arm64-v8a/libworld-conqueror-4.so')
    groups = {
        'ew6-selection': (ew6, {
            'live_selector_entry': (0x239418, 4),
            'fast_or_fallback_wrapper': (0x2073964, None),
            'direct_list_fast_path': (0x20737cc, None),
            'original_list_copy_selector': (0x23941c, 1152),
            'original_fallback_trampoline': (0x20739a0, 8),
        }),
        'ew6-bounded-search': (ew6, {
            'candidate_entry': (0x23b350, 4),
            'limited_then_full_candidate_wrapper': (0x7280654, None),
            'search_limit_marker': (0x7280608, None),
            'strategic_limit_setup_body': (0x6a00610, None),
            'strategic_limit_actual_entry': (0x6a0060c, 4),
            'budget_adjust_and_restore': (0x6b00554, None),
            'target_filter': (0x6c000bc, None),
            'target_group_classifier': (0x6c0023c, None),
            'original_workspace_allocation_and_clear': (0x1c5fbc, 0xb0),
        }),
        'ew6-query-cache': (ew6, {
            'navigation_scope': (0x6b00000, None),
            'scope_identity_and_version_proof': (0x6b001b0, None),
            'direct_mapped_32_slot_cache': (0x6b00338, None),
            'original_resolver_trampoline': (0x6b00480, 8),
        }),
        'ew6-candidate-memory': (ew6, {
            'attempt_memory_and_filter': (0x6f0ed6c, None),
            'source_key_builder': (0x6f0f1a0, None),
            'record_selected_candidate': (0x6f0f43c, None),
            'candidate_endpoint_signature': (0x6f0f374, None),
            'original_generation_trampoline': (0x6f09c1c, 8),
        }),
        'wc4-upstream': (wc4, {
            'unit_dispatch': (0x3ab668, 448),
            'list_copy_selector': (0x3ab828, 1156),
            'candidate_vector_reset': (0x3ae484, 96),
            'linear_best_candidate': (0x3b0da0, 100),
        }),
    }
    index = {'date': '2026-12-13', 'method': 'static only; native code not executed',
             'limits': 'Selected upstream paths, not original source or a complete audit of both games',
             'ew6': ew6.summary(), 'wc4': wc4.summary(), 'evidence': []}
    for name, (native, functions) in groups.items():
        result = {'member': native.member,
                  'functions': {label: capture(native, address, size)
                                for label, (address, size) in functions.items()}}
        file = args.output_dir / (name + '.json')
        save(file, result)
        index['evidence'].append({'file': file.name, 'bytes': file.stat().st_size,
                                  'functions': len(functions)})
    index['ew6']['source_key_unit_offsets'] = [hex(x) for x in struct.unpack('<16I', ew6.read(0x6f208f8, 64))]
    with zipfile.ZipFile(ROOT / '世四帝绍.apk') as archive:
        stage = archive.read('assets/stage/libworld-conqueror-4.so')
    comparisons = []
    for address in [0x3ab1e4, 0x3ab668, 0x3ab828, 0x3ae484, 0x3b0da0]:
        size = wc4.functions[address]
        segment = next(s for s in wc4.elf.iter_segments() if s.header.p_type == 'PT_LOAD'
                       and s.header.p_vaddr <= address and address + size <= s.header.p_vaddr + s.header.p_filesz)
        offset = segment.header.p_offset + address - segment.header.p_vaddr
        actual, reference = wc4.read(address, size), stage[offset:offset + size]
        comparisons.append({'address': hex(address), 'size': size,
                            'sha256': hashlib.sha256(actual).hexdigest(),
                            'changed_bytes': sum(a != b for a, b in zip(actual, reference))})
    index['wc4']['stage_comparisons'] = comparisons
    save(args.output_dir / 'index.json', index)
    print(json.dumps({'syntax': 'OK', 'files': index['evidence'],
                      'wc4_compared_bytes': sum(x['size'] for x in comparisons),
                      'wc4_changed_bytes': sum(x['changed_bytes'] for x in comparisons)}, ensure_ascii=False))


if __name__ == '__main__':
    main()
