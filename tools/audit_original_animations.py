"""Inventory source animation resources and native cue references without running the game."""
import argparse
import hashlib
import json
from pathlib import Path
import sys


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("root", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--assets", type=Path, required=True)
    parser.add_argument("--native", type=Path, required=True)
    args = parser.parse_args()
    client = args.root / "rewrite/data/client"
    fx = json.loads((client / "effects.json").read_text("utf-8"))
    manifest = json.loads((client / "manifest.json").read_text("utf-8"))
    libraries = {}
    for path in sorted((client / "animations").glob("*.json")):
        lib = json.loads(path.read_text("utf-8"))
        children = {b for item in lib["items"] for layer in item["layers"] for frame in layer for _, b in frame["indices"] if b >= 0}
        libraries[path.stem] = {"items": len(lib["items"]), "animatedClips": sum(i["kind"] == 0 and i["duration"] > 1 for i in lib["items"]),
            "rootClips": sum(i["id"] not in children for i in lib["items"]), "sha256": hashlib.sha256(path.read_bytes()).hexdigest()}
    missing = {}
    for name, events in fx["timelines"].items():
        absent = sorted({e["name"] for e in events if e["type"] == "effect" and e.get("name") and e["name"] not in fx["definitions"]})
        if absent:
            missing[name] = {"definitions": absent, "absentFromOriginal": [n for n in absent if not (args.assets / n).exists()]}
    sprites = sorted({d["parameters"]["image"]["file"] for defs in fx["definitions"].values() for d in defs
        if d["parameters"]["image"]["file"] not in manifest["atlases"]["eff"]})
    weapon = {m.get("effect", "") + side for d in fx["motions"].values() for m in d["motions"] for side in [" left", " right"]}
    impacts = {name for name in fx["timelines"] if "strike" in name and name != "airstrike"}
    used = weapon | impacts | {"upgraderank", "upgradenobility", "getmedal", "assaultart", "defenseart", "getrefresh"}
    reserved = sorted(set(fx["timelines"]) - used - set(missing))
    # Original HD/SD library variants remain preserved under data/legacy. Runtime
    # chooses one atlas resolution for each logical library.
    original = {p.name: hashlib.sha256(p.read_bytes()).hexdigest() for p in args.assets.glob("*.bin") if p.read_bytes()[:4] == b"BILE"}
    sys.path.insert(0, str(Path.home() / ".codex/tools/ew4-inspect-deps"))
    from capstone import Cs, CS_ARCH_ARM64, CS_MODE_ARM
    from elftools.elf.elffile import ELFFile
    raw = args.native.read_bytes()
    names = ["assaultart", "defenseart", "getrefresh", *fx["definitions"], *reserved, *missing]
    positions = {raw.find(n.encode() + b"\0"): n for n in names if raw.find(n.encode() + b"\0") >= 0}
    references = {}
    with args.native.open("rb") as stream:
        elf = ELFFile(stream)
        targets = {}
        for position, name in positions.items():
            for segment in elf.iter_segments():
                if segment["p_type"] == "PT_LOAD" and segment["p_offset"] <= position < segment["p_offset"] + segment["p_filesz"]:
                    targets[position + segment["p_vaddr"] - segment["p_offset"]] = name
                    break
        text = elf.get_section_by_name(".text")
        decoder = Cs(CS_ARCH_ARM64, CS_MODE_ARM); decoder.skipdata = True
        registers = {}
        for address, _, instruction, operands in decoder.disasm_lite(text.data(), text["sh_addr"]):
            parts = operands.split(", ")
            if instruction in ("adrp", "adr"):
                registers[parts[0]] = (int(parts[1].lstrip("#"), 16), address)
                if instruction == "adr" and registers[parts[0]][0] in targets:
                    references.setdefault(targets[registers[parts[0]][0]], []).append(hex(address))
            elif instruction == "add" and len(parts) == 3 and parts[1] in registers and parts[2].startswith("#"):
                value, at = registers[parts[1]]
                target = value + int(parts[2][1:], 0)
                if address - at < 100 and target in targets:
                    references.setdefault(targets[target], []).append(hex(address))
    incomplete_particles = sorted(n for n, ds in fx["definitions"].items()
        if any(d["parameters"]["image"]["file"] not in manifest["atlases"]["eff"] for d in ds))
    report = {"logicalLibraries": len(libraries), "originalBileLibraries": original, "libraries": libraries,
        "timelines": len(fx["timelines"]), "playableTimelines": len(fx["timelines"]) - len(missing),
        "particleDefinitions": len(fx["definitions"]), "completeParticleDefinitions": len(fx["definitions"]) - len(incomplete_particles),
        "missingParticleSprites": sprites, "originalIncompleteParticleDefinitions": incomplete_particles,
        "originalIncompleteTimelines": missing, "reservedPlayableTimelines": reserved,
        "nonzeroAttackEntries": sum(int(m.get("index", 0)) != 0 for d in fx["motions"].values() for m in d["motions"]),
        "nativeSha256": hashlib.sha256(raw).hexdigest(), "nativeResourceReferences": references,
        "errors": len(set(sprites) - {"rocket.png"}), "scope": "Known original gaps are listed separately; visual playback is verified separately."}
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(report, ensure_ascii=False, indent=2) + "\n", "utf-8")
    print(json.dumps({k: report[k] for k in ["logicalLibraries", "timelines", "playableTimelines", "particleDefinitions", "nonzeroAttackEntries", "errors"]}))


if __name__ == "__main__":
    main()
