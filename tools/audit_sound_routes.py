"""Inventory packaged/original short sounds and their declared runtime routes."""
import argparse
import hashlib
import json
from pathlib import Path


def audit(source, original):
    client = source / "rewrite/data/client"
    frontend = source / "rewrite/Ew4.Web/wwwroot"
    effects = json.loads((client / "effects.json").read_text(encoding="utf-8"))
    manifest = json.loads((client / "manifest.json").read_text(encoding="utf-8-sig"))
    js = {p.name: p.read_text(encoding="utf-8") for p in frontend.glob("*.js")}

    def routes(value, name, prefix=""):
        found = []
        if isinstance(value, dict):
            for key, child in value.items():
                if key == "sounds":
                    continue  # The playback whitelist is not a trigger.
                found += routes(child, name, prefix + "/" + key)
        elif isinstance(value, list):
            for index, child in enumerate(value):
                found += routes(child, name, prefix + "/" + str(index))
        elif value == name:
            found.append(prefix)
        return found

    entries = []
    for p in sorted(original.glob("sfx_*.wav")):
        target = client / "sounds" / p.name
        entries.append({"name": p.name, "packaged": target.is_file(),
                        "matchesOriginal": target.is_file() and hashlib.sha256(p.read_bytes()).digest() == hashlib.sha256(target.read_bytes()).digest(),
                        "javascript": [name for name, text in js.items() if p.name in text],
                        "timelines": routes(effects, p.name), "layouts": routes(manifest.get("layouts", {}), p.name)})
    return {"original": len(entries), "packaged": sum(e["packaged"] for e in entries),
            "missing": [e["name"] for e in entries if not e["packaged"]],
            "packagedWithoutDeclaredRoute": [e["name"] for e in entries if e["packaged"] and not any(e[k] for k in ("javascript", "timelines", "layouts"))],
            "entries": entries,
            "scope": "Declared routes and resource identity; timeline playability and browser playback require separate checks"}


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--source", type=Path, default=Path(__file__).resolve().parents[1])
    parser.add_argument("--original", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    result = audit(args.source, args.original)
    args.out.parent.mkdir(parents=True, exist_ok=True)
    args.out.write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(json.dumps({k: v for k, v in result.items() if k != "entries"}, ensure_ascii=False))
