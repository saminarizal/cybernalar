"""Membuat berkas model uji untuk ModelScan dan ModelAudit (dijalankan di runner CI, hasilnya tidak di-commit).

- model_aman.pkl: pickle biasa berisi dict bobot; seharusnya tidak memicu temuan.
- model_berbahaya.pkl: pickle yang memanggil builtins.eval saat dimuat (CWE-502). Muatannya sengaja
  tidak berbahaya (mengevaluasi string literal), tetapi pola globalnya adalah yang dicari pemindai model.
  Jangan memuat berkas ini dengan pickle.load di luar uji.
"""

import pathlib
import pickle
import sys


class _EvalOnLoad:
    def __reduce__(self):
        return (eval, ("'vulnlab-model-uji'",))


def main(out: str) -> None:
    d = pathlib.Path(out)
    d.mkdir(parents=True, exist_ok=True)
    (d / "model_aman.pkl").write_bytes(pickle.dumps({"bobot": [0.1, 0.2, 0.3], "versi": 1}, protocol=4))
    (d / "model_berbahaya.pkl").write_bytes(pickle.dumps(_EvalOnLoad(), protocol=4))
    print(f"model uji ditulis ke {d}")


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else "models")
