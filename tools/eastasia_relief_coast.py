"""Clip East Asia relief artwork to the coastline, preserving terrain rules and sprite positions."""
from pathlib import Path
import argparse
import io
import json
import zipfile
from PIL import Image, ImageChops, ImageFilter

ROOT = Path(__file__).resolve().parents[1]


def apply(manifest, read, write, mask):
    # The visual shoreline can differ from the terrain mask by two antialias pixels.
    # Keep relief inside that band, rather than covering the blue bank or sea.
    dry = mask.convert('L').filter(ImageFilter.MinFilter(7))
    overlays = manifest['maps']['eastasia']['overlays']
    changed, removed, checks = set(), 0, 0
    prepared = {}
    for atlas_name, default_ratio in [('tiles', 1), ('tiles_hd', 2)]:
        atlas = manifest['atlases'][atlas_name]
        source = Image.open(io.BytesIO(read('client/images/' + atlas_name + '.png'))).convert('RGBA')
        candidates = {}
        for index, overlay in enumerate(overlays):
            if overlay.get('relief') not in ('low', 'middle', 'high') or overlay.get('seaForeground'):
                continue
            original = overlay.get('coastSourceImage', overlay['image'])
            sprite = atlas[original]
            ratio = sprite.get('pixelRatio', default_ratio)
            w, h = round(sprite['w']), round(sprite['h'])
            image = source.crop((round(sprite['x']), round(sprite['y']), round(sprite['x']) + w, round(sprite['y']) + h))
            left = overlay['x'] - sprite['refx'] / ratio + 32
            top = overlay['y'] - sprite['refy'] / ratio + 54
            coast = dry.transform((w, h), Image.Transform.AFFINE,
                                  (1 / ratio, 0, left, 0, 1 / ratio, top), Image.Resampling.BILINEAR)
            coast = coast.point(lambda value: 255 if value >= 254 else 0)
            alpha = image.getchannel('A')
            clipped = ImageChops.multiply(alpha, coast)
            checks += 1
            difference = ImageChops.subtract(alpha, clipped)
            removed += sum(difference.histogram()[1:])
            image.putalpha(clipped)
            # Every surviving relief pixel must belong to dry land in this exact sprite transform.
            assert not ImageChops.multiply(clipped, ImageChops.invert(coast)).getbbox()
            candidates[index] = (sprite, image, original)
            if difference.getbbox():
                changed.add(index)
        prepared[atlas_name] = (source, candidates)

    # Low and HD artwork can have different alpha edges. Both atlases must define
    # the union of affected names, including an unchanged crop in the other level.
    for atlas_name, (source, candidates) in prepared.items():
        atlas = manifest['atlases'][atlas_name]
        pieces, x, y, row_height = [], 2, source.height + 2, 0
        for index in sorted(changed):
            sprite, image, original = candidates[index]
            w, h = image.size
            if x + w + 2 > source.width:
                x, y, row_height = 2, y + row_height + 2, 0
            name = 'eastasia_coast_relief_' + str(index) + '.png'
            previous = atlas.get(name)
            if previous and previous['w'] == w and previous['h'] == h:
                position = (previous['x'], previous['y'])
            else:
                position = (x, y)
                row_height = max(row_height, h)
                x += w + 2
            pieces.append((image, position))
            atlas[name] = dict(sprite, x=position[0], y=position[1])
            overlays[index]['coastSourceImage'] = original
            overlays[index]['image'] = name
        if pieces:
            expanded = Image.new('RGBA', (source.width, max(source.height, y + row_height + 2 if row_height else source.height)))
            expanded.paste(source, (0, 0))
            for image, position in pieces:
                expanded.paste(image, position)
            buffer = io.BytesIO()
            expanded.save(buffer, format='PNG')
            write('client/images/' + atlas_name + '.png', buffer.getvalue())
    write('client/manifest.json', (json.dumps(manifest, ensure_ascii=False, separators=(',', ':')) + '\n').encode('utf-8'))
    return {'checkedSprites': checks, 'changedOverlays': len(changed), 'removedWaterPixels': removed,
            'errors': 0, 'scope': 'East Asia visual relief only; positions, terrain cells, coastline background and original atlas pixels retained.'}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--content-root', type=Path)
    parser.add_argument('--input-package', type=Path)
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    archive = zipfile.ZipFile(args.input_package) if args.input_package else None
    read = lambda name: archive.read(name) if archive and name in archive.namelist() else (args.content_root / name).read_bytes()
    def write(name, data):
        target = args.output / name
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(data)
    manifest = json.loads(read('client/manifest.json'))
    report = apply(manifest, read, write, Image.open(ROOT / 'maps/eastasia_rewrite/land_mask.png'))
    (args.output / 'relief-coast-verification.json').write_text(json.dumps(report, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
    print(json.dumps(report))


if __name__ == '__main__':
    main()
