"""Read-only APK inventory and extraction for comparing a JS rewrite fork."""
import argparse
import hashlib
import json
import pathlib
import struct
import zipfile


def manifest_attributes(data):
    """Decode the root attributes of Android's binary XML, without executing it."""
    strings = []
    offset = 8
    while offset + 8 <= len(data):
        kind, header, size = struct.unpack_from("<HHI", data, offset)
        if size < 8 or offset + size > len(data):
            raise ValueError("Invalid binary XML chunk")
        if kind == 1:
            count, _, flags, start, _ = struct.unpack_from("<IIIII", data, offset + 8)
            utf8 = bool(flags & 256)

            def length(at):
                if utf8:
                    first = data[at]
                    return (((first & 127) << 8) | data[at + 1], at + 2) if first & 128 else (first, at + 1)
                first = struct.unpack_from("<H", data, at)[0]
                return (((first & 32767) << 16) | struct.unpack_from("<H", data, at + 2)[0], at + 4) if first & 32768 else (first, at + 2)

            for index in range(count):
                relative = struct.unpack_from("<I", data, offset + header + index * 4)[0]
                at = offset + start + relative
                count_chars, at = length(at)
                if utf8:
                    count_bytes, at = length(at)
                    strings.append(data[at:at + count_bytes].decode("utf-8"))
                else:
                    strings.append(data[at:at + count_chars * 2].decode("utf-16le"))
        elif kind == 0x102:
            _, name, attr_start, attr_size, attr_count = struct.unpack_from("<IIHHH", data, offset + 16)
            if strings[name] == "manifest":
                result = {}
                for index in range(attr_count):
                    at = offset + 16 + attr_start + index * attr_size
                    _, key, raw, _, _, value_type, value = struct.unpack_from("<IIIHBBI", data, at)
                    result[strings[key]] = strings[raw] if raw != 0xffffffff else strings[value] if value_type == 3 else value
                return result
        offset += size
    return {}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("apk", type=pathlib.Path)
    parser.add_argument("output", type=pathlib.Path)
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    entries = []
    with zipfile.ZipFile(args.apk) as archive:
        metadata = manifest_attributes(archive.read("AndroidManifest.xml"))
        for item in archive.infolist():
            if item.is_dir():
                continue
            data = archive.read(item)
            entries.append({"path": item.filename, "size": len(data),
                            "sha256": hashlib.sha256(data).hexdigest()})
            if item.filename.startswith("assets/"):
                relative = pathlib.PurePosixPath(item.filename).relative_to("assets")
                if ".." in relative.parts or "\\" in item.filename or ":" in item.filename:
                    raise ValueError("Unsafe archive path")
                asset_root = (args.output / "assets").resolve()
                target = (asset_root / relative).resolve()
                if not target.is_relative_to(asset_root):
                    raise ValueError("Archive entry escapes asset root")
                target.parent.mkdir(parents=True, exist_ok=True)
                target.write_bytes(data)
    report = {"input": str(args.apk.resolve()), "size": args.apk.stat().st_size,
              "sha256": hashlib.sha256(args.apk.read_bytes()).hexdigest(),
              "manifest": metadata,
              "entries": entries}
    (args.output / "inventory.json").write_text(
        json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
    print(json.dumps({k: v for k, v in report.items() if k != "entries"}, ensure_ascii=False))
    print("entries:", len(entries))


if __name__ == "__main__":
    main()
