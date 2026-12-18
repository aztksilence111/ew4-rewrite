"""Capture selected static turn/render evidence without installing either APK."""
import argparse
import ast
import hashlib
import json
from pathlib import Path
import re
import sys
import zipfile

from inspect_easytech_mod import Native

ROOT = Path(__file__).resolve().parents[2]


def excerpt(native, address, size):
    return {'address': hex(address), 'size': size,
            'sha256': hashlib.sha256(native.read(address, size)).hexdigest(),
            'instructions': native.disasm(address, size)}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    sys.stdout.reconfigure(encoding='utf-8')
    for script in [Path(__file__), Path(__file__).with_name('inspect_easytech_mod.py')]:
        ast.parse(script.read_text(encoding='utf-8'))
    ew6_apk = ROOT / '欧陆战争6天堂之令11.14.2.apk'
    wc4_apk = ROOT / '世四帝绍.apk'
    ew6 = Native(ew6_apk, 'lib/arm64-v8a/libeuropean-war-6w.so')
    wc4 = Native(wc4_apk, 'lib/arm64-v8a/libworld-conqueror-4.so')
    evidence = {
        'date': '2026-12-13',
        'method': 'ZIP/ELF/ARM64 and selected JADX classes; no APK/native execution',
        'limits': 'Selected reachable paths, not a complete audit of every injected patch; no matched stock EW6 or device timing',
        'inputs': [{'path': str(p), 'size': p.stat().st_size} for p in [ew6_apk, wc4_apk]],
        'ew6': ew6.summary(), 'wc4': wc4.summary(),
    }
    evidence['ew6']['excerpts'] = {
        'scene_update_entry': excerpt(ew6, 0x1e8848, 4),
        'scene_update_wrapper': excerpt(ew6, 0x206aafc, 0xa8),
        'mode_speed_patch': excerpt(ew6, 0x1af9200, 0x4c),
        'speed_application': excerpt(ew6, 0x1e8958, 16),
        'battle_update_bridge': {'calls': [f'{pc:#x}: {mn} {op}'
            for pc, _, mn, op in ew6.code(0x2008848, 0x254) if mn in ('b', 'bl')]},
        'batch_upload': excerpt(ew6, 0x16e6e4, 0xc0),
        'batch_state_and_draw': excerpt(ew6, 0x16e854, 0x174),
        'texture_state_queue': excerpt(ew6, 0x1735bc, 0x11c),
        'paper_shader_mapping': excerpt(ew6, 0x4bd4adc, 0x9c),
    }
    evidence['ew6']['graphics_vtables'] = ew6.classes(r'^\d+(ecGL2Graphics|ecGL2RenderTexture)$')
    evidence['ew6']['paper_shader_strings'] = [m.group().decode('ascii') for m in
        re.finditer(rb'[ -~]{6,}', ew6.read(0x4bd4bc0, 0xc6))]
    evidence['ew6']['lua_magic'] = {}
    with zipfile.ZipFile(ew6_apk) as archive:
        for name in ['assets/lua/ew6_state.lua', 'assets/lua/ew6_ws_engine.lua']:
            data = archive.read(name)
            evidence['ew6']['lua_magic'][name] = data[:16].hex()
        evidence['ew6']['extra_native_libraries'] = []
        for name in ['lib/arm64-v8a/libew6buff.so', 'lib/arm64-v8a/libew6guard.so',
                     'lib/arm64-v8a/libgreenbox.so']:
            native = Native(ew6_apk, name)
            summary = native.summary()
            summary['selected_strings'] = native.strings(
                r'(V6_CORE_SELFTEST|EW6GuardInstallHooks|EW6GuardOpen|Lua_CEntity|FPS:)', 8)
            evidence['ew6']['extra_native_libraries'].append(summary)
    with zipfile.ZipFile(wc4_apk) as archive:
        stage = archive.read('assets/stage/libworld-conqueror-4.so')
    evidence['wc4']['stage_comparisons'] = []
    for start, end, label in [(0x18f50c, 0x196000, 'GL graphics'),
                              (0x508000, 0x50a000, 'frame/layer'),
                              (0x3ba988, 0x3bac00, 'entity animation')]:
        segment = next(s for s in wc4.elf.iter_segments() if s.header.p_type == 'PT_LOAD'
                       and s.header.p_vaddr <= start and end <= s.header.p_vaddr + s.header.p_filesz)
        offset = segment.header.p_offset + start - segment.header.p_vaddr
        actual, reference = wc4.read(start, end - start), stage[offset:offset + end - start]
        evidence['wc4']['stage_comparisons'].append({
            'label': label, 'start': hex(start), 'end_exclusive': hex(end), 'bytes': len(actual),
            'changed_bytes': sum(a != b for a, b in zip(actual, reference)),
            'actual_sha256': hashlib.sha256(actual).hexdigest(),
            'reference_sha256': hashlib.sha256(reference).hexdigest()})
    evidence['wc4']['excerpts'] = {
        'batch_upload': excerpt(wc4, 0x18ffbc, 0xc0),
        'texture_state_queue': excerpt(wc4, 0x194834, 0xec),
    }
    evidence['wc4']['graphics_vtables'] = wc4.classes(r'^\d+ecGL2Graphics$')
    args.output.write_text(json.dumps(evidence, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    print(json.dumps({'output': str(args.output), 'syntax': 'OK',
                      'wc4_changed_bytes_in_selected_render_ranges': sum(x['changed_bytes'] for x in
                          evidence['wc4']['stage_comparisons']),
                      'ew6_main_sha256': evidence['ew6']['sha256']}, ensure_ascii=False))


if __name__ == '__main__':
    main()
