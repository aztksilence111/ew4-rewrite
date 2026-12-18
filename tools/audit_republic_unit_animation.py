"""Read-only audit of Republic Mod assets and the live preview's bindings.

Writes a new audit receipt only; does not import/activate Mods or touch saves.
"""
import ast
from collections import Counter
import csv
import hashlib
import importlib.util
import json
from pathlib import Path
import sys
import urllib.request
from zipfile import ZipFile

sys.dont_write_bytecode = True
ROOT = Path(__file__).resolve().parents[1]
ART = ROOT / '颓垣饿鸠/art/units'
SOURCE = ART / 'animation-v8'


def read(path):
    return json.loads(path.read_text(encoding='utf-8-sig'))


def get(path):
    with urllib.request.urlopen('http://127.0.0.1:56180/' + path, timeout=30) as response:
        return json.load(response)


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def graph_errors(data):
    errors = []
    items, elements = data['items'], data['elements']
    sprites = {s['name'] for s in data['atlas']['sprites']}
    if data['fps'] <= 0:
        errors.append('nonpositive fps')
    for index, item in enumerate(items):
        if item['id'] != index or item['duration'] <= 0:
            errors.append('invalid item id/duration: ' + item['name'])
        if item['kind'] and item['name'] + '.png' not in sprites:
            errors.append('missing sprite: ' + item['name'])
        for layer in item['layers']:
            keys = [frame['key'] for frame in layer]
            if keys != sorted(keys) or any(k < 0 or k >= item['duration'] for k in keys):
                errors.append('invalid layer keys: ' + item['name'])
            for frame in layer:
                for eid, cid in frame['indices']:
                    if eid < 0 or cid < 0:  # Native hidden-node sentinel.
                        continue
                    if eid >= len(elements) or cid >= len(items):
                        errors.append('invalid child: ' + item['name'])
    return errors


def audit_library():
    spec = importlib.util.spec_from_file_location('republic_review', SOURCE / 'review.py')
    review = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(review)
    decisions = read(SOURCE / 'visual-review.json')['decisions']
    with ZipFile(SOURCE / 'tuiyuan-ejiu-models-v0131.ew4mod') as package:
        definitions = json.loads(package.read('client/unit-visuals.json'))['definitions']
        effects = json.loads(package.read('client/effects.json'))
        packaged_hashes = {name: hashlib.sha256(package.read(name)).hexdigest()
                           for name in package.namelist()
                           if name.startswith(('client/animations/mg8_', 'client/images/mg8_'))}
    records = [read(p) for p in sorted((SOURCE / 'records').glob('*.json'))]
    errors, rows = [], []
    verified, endpoints, packaged_matches, loop_transitions = 0, 0, 0, 0
    for record in records:
        key, library = record['key'], record['library']
        image = SOURCE / 'overlay/client/images' / (library + '.png')
        graph = SOURCE / 'overlay/client/animations' / (library + '.json')
        data = read(graph)
        for path in [image, graph]:
            member = 'client/' + ('images/' if path.suffix == '.png' else 'animations/') + path.name
            if packaged_hashes.get(member) == sha(path):
                packaged_matches += 1
            else:
                errors.append({'key': key, 'reason': 'packaged asset differs: ' + member})
        errors.extend({'key': key, 'reason': e} for e in graph_errors(data))
        by_name = {item['name']: item for item in data['items']}
        decision = decisions.get(key, {})
        sealed = (decision.get('status') == 'approved'
                  and decision.get('imageSha256') == sha(image)
                  and decision.get('graphSha256') == sha(graph))
        verified += sealed
        if not sealed:
            errors.append({'key': key, 'reason': 'review hashes do not match current assets'})
        definition = definitions.get('tyej.' + key)
        if definition != record['definition']:
            errors.append({'key': key, 'reason': 'definition differs from record'})
        for motion in (definition or {}).get('motions', []):
            if motion['name'] not in by_name:
                errors.append({'key': key, 'reason': 'missing action ' + motion['name']})
            if motion.get('effect'):
                for direction in ['left', 'right']:
                    if motion['effect'] + ' ' + direction not in effects['timelines']:
                        errors.append({'key': key, 'reason': 'missing effect timeline ' + direction})
        lib = review.library(record)
        atlas_size = review.Image.open(image).size
        if max(atlas_size) > 8192:
            errors.append({'key': key, 'reason': 'atlas exceeds 8192 pixels'})
        for sprite in data['atlas']['sprites']:
            if (min(sprite['x'], sprite['y']) < 0
                    or sprite['x'] + sprite['w'] > atlas_size[0]
                    or sprite['y'] + sprite['h'] > atlas_size[1]):
                errors.append({'key': key, 'reason': 'sprite outside atlas: ' + sprite['name']})
        # Match native layer evaluation; sample full composited endpoints.
        box = (0, 0, *lib.crops['body.png'].size)
        def pixels(name, tick):
            return review.render.pose(lib, name, tick, box).tobytes()
        ready = pixels('ready', 0)
        comparisons = {
            'entry': pixels('select', 0) == ready,
            'cancel': pixels('undoready', by_name['undoready']['duration'] - 1) == ready,
        }
        if record['selection'].get('selectedLoop'):
            # An engine's next frame should rotate rather than equal its prior
            # frame. Exact static-hold equality would create false positives.
            loop_transitions += 1
            selected = next(m for m in definition['motions'] if m['type'] == 'selected')
            if not selected.get('loop') or by_name['selected']['duration'] <= 1:
                errors.append({'key': key, 'reason': 'engine loop is not bound as a multi-frame loop'})
        else:
            comparisons['hold'] = (pixels('select', by_name['select']['duration'] - 1)
                                   == pixels('selected', 0))
        for label, ok in comparisons.items():
            endpoints += 1
            if not ok:
                errors.append({'key': key, 'reason': label + ' endpoint discontinuity'})
        rows.append({'key': key, 'name': record['name'], 'kind': record['kind'],
                     'hashBoundReview': sealed, 'endpoints': comparisons,
                     'selectionMethod': record['selection']['method'],
                     'attackMethod': record.get('attack'),
                     'moveDuration': by_name.get('move', {}).get('duration'),
                     'selectedLoop': record['selection'].get('selectedLoop', False)})
    return {'models': len(records), 'kinds': dict(Counter(r['kind'] for r in records)),
            'hashBoundReviews': verified, 'endpointComparisons': endpoints,
            'packagedResourceMatches': packaged_matches,
            'engineLoopTransitionsExcludedFromStaticEquality': loop_transitions,
            'selectionMethods': dict(Counter(r['selection']['method'] for r in records)),
            'attackMethods': dict(Counter(r.get('attack') for r in records)),
            'baseRoleAttackMethods': dict(Counter(r.get('attack') for r in records if r['kind'] == 'unit')),
            'errors': errors, 'records': rows}


