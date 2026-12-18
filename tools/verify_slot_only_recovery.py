"""Verify slot-only recovery against a server using a disposable save root.

Copy a valid slot to PROFILE/saves/mode-2/slot-1.json, start the release Web
server with --save-root PROFILE, then pass its URL and PROFILE here.
"""
import argparse
import base64
import json
from pathlib import Path
import urllib.request

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("url")
parser.add_argument("profile", type=Path)
parser.add_argument("--report", type=Path, required=True)
args = parser.parse_args()
profile = args.profile.resolve()
assert not (profile / "account.json").exists(), "Use a disposable profile containing only the slot"
slot = json.loads((profile / "saves/mode-2/slot-1.json").read_text(encoding="utf-8-sig"))
session = slot["session"]
expected = (json.loads(base64.b64decode(session)) if isinstance(session, str) else session)["payload"]["account"]
request = urllib.request.Request(args.url.rstrip("/") + "/api/load", data=b'{"slot":1,"mode":2}',
                                 headers={"Content-Type": "application/json"})
with urllib.request.urlopen(request, timeout=60) as response:
    result = json.load(response)
assert result["ok"], result
actual = json.loads((profile / "account.json").read_text(encoding="utf-8-sig"))
for key in ["medals", "badges", "roster", "commanderOffers", "battleResults", "conquestVictories"]:
    default = [] if key in ["roster", "conquestVictories"] else {} if key in ["commanderOffers", "battleResults"] else 0
    assert actual.get(key, default) == expected.get(key, default), key
report = {"checks": 7, "errors": 0,
          "scope": "Slot-only recovery preserves balances, roster, recruitment offers, settlement receipts and flags"}
args.report.parent.mkdir(parents=True, exist_ok=True)
args.report.write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
print(json.dumps(report))
