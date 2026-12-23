"""Skor System Usability Scale (Brooke, 1996) dan ringkasan uji usabilitas berbasis tugas.

    python3 tools/qa/sus_score.py sus.csv [tasks.csv]

sus.csv: kolom participant,q1..q10 (1 = sangat tidak setuju ... 5 = sangat setuju), satu baris per peserta.
tasks.csv: kolom participant,task,completed(0/1),seconds,errors,assists.
Skor SUS = 2,5 x (jumlah (q ganjil - 1) + jumlah (5 - q genap)), rentang 0-100. Berkas ini tidak berisi data
peserta; ia hanya menghitung dari berkas yang diisi setelah sesi nyata.
"""

from __future__ import annotations

import csv
import statistics
import sys
from pathlib import Path


def sus(answers: list[int]) -> float:
    if len(answers) != 10 or any(a not in (1, 2, 3, 4, 5) for a in answers):
        raise ValueError("SUS membutuhkan 10 jawaban bernilai 1-5")
    odd = sum(a - 1 for a in answers[0::2])
    even = sum(5 - a for a in answers[1::2])
    return (odd + even) * 2.5


def summarize_sus(path: Path) -> dict[str, float | int]:
    with path.open(encoding="utf-8") as fh:
        scores = [sus([int(r[f"q{i}"]) for i in range(1, 11)]) for r in csv.DictReader(fh)]
    if not scores:
        raise ValueError("tidak ada jawaban")
    return {
        "n": len(scores),
        "mean": round(statistics.mean(scores), 1),
        "sd": round(statistics.stdev(scores), 1) if len(scores) > 1 else 0.0,
        "median": statistics.median(scores),
        "min": min(scores),
        "max": max(scores),
    }


def summarize_tasks(path: Path) -> list[dict[str, float | int | str]]:
    rows: dict[str, list[dict[str, str]]] = {}
    with path.open(encoding="utf-8") as fh:
        for r in csv.DictReader(fh):
            rows.setdefault(r["task"], []).append(r)
    out = []
    for task, rs in rows.items():
        done = [r for r in rs if r["completed"] == "1"]
        secs = [float(r["seconds"]) for r in done]
        out.append(
            {
                "task": task,
                "participants": len(rs),
                "completion_rate": round(len(done) / len(rs), 3),
                "time_on_task_median_s": statistics.median(secs) if secs else float("nan"),
                "errors_per_participant": round(sum(int(r["errors"]) for r in rs) / len(rs), 2),
                "assists": sum(int(r["assists"]) for r in rs),
            }
        )
    return out


if __name__ == "__main__":
    print(summarize_sus(Path(sys.argv[1])))
    if len(sys.argv) > 2:
        for row in summarize_tasks(Path(sys.argv[2])):
            print(row)
