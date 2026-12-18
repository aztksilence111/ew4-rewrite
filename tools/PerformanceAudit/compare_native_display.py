"""Read-only package and source evidence for the native/R display comparison."""
import hashlib
import json
from pathlib import Path
import zipfile

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "reverse/phone-performance-20261126"
QA = ROOT / "build/tyej-perf6-20261126/qa"


def sha(data):
    return hashlib.sha256(data).hexdigest()


def main():
    native_path = ROOT / "欧陆战争4_1.6.6.apk"
    r_path = ROOT / "build/tyej-perf5-20261126/欧陆战争4-颓垣饿鸠-性能测试-perf5.apk"
    mobile_path = ROOT / "颓垣饿鸠/dist/0.1.41-mobile13/欧陆战争4-颓垣饿鸠-0.1.41-mobile13.apk"
    with zipfile.ZipFile(native_path) as native, zipfile.ZipFile(r_path) as current:
        native_libs = [n for n in native.namelist() if n.startswith("lib/") and n.endswith(".so")]
        assert native_libs == ["lib/arm64-v8a/lib64ew4_Sagiri.so"]
        elf = native.read(native_libs[0])
        graphics = {name: name.encode() + b"\0" in elf for name in ["glBindTexture", "glTexImage2D", "glDrawArrays", "glOrthof"]}
        assert graphics["glBindTexture"] and graphics["glDrawArrays"] and graphics["glTexImage2D"]
        html = [name for name in native.namelist() if name.startswith("assets/") and name.endswith((".html", ".js"))]
        assert not html
        candidates = {}
        for name in current.namelist():
            if name.startswith("assets/www/content/") and name.endswith(".png"):
                candidates.setdefault(Path(name).name, []).append(name)
        images = [name for name in native.namelist() if name.startswith("assets/") and name.endswith(".png")]
        matched = []
        common = []
        for name in images:
            paths = candidates.get(Path(name).name, [])
            if paths:
                common.append(name)
                digest = sha(native.read(name))
                for target in paths:
                    if sha(current.read(target)) == digest:
                        matched.append({"original": name, "r": target, "sha256": digest})
                        break
        manifest = json.loads(current.read("assets/performance-mod/mod.json"))
        with zipfile.ZipFile(mobile_path) as mobile:
            assert mobile.read("assets/bundled/mod.json") == current.read("assets/performance-mod/mod.json")
        for name in ["anim_fire_hd.png", "font_text_2_cn_hd.png"]:
            assert native.read("assets/" + name) == current.read("assets/www/content/images/" + name)
    before = json.loads((QA / "before-fixed/results.json").read_text())
    after = json.loads((QA / "after-fixed/results.json").read_text())
    pairs = []
    for old, new in zip(before["rows"], after["rows"]):
        for key in ["mode", "steps", "round", "ActiveFaction", "RandomState", "AiRandomState", "beforeSha256", "finalSha256", "sequenceSha256"]:
            assert old[key] == new[key], key
        pairs.append({"mode": old["mode"], "beforeMs": old["elapsedMs"], "afterMs": new["elapsedMs"],
                      "reductionPercent": round((1 - new["elapsedMs"] / old["elapsedMs"]) * 100, 2),
                      "steps": new["steps"], "finalSha256": new["finalSha256"], "sequenceSha256": new["sequenceSha256"],
                      "beforeRequests": old["calls"], "afterRequests": new["calls"]})
    mobile_extraction = json.loads((QA / "mobile13/extracted-assemblies.json").read_text())
    mobile_legacy = (QA / "mobile13/runtime/Ew4.Legacy.dll").read_bytes()
    assert all(name in mobile_legacy for name in [b"chunks", b"LoadStream", b"Dump"])
    result = {
        "errors": 0, "originalApk": {"file": native_path.name, "sha256": sha(native_path.read_bytes()),
            "bytes": native_path.stat().st_size, "nativeLibraries": native_libs, "openGlSymbols": graphics,
            "gameHtmlJsAssets": len(html), "layoutXml": "assets/layout.xml"},
        "rApk": {"file": r_path.name, "sha256": sha(r_path.read_bytes()), "renderer": "WebView + Pixi 7.4.3 WebGL; Canvas/text caches and DOM UI"},
        "graphicsAssets": {"nativePngFiles": len(images), "commonBasenamePngFiles": len(common), "byteIdenticalPngFiles": len(matched),
            "examples": matched[:12], "scope": "Exact byte comparison among same-basename PNG files; cropped/repacked assets require separate visual comparison"},
        "mobile13": {"sha256": mobile_extraction["sha256"], "legacyAssembly": mobile_extraction["assemblies"]["Ew4.Legacy.dll"],
            "compiledLuaSymbolsPresent": True, "modManifestIdenticalToPerf5": True, "modResources": len(manifest["files"])},
        "luaReplay": {"pairs": pairs, "sameInputWorld": True, "sameOutputWorldAndRng": True,
            "ordinaryStepSequenceIdentical": True, "samplesPerMode": 1, "device": "Windows desktop CLR",
            "initialExplorationExcluded": "First exploration created separate initial diplomacy seeds; final replay explicitly loaded the same slot bytes.",
            "limitation": "One sequential pair per mode, not phone results or native engine speed comparison; ordinary trace encoding is included in its duration."},
        "phone": {"file": "ew4-r-performance-20261126-200536.json", "operations": {"select": 19, "move": 14, "attack": 2},
            "attackDispatchMs": [725.099, 648.142], "turnRequestsRecorded": False},
        "visualLimit": "Static architecture and asset evidence; no same-device native-vs-R frame capture or GPU completion measurement in this run.",
    }
    (OUT / "display-comparison.json").write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(json.dumps({"errors": 0, "identicalPngFiles": len(matched), "luaReplayPairs": pairs}, ensure_ascii=False))


if __name__ == "__main__":
    main()
