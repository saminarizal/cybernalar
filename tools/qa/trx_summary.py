"""Ringkas hasil uji .NET (berkas TRX) dan berkas QA menjadi baris log yang dapat diambil dari log CI.

    python tools/qa/trx_summary.py <folder>

Mencetak `=====QA-TEST <outcome> <durasi_ms> <nama uji>` per uji, `=====QA-TOTAL {...}` per berkas TRX, dan isi
setiap berkas *.json di folder di antara `=====QA-FILE <nama>` dan `=====END`.
"""

from __future__ import annotations

import json
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

NS = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}


def duration_ms(text: str | None) -> float:
    if not text:
        return 0.0
    h, m, s = text.split(":")
    return round((int(h) * 3600 + int(m) * 60 + float(s)) * 1000, 1)


def main(folder: str) -> int:
    sys.stdout.reconfigure(encoding="utf-8")  # type: ignore[attr-defined]  # Windows: konsol cp1252
    root = Path(folder)
    for trx in sorted(root.rglob("*.trx")):
        tree = ET.parse(trx)
        counts: dict[str, int] = {}
        for r in tree.getroot().iterfind(".//t:UnitTestResult", NS):
            outcome = r.get("outcome", "Unknown")
            counts[outcome] = counts.get(outcome, 0) + 1
            print(f"=====QA-TEST {outcome} {duration_ms(r.get('duration'))} {r.get('testName')}")
            if outcome == "Failed":
                msg = r.find(".//t:Message", NS)
                if msg is not None and msg.text:
                    print("=====QA-FAIL " + msg.text.strip().replace("\n", " | ")[:1500])
        print("=====QA-TOTAL " + json.dumps({"file": trx.name, **counts}))
    for f in sorted(root.glob("*.json")):
        print(f"=====QA-FILE {f.name}")
        print(f.read_text(encoding="utf-8"))
        print("=====END")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1]))