def audit_live():
    mods = get('api/mods')
    active = next(m for m in mods['mods'] if m['key'] == mods['active'])
    config, manifest, effects = [get('content/' + name + '.json')
                                 for name in ['unit-visuals', 'manifest', 'effects']]
    errors, rows = [], []
    for key, profile in manifest['profiles'].items():
        if not key.startswith('rc01.unit.'):
            continue
        # RC01 has no direct config override. Country-specific native variants
        # can still be resolved at runtime; don't claim a single universal skin.
        library = profile['library']
        data = get('content/animations/' + library + '.json')
        names = {i['name'] for i in data['items']}
        missing = [name for name in profile['motions'].values() if name not in names]
        if missing:
            errors.append({'key': key, 'missingActions': missing})
        rows.append({'key': key, 'name': profile['name'], 'library': library,
                     'actions': list(profile['motions']),
                     'directVisualOverride': config.get('profiles', {}).get(key),
                     'missingActions': missing})
    return {'activeKey': active['key'], 'id': active['id'], 'version': active['version'],
            'configDefinitions': len(config['definitions']),
            'mg8Definitions': sum(v['res'].startswith('mg8_') for v in config['definitions'].values()),
            'mg8ManifestProfiles': sum(v.get('library', '').startswith('mg8_') for v in manifest['profiles'].values()),
            'rc01Profiles': rows, 'errors': errors,
            'scope': 'Read-only HTTP snapshot; default profile action names checked against served libraries. '
                     'No battle started, no activation, no per-country visual acceptance.'}


def main():
    with (ART / 'roster-v1/faction-unit-map.csv').open(encoding='utf-8-sig', newline='') as handle:
        mapping = list(csv.DictReader(handle))
    report = {'date': '2026-11-14', 'sourceVersion': '0.1.31',
              'source': audit_library(), 'live': audit_live(),
              'factionRoleMapping': {'rows': len(mapping),
                                     'assemblyStatus': dict(Counter(r['assembly_status'] for r in mapping))},
              'limits': ['No new visual/anatomical review or Android device verification.',
                         '299 components are not the 13,578 faction/role combinations.',
                         'Native-format playback compatibility does not mean all art uses original skeletal actions.']}
    target = ART / 'animation-audit-20261114.json'
    target.write_text(json.dumps(report, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    ast.parse(Path(__file__).read_text(encoding='utf-8'))
    print(json.dumps({'models': report['source']['models'],
                      'hashBoundReviews': report['source']['hashBoundReviews'],
                      'endpoints': report['source']['endpointComparisons'],
                      'sourceErrors': len(report['source']['errors']),
                      'firstSourceErrors': report['source']['errors'][:6],
                      'activeKey': report['live']['activeKey'],
                      'activeMg8Definitions': report['live']['mg8Definitions'],
                      'rc01Profiles': len(report['live']['rc01Profiles']),
                      'liveErrors': len(report['live']['errors'])}))


if __name__ == '__main__':
    main()
