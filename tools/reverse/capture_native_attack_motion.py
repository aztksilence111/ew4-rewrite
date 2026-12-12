"""Capture the original ARM64 attack-motion selector with real weapon/category enum values."""
import argparse
import hashlib
import json
from pathlib import Path
import xml.etree.ElementTree as ET

import validate_native_rules as native
from unicorn import UC_HOOK_CODE
from unicorn.arm64_const import UC_ARM64_REG_PC, UC_ARM64_REG_X1, UC_ARM64_REG_X22, UC_ARM64_REG_X23


def main():
    parser = argparse.ArgumentParser(__doc__)
    parser.add_argument("original_root", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    native.ROOT = args.original_root.resolve()
    probe = native.NativeProbe()
    actor, target, actor_definition, target_definition = [native.SCRATCH + i * 0x1000 for i in range(4)]
    probe.write(actor + 8, "Q", actor_definition)
    probe.write(target + 8, "Q", target_definition)
    probe.cpu.reg_write(UC_ARM64_REG_X22, actor)
    probe.cpu.reg_write(UC_ARM64_REG_X23, target)
    captured = []

    def selected(cpu, _address, _size, _data):
        captured.append(cpu.reg_read(UC_ARM64_REG_X1) & 0xffffffff)
        cpu.reg_write(UC_ARM64_REG_PC, native.RETURN)

    probe.cpu.hook_add(UC_HOOK_CODE, selected, begin=0x52840, end=0x52840)
    cases = []
    for weapon, name in enumerate(["gun", "guns", "mgun", "cannon", "rocket", "cold"]):
        for category, category_name in enumerate(["infantry", "cavalry", "artillery", "naval", "fort"]):
            probe.write(actor_definition + 0x28, "i", weapon)
            probe.write(target_definition + 0xc, "i", category)
            captured.clear()
            # Execute the original selection branch, including its original naval/fort predicates.
            probe.call(0x5b480)
            assert len(captured) == 1
            cases.append(dict(weapon=name, weaponEnum=weapon, target=category_name,
                              categoryEnum=category, index=captured[0]))
    binary = native.ROOT / "apk_work/original/lib/arm64-v8a/lib64ew4_Sagiri.so"
    assets = native.ROOT / "apk_work/original/assets"
    client = Path(__file__).resolve().parents[2] / "rewrite/data/client"
    manifest = json.loads((client / "manifest.json").read_text(encoding="utf-8"))
    effects = json.loads((client / "effects.json").read_text(encoding="utf-8"))
    motions = {u.attrib["name"]: dict(u.attrib, motions=[dict(m.attrib) for m in u])
               for u in ET.parse(assets / "def_motion.xml").getroot()}
    assert all(effects["motions"][key] == definition for key, definition in motions.items())
    profiles = 0
    for country in ET.parse(assets / "def_army.xml").getroot():
        variant = country.attrib["name"]
        for army in country.findall("army"):
            name, grade = army.attrib["name"], int(army.attrib["grade"])
            key = f"ew4.unit.{variant}.{name.lower().replace(' ', '_')}.{grade}"
            expected = next(k for k in (f"{name} {variant} {grade + 1}", f"{name} {grade + 1}", name) if k in motions)
            assert manifest["profiles"][key]["stats"] == army.attrib
            assert effects["bindings"][key] == expected
            profiles += 1
    result = dict(schema=1, cases=cases, errors=0, binarySha256=hashlib.sha256(binary.read_bytes()).hexdigest(),
                  entry="0x5b480", selectedAt="0x52840", alternateBranch="0x5b6a8",
                  navalPredicate="0x52b0c", fortPredicate="0x52b34",
                  rawProfilesChecked=profiles, rawMotionDefinitionsChecked=len(motions),
                  scope="Isolated original ARM64 selection instructions and original XML bindings; no Android device execution")
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(dict(cases=len(cases), alternate=sum(c["index"] == 1 for c in cases), errors=0)))


if __name__ == "__main__":
    main()
